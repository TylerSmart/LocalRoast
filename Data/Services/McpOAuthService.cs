using System.Text.Json;
using App.Core.Authentication;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class McpOAuthService(AppDbContext dbContext, TimeProvider? timeProvider = null)
    : IMcpOAuthService
{
    private const int MaxActiveClientsPerUser = 25;
    private const int MaxRedirectUrisPerClient = 10;
    private const int MaxRedirectUrisJsonLength = 2000;
    private static readonly TimeSpan AuthorizationCodeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(90);
    private static readonly IReadOnlyList<string> DefaultScopes = ["mcp:tools"];
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<McpOAuthClientDto>> GetClientsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var now = _timeProvider.GetUtcNow();
        var clients = await dbContext
            .McpOAuthClients.AsNoTracking()
            .Where(c => c.OwnerUserId == userId)
            .ToListAsync(cancellationToken);

        var clientIds = clients.Select(c => c.Id).ToList();
        var sessionCounts =
            clientIds.Count == 0
                ? new Dictionary<Guid, int>()
                : await dbContext
                    .McpOAuthTokens.AsNoTracking()
                    .Where(t =>
                        clientIds.Contains(t.OAuthClientId)
                        && t.RevokedAt == null
                        && t.RefreshTokenExpiresAt > now
                    )
                    .GroupBy(t => t.OAuthClientId)
                    .Select(g => new { ClientId = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.ClientId, x => x.Count, cancellationToken);

        return clients
            .OrderByDescending(c => c.RevokedAt is null)
            .ThenByDescending(c => c.CreatedAt)
            .Select(c => MapClientDto(c, sessionCounts.GetValueOrDefault(c.Id, 0)))
            .ToList();
    }

    public async Task<CreatedMcpOAuthClientDto> CreateClientAsync(
        Guid userId,
        CreateMcpOAuthClientRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var userExists = await dbContext
            .Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            throw new NotFoundException("The specified user could not be found.");
        }

        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (trimmedName.Length < 2 || trimmedName.Length > 100)
        {
            throw new DomainValidationException(
                "OAuth client name must be between 2 and 100 characters long.",
                "Invalid client name"
            );
        }

        var validatedRedirectUris = ValidateAndNormalizeRedirectUris(
            request.RedirectUris,
            requireAtLeastOne: false,
            throwProtocolException: false
        );
        var redirectUrisJson = SerializeRedirectUris(
            validatedRedirectUris,
            throwProtocolException: false
        );

        var activeCount = await dbContext.McpOAuthClients.CountAsync(
            c => c.OwnerUserId == userId && c.RevokedAt == null,
            cancellationToken
        );

        if (activeCount >= MaxActiveClientsPerUser)
        {
            throw new DomainValidationException(
                $"Maximum of {MaxActiveClientsPerUser} active OAuth clients reached. Revoke unused clients first.",
                "OAuth client limit reached"
            );
        }

        var clientId = await GenerateUniqueClientIdAsync(cancellationToken);
        var secret = McpOAuthTokenGenerator.GenerateClientSecret();

        var client = new McpOAuthClient
        {
            OwnerUserId = userId,
            ClientId = clientId,
            Name = trimmedName,
            ClientSecretPrefix = secret.SecretPrefix,
            ClientSecretHash = secret.SecretHash,
            RedirectUrisJson = redirectUrisJson,
            IsDynamic = false,
        };

        dbContext.McpOAuthClients.Add(client);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new CreatedMcpOAuthClientDto(MapClientDto(client, 0), secret.PlaintextSecret);
    }

    public async Task<McpOAuthClientDto?> RevokeClientAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var client = await dbContext.McpOAuthClients.FirstOrDefaultAsync(
            c => c.Id == id,
            cancellationToken
        );

        if (client is null)
        {
            return null;
        }

        if (client.OwnerUserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to modify another user's OAuth client."
            );
        }

        var now = _timeProvider.GetUtcNow();
        var changed = false;
        if (client.RevokedAt is null)
        {
            client.RevokedAt = now;
            changed = true;
        }

        var activeTokens = await dbContext
            .McpOAuthTokens.Where(t => t.OAuthClientId == client.Id && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.RevokedAt = now;
            changed = true;
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return MapClientDto(client, 0);
    }

    public async Task<bool> DeleteClientAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var client = await dbContext.McpOAuthClients.FirstOrDefaultAsync(
            c => c.Id == id,
            cancellationToken
        );

        if (client is null)
        {
            return false;
        }

        if (client.OwnerUserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to delete another user's OAuth client."
            );
        }

        var tokens = await dbContext
            .McpOAuthTokens.Where(t => t.OAuthClientId == client.Id)
            .ToListAsync(cancellationToken);
        dbContext.McpOAuthTokens.RemoveRange(tokens);

        var codes = await dbContext
            .McpOAuthAuthorizationCodes.Where(c => c.OAuthClientId == client.Id)
            .ToListAsync(cancellationToken);
        dbContext.McpOAuthAuthorizationCodes.RemoveRange(codes);

        dbContext.McpOAuthClients.Remove(client);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<McpOAuthConsentContextDto> GetConsentContextAsync(
        Guid userId,
        McpOAuthAuthorizeRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var validated = await ValidateAuthorizeParametersAsync(
            userId,
            request.ClientId,
            request.RedirectUri,
            request.ResponseType,
            request.Scope,
            request.CodeChallenge,
            request.CodeChallengeMethod,
            cancellationToken
        );

        return new McpOAuthConsentContextDto(
            ClientId: validated.Client.ClientId,
            ClientName: validated.Client.Name,
            IsDynamicClient: validated.Client.IsDynamic,
            RedirectUri: validated.RedirectUri,
            RedirectHost: validated.RedirectHost,
            RequestedScopes: validated.Scopes,
            Username: validated.User.Username,
            Email: validated.User.Email
        );
    }

    public async Task<McpOAuthAuthorizeDecisionResponse> ProcessAuthorizeDecisionAsync(
        Guid userId,
        McpOAuthAuthorizeDecisionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var validated = await ValidateAuthorizeParametersAsync(
            userId,
            request.ClientId,
            request.RedirectUri,
            request.ResponseType,
            request.Scope,
            request.CodeChallenge,
            request.CodeChallengeMethod,
            cancellationToken
        );

        var queryParams = new List<(string Key, string Value)>();
        if (!request.Approve)
        {
            queryParams.Add(("error", "access_denied"));
            queryParams.Add(("error_description", "The user denied the authorization request."));
            if (!string.IsNullOrWhiteSpace(request.State))
            {
                queryParams.Add(("state", request.State));
            }

            return new McpOAuthAuthorizeDecisionResponse(
                AppendQueryParameters(validated.RedirectUri, queryParams)
            );
        }

        var generatedCode = await GenerateUniqueAuthorizationCodeAsync(cancellationToken);
        var now = _timeProvider.GetUtcNow();

        var authCode = new McpOAuthAuthorizationCode
        {
            OAuthClientId = validated.Client.Id,
            UserId = validated.User.Id,
            CodeHash = generatedCode.TokenHash,
            RedirectUri = validated.RedirectUri,
            Scope = validated.NormalizedScope,
            CodeChallenge = validated.CodeChallenge,
            CodeChallengeMethod = validated.CodeChallengeMethod,
            Resource = TrimOrNull(request.Resource, 500),
            ExpiresAt = now.Add(AuthorizationCodeLifetime),
        };

        dbContext.McpOAuthAuthorizationCodes.Add(authCode);
        await dbContext.SaveChangesAsync(cancellationToken);

        queryParams.Add(("code", generatedCode.PlaintextToken));
        if (!string.IsNullOrWhiteSpace(request.State))
        {
            queryParams.Add(("state", request.State));
        }

        return new McpOAuthAuthorizeDecisionResponse(
            AppendQueryParameters(validated.RedirectUri, queryParams)
        );
    }

    public async Task<McpOAuthDynamicRegistrationResponse> RegisterDynamicClientAsync(
        McpOAuthDynamicRegistrationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var validatedRedirectUris = ValidateAndNormalizeRedirectUris(
            request.RedirectUris,
            requireAtLeastOne: true,
            throwProtocolException: true
        );
        var redirectUrisJson = SerializeRedirectUris(
            validatedRedirectUris,
            throwProtocolException: true
        );

        var grantTypes = request.GrantTypes is { Count: > 0 }
            ? request.GrantTypes.Select(g => g.Trim()).Where(g => g.Length > 0).ToArray()
            : ["authorization_code", "refresh_token"];

        if (
            !grantTypes.Contains("authorization_code", StringComparer.Ordinal)
            || grantTypes.Any(g => g is not ("authorization_code" or "refresh_token"))
        )
        {
            throw new McpOAuthProtocolException(
                "invalid_client_metadata",
                "grant_types may only include authorization_code and refresh_token, and must include authorization_code."
            );
        }

        var responseTypes = request.ResponseTypes is { Count: > 0 }
            ? request.ResponseTypes.Select(r => r.Trim()).Where(r => r.Length > 0).ToArray()
            : ["code"];

        if (
            responseTypes.Length != 1
            || !string.Equals(responseTypes[0], "code", StringComparison.Ordinal)
        )
        {
            throw new McpOAuthProtocolException(
                "invalid_client_metadata",
                "response_types must be [\"code\"]."
            );
        }

        var authMethod = string.IsNullOrWhiteSpace(request.TokenEndpointAuthMethod)
            ? "client_secret_post"
            : request.TokenEndpointAuthMethod.Trim();

        if (authMethod is not ("none" or "client_secret_post" or "client_secret_basic"))
        {
            throw new McpOAuthProtocolException(
                "invalid_client_metadata",
                "token_endpoint_auth_method must be none, client_secret_post, or client_secret_basic."
            );
        }

        var rawClientName = request.ClientName?.Trim();
        var clientName = string.IsNullOrWhiteSpace(rawClientName)
            ? "MCP Dynamic Client"
            : (rawClientName.Length > 100 ? rawClientName[..100] : rawClientName);

        var clientId = await GenerateUniqueClientIdAsync(cancellationToken);
        GeneratedOAuthSecret? secret =
            authMethod == "none" ? null : McpOAuthTokenGenerator.GenerateClientSecret();

        var client = new McpOAuthClient
        {
            OwnerUserId = null,
            ClientId = clientId,
            Name = clientName,
            ClientSecretPrefix = secret?.SecretPrefix,
            ClientSecretHash = secret?.SecretHash,
            RedirectUrisJson = redirectUrisJson,
            IsDynamic = true,
        };

        dbContext.McpOAuthClients.Add(client);
        await dbContext.SaveChangesAsync(cancellationToken);

        var issuedAt = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
        return new McpOAuthDynamicRegistrationResponse(
            ClientId: client.ClientId,
            ClientSecret: secret?.PlaintextSecret,
            ClientIdIssuedAt: issuedAt,
            ClientSecretExpiresAt: secret is null ? null : 0,
            ClientName: client.Name,
            RedirectUris: validatedRedirectUris,
            GrantTypes: grantTypes,
            ResponseTypes: responseTypes,
            TokenEndpointAuthMethod: authMethod
        );
    }

    public async Task<McpOAuthTokenResponse> ExchangeTokenAsync(
        McpOAuthTokenExchangeRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var trimmedClientId = request.ClientId?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedClientId))
        {
            throw new McpOAuthProtocolException(
                "invalid_client",
                "Client authentication failed: client_id is required.",
                401
            );
        }

        var client = await dbContext.McpOAuthClients.FirstOrDefaultAsync(
            c => c.ClientId == trimmedClientId,
            cancellationToken
        );

        if (client is null || client.RevokedAt.HasValue)
        {
            throw new McpOAuthProtocolException(
                "invalid_client",
                "Invalid or revoked OAuth client.",
                401
            );
        }

        if (!string.IsNullOrEmpty(client.ClientSecretHash))
        {
            if (string.IsNullOrWhiteSpace(request.ClientSecret))
            {
                throw new McpOAuthProtocolException(
                    "invalid_client",
                    "Client secret is required for this OAuth client.",
                    401
                );
            }

            var providedSecretHash = PersonalAccessTokenGenerator.ComputeSha256Hex(
                request.ClientSecret
            );
            if (
                !PersonalAccessTokenGenerator.FixedTimeHashEquals(
                    client.ClientSecretHash,
                    providedSecretHash
                )
            )
            {
                throw new McpOAuthProtocolException(
                    "invalid_client",
                    "Invalid client credentials.",
                    401
                );
            }
        }

        var grantType = request.GrantType?.Trim();
        var now = _timeProvider.GetUtcNow();

        if (string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
        {
            return await ExchangeAuthorizationCodeAsync(client, request, now, cancellationToken);
        }

        if (string.Equals(grantType, "refresh_token", StringComparison.Ordinal))
        {
            return await ExchangeRefreshTokenAsync(client, request, now, cancellationToken);
        }

        throw new McpOAuthProtocolException(
            "unsupported_grant_type",
            "Only authorization_code and refresh_token grant types are supported."
        );
    }

    public async Task RevokeTokenAsync(
        string? token,
        string? clientId,
        string? clientSecret,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        var trimmedToken = token.Trim();
        var isAccess = McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
            trimmedToken,
            McpOAuthTokenGenerator.AccessTokenPrefix
        );
        var isRefresh = McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
            trimmedToken,
            McpOAuthTokenGenerator.RefreshTokenPrefix
        );

        if (!isAccess && !isRefresh)
        {
            return;
        }

        var tokenHash = PersonalAccessTokenGenerator.ComputeSha256Hex(trimmedToken);
        var tokenEntity = await dbContext
            .McpOAuthTokens.Include(t => t.OAuthClient)
            .FirstOrDefaultAsync(
                t => isAccess ? t.AccessTokenHash == tokenHash : t.RefreshTokenHash == tokenHash,
                cancellationToken
            );

        if (tokenEntity is null)
        {
            return;
        }

        var client = tokenEntity.OAuthClient;
        if (client is not null && !string.IsNullOrEmpty(client.ClientSecretHash))
        {
            if (
                string.IsNullOrWhiteSpace(clientId)
                || !string.Equals(clientId.Trim(), client.ClientId, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(clientSecret)
                || !PersonalAccessTokenGenerator.FixedTimeHashEquals(
                    client.ClientSecretHash,
                    PersonalAccessTokenGenerator.ComputeSha256Hex(clientSecret)
                )
            )
            {
                throw new McpOAuthProtocolException(
                    "invalid_client",
                    "Invalid client credentials.",
                    401
                );
            }
        }
        else if (
            client is not null
            && !string.IsNullOrWhiteSpace(clientId)
            && !string.Equals(clientId.Trim(), client.ClientId, StringComparison.Ordinal)
        )
        {
            throw new McpOAuthProtocolException("invalid_client", "Client ID mismatch.", 401);
        }

        if (tokenEntity.RevokedAt is null)
        {
            tokenEntity.RevokedAt = _timeProvider.GetUtcNow();
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<ValidatedMcpOAuthUser?> ValidateAndTouchAccessTokenAsync(
        string plaintextAccessToken,
        CancellationToken cancellationToken = default
    )
    {
        if (
            !McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
                plaintextAccessToken,
                McpOAuthTokenGenerator.AccessTokenPrefix
            )
        )
        {
            return null;
        }

        var hash = PersonalAccessTokenGenerator.ComputeSha256Hex(plaintextAccessToken);
        var token = await dbContext
            .McpOAuthTokens.Include(t => t.User)
            .Include(t => t.OAuthClient)
            .FirstOrDefaultAsync(t => t.AccessTokenHash == hash, cancellationToken);

        if (
            token is null
            || !PersonalAccessTokenGenerator.FixedTimeHashEquals(token.AccessTokenHash, hash)
        )
        {
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        if (
            token.RevokedAt.HasValue
            || token.AccessTokenExpiresAt <= now
            || token.OAuthClient is null
            || token.OAuthClient.RevokedAt.HasValue
            || token.User is null
        )
        {
            return null;
        }

        var shouldTouchToken =
            token.LastUsedAt is null || (now - token.LastUsedAt.Value) >= TimeSpan.FromSeconds(60);
        var shouldTouchClient =
            token.OAuthClient.LastUsedAt is null
            || (now - token.OAuthClient.LastUsedAt.Value) >= TimeSpan.FromSeconds(60);

        if (shouldTouchToken || shouldTouchClient)
        {
            token.LastUsedAt = now;
            token.OAuthClient.LastUsedAt = now;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var effectiveRole = ResolveEffectiveRole(token.User);

        return new ValidatedMcpOAuthUser(
            TokenId: token.Id,
            OAuthClientId: token.OAuthClient.Id,
            ClientId: token.OAuthClient.ClientId,
            UserId: token.User.Id,
            Email: token.User.Email,
            Username: token.User.Username,
            IsAdmin: token.User.IsAdmin,
            Role: effectiveRole,
            Scope: token.Scope
        );
    }

    private async Task<McpOAuthTokenResponse> ExchangeAuthorizationCodeAsync(
        McpOAuthClient client,
        McpOAuthTokenExchangeRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (
            !McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
                request.Code,
                McpOAuthTokenGenerator.AuthorizationCodePrefix
            )
        )
        {
            throw new McpOAuthProtocolException("invalid_grant", "Invalid authorization code.");
        }

        var codeHash = PersonalAccessTokenGenerator.ComputeSha256Hex(request.Code!);
        var authCode = await dbContext
            .McpOAuthAuthorizationCodes.Include(c => c.User)
            .FirstOrDefaultAsync(c => c.CodeHash == codeHash, cancellationToken);

        if (authCode is null || authCode.OAuthClientId != client.Id || authCode.User is null)
        {
            throw new McpOAuthProtocolException("invalid_grant", "Invalid authorization code.");
        }

        if (authCode.ConsumedAt.HasValue)
        {
            // Replay protection (RFC 6749 Section 10.5): revoke any tokens issued for this code.
            var previouslyIssuedTokens = await dbContext
                .McpOAuthTokens.Where(t =>
                    t.AuthorizationCodeId == authCode.Id && t.RevokedAt == null
                )
                .ToListAsync(cancellationToken);

            foreach (var issued in previouslyIssuedTokens)
            {
                issued.RevokedAt = now;
            }

            if (previouslyIssuedTokens.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            throw new McpOAuthProtocolException(
                "invalid_grant",
                "Authorization code has already been used."
            );
        }

        if (authCode.ExpiresAt <= now)
        {
            throw new McpOAuthProtocolException("invalid_grant", "Authorization code has expired.");
        }

        if (
            !string.Equals(
                request.RedirectUri?.Trim(),
                authCode.RedirectUri,
                StringComparison.Ordinal
            )
        )
        {
            throw new McpOAuthProtocolException(
                "invalid_grant",
                "redirect_uri does not match the authorization request."
            );
        }

        if (!string.IsNullOrEmpty(authCode.CodeChallenge))
        {
            if (
                !McpOAuthTokenGenerator.VerifyPkceS256(request.CodeVerifier, authCode.CodeChallenge)
            )
            {
                throw new McpOAuthProtocolException("invalid_grant", "Invalid PKCE code_verifier.");
            }
        }
        else if (string.IsNullOrEmpty(client.ClientSecretHash))
        {
            throw new McpOAuthProtocolException(
                "invalid_grant",
                "PKCE code_verifier is required for public OAuth clients."
            );
        }

        authCode.ConsumedAt = now;
        client.LastUsedAt = now;

        var accessToken = McpOAuthTokenGenerator.GenerateAccessToken();
        var refreshToken = McpOAuthTokenGenerator.GenerateRefreshToken();

        var tokenRow = new McpOAuthToken
        {
            OAuthClientId = client.Id,
            UserId = authCode.UserId,
            AuthorizationCodeId = authCode.Id,
            AccessTokenHash = accessToken.TokenHash,
            RefreshTokenHash = refreshToken.TokenHash,
            Scope = authCode.Scope,
            Resource = authCode.Resource ?? TrimOrNull(request.Resource, 500),
            AccessTokenExpiresAt = now.Add(AccessTokenLifetime),
            RefreshTokenExpiresAt = now.Add(RefreshTokenLifetime),
        };

        dbContext.McpOAuthTokens.Add(tokenRow);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new McpOAuthTokenResponse(
            AccessToken: accessToken.PlaintextToken,
            TokenType: "Bearer",
            ExpiresIn: (int)AccessTokenLifetime.TotalSeconds,
            RefreshToken: refreshToken.PlaintextToken,
            Scope: authCode.Scope
        );
    }

    private async Task<McpOAuthTokenResponse> ExchangeRefreshTokenAsync(
        McpOAuthClient client,
        McpOAuthTokenExchangeRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (
            !McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
                request.RefreshToken,
                McpOAuthTokenGenerator.RefreshTokenPrefix
            )
        )
        {
            throw new McpOAuthProtocolException("invalid_grant", "Invalid refresh token.");
        }

        var refreshHash = PersonalAccessTokenGenerator.ComputeSha256Hex(request.RefreshToken!);
        var existing = await dbContext
            .McpOAuthTokens.Include(t => t.User)
            .FirstOrDefaultAsync(t => t.RefreshTokenHash == refreshHash, cancellationToken);

        if (
            existing is null
            || existing.OAuthClientId != client.Id
            || existing.User is null
            || existing.RevokedAt.HasValue
            || existing.RefreshTokenExpiresAt <= now
        )
        {
            throw new McpOAuthProtocolException(
                "invalid_grant",
                "Invalid, expired, or revoked refresh token."
            );
        }

        var grantedScopes = ParseScopes(existing.Scope);
        var effectiveScope = existing.Scope;
        if (!string.IsNullOrWhiteSpace(request.Scope))
        {
            var requestedScopes = ParseScopes(request.Scope);
            if (requestedScopes.Any(s => !grantedScopes.Contains(s, StringComparer.Ordinal)))
            {
                throw new McpOAuthProtocolException(
                    "invalid_scope",
                    "Requested scope exceeds the original grant."
                );
            }
            effectiveScope = string.Join(' ', requestedScopes);
        }

        existing.RevokedAt = now;
        client.LastUsedAt = now;

        var accessToken = McpOAuthTokenGenerator.GenerateAccessToken();
        var nextRefreshToken = McpOAuthTokenGenerator.GenerateRefreshToken();

        var rotated = new McpOAuthToken
        {
            OAuthClientId = client.Id,
            UserId = existing.UserId,
            AuthorizationCodeId = existing.AuthorizationCodeId,
            AccessTokenHash = accessToken.TokenHash,
            RefreshTokenHash = nextRefreshToken.TokenHash,
            Scope = effectiveScope,
            Resource = existing.Resource ?? TrimOrNull(request.Resource, 500),
            AccessTokenExpiresAt = now.Add(AccessTokenLifetime),
            RefreshTokenExpiresAt = now.Add(RefreshTokenLifetime),
        };

        dbContext.McpOAuthTokens.Add(rotated);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new McpOAuthTokenResponse(
            AccessToken: accessToken.PlaintextToken,
            TokenType: "Bearer",
            ExpiresIn: (int)AccessTokenLifetime.TotalSeconds,
            RefreshToken: nextRefreshToken.PlaintextToken,
            Scope: effectiveScope
        );
    }

    private async Task<ValidatedAuthorizeRequest> ValidateAuthorizeParametersAsync(
        Guid userId,
        string? clientId,
        string? redirectUri,
        string? responseType,
        string? scope,
        string? codeChallenge,
        string? codeChallengeMethod,
        CancellationToken cancellationToken
    )
    {
        var user = await dbContext
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            throw new NotFoundException("The authenticated user account could not be found.");
        }

        var trimmedClientId = clientId?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedClientId))
        {
            throw new DomainValidationException(
                "Missing required OAuth client_id query parameter.",
                "Invalid OAuth request"
            );
        }

        var client = await dbContext
            .McpOAuthClients.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ClientId == trimmedClientId, cancellationToken);

        if (client is null || client.RevokedAt.HasValue)
        {
            throw new DomainValidationException(
                "The specified OAuth client ID is invalid or has been revoked.",
                "Invalid OAuth client"
            );
        }

        if (client.OwnerUserId.HasValue && client.OwnerUserId.Value != userId)
        {
            throw new ForbiddenException(
                "This OAuth client belongs to another user account. Sign in with the account that created it."
            );
        }

        if (!string.Equals(responseType?.Trim(), "code", StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "Only response_type=code is supported.",
                "Unsupported response type"
            );
        }

        var configuredRedirectUris = DeserializeRedirectUris(client.RedirectUrisJson);
        if (
            !McpOAuthTokenGenerator.IsRedirectUriAllowed(redirectUri, configuredRedirectUris)
            || !McpOAuthTokenGenerator.IsValidRedirectUriSyntax(redirectUri, out var parsedRedirect)
            || parsedRedirect is null
        )
        {
            throw new DomainValidationException(
                "The redirect_uri parameter is missing, invalid, or not registered for this OAuth client.",
                "Invalid redirect URI"
            );
        }

        string? normalizedChallenge = null;
        string? normalizedChallengeMethod = null;
        if (!string.IsNullOrWhiteSpace(codeChallenge))
        {
            var method = string.IsNullOrWhiteSpace(codeChallengeMethod)
                ? "S256"
                : codeChallengeMethod.Trim();
            if (!string.Equals(method, "S256", StringComparison.Ordinal))
            {
                throw new DomainValidationException(
                    "Only PKCE code_challenge_method=S256 is supported.",
                    "Unsupported PKCE method"
                );
            }

            var trimmedChallenge = codeChallenge.Trim();
            if (!IsValidBase64UrlChallenge(trimmedChallenge))
            {
                throw new DomainValidationException(
                    "The PKCE code_challenge parameter has an invalid format.",
                    "Invalid PKCE challenge"
                );
            }

            normalizedChallenge = trimmedChallenge;
            normalizedChallengeMethod = method;
        }
        else if (string.IsNullOrEmpty(client.ClientSecretHash))
        {
            throw new DomainValidationException(
                "PKCE code_challenge with S256 is required for public OAuth clients.",
                "PKCE required"
            );
        }

        var scopes = ParseScopes(scope);
        var normalizedScope = string.Join(' ', scopes);
        if (normalizedScope.Length > 500)
        {
            throw new DomainValidationException(
                "Requested OAuth scope string exceeds the maximum allowed length.",
                "Invalid scope"
            );
        }

        return new ValidatedAuthorizeRequest(
            User: user,
            Client: client,
            RedirectUri: redirectUri!.Trim(),
            RedirectHost: parsedRedirect.Authority,
            Scopes: scopes,
            NormalizedScope: normalizedScope,
            CodeChallenge: normalizedChallenge,
            CodeChallengeMethod: normalizedChallengeMethod
        );
    }

    private async Task<string> GenerateUniqueClientIdAsync(CancellationToken cancellationToken)
    {
        for (var i = 0; i < 5; i++)
        {
            var candidate = McpOAuthTokenGenerator.GenerateClientId();
            var exists = await dbContext.McpOAuthClients.AnyAsync(
                c => c.ClientId == candidate,
                cancellationToken
            );
            if (!exists)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Failed to generate a unique OAuth client ID.");
    }

    private async Task<GeneratedHashedToken> GenerateUniqueAuthorizationCodeAsync(
        CancellationToken cancellationToken
    )
    {
        for (var i = 0; i < 5; i++)
        {
            var candidate = McpOAuthTokenGenerator.GenerateAuthorizationCode();
            var exists = await dbContext.McpOAuthAuthorizationCodes.AnyAsync(
                c => c.CodeHash == candidate.TokenHash,
                cancellationToken
            );
            if (!exists)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "Failed to generate a unique OAuth authorization code."
        );
    }

    private static IReadOnlyList<string> ValidateAndNormalizeRedirectUris(
        IReadOnlyList<string>? redirectUris,
        bool requireAtLeastOne,
        bool throwProtocolException
    )
    {
        var normalized = new List<string>();
        if (redirectUris is not null)
        {
            foreach (var raw in redirectUris)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var trimmed = raw.Trim();
                if (!McpOAuthTokenGenerator.IsValidRedirectUriSyntax(trimmed, out _))
                {
                    if (throwProtocolException)
                    {
                        throw new McpOAuthProtocolException(
                            "invalid_redirect_uri",
                            $"Redirect URI '{trimmed}' must be a valid HTTPS or localhost callback URL without fragments."
                        );
                    }

                    throw new DomainValidationException(
                        $"Redirect URI '{trimmed}' must be a valid HTTPS or localhost callback URL without fragments.",
                        "Invalid redirect URI"
                    );
                }

                if (!normalized.Contains(trimmed, StringComparer.Ordinal))
                {
                    normalized.Add(trimmed);
                }
            }
        }

        if (requireAtLeastOne && normalized.Count == 0)
        {
            throw new McpOAuthProtocolException(
                "invalid_redirect_uri",
                "At least one valid redirect_uri is required."
            );
        }

        if (normalized.Count > MaxRedirectUrisPerClient)
        {
            if (throwProtocolException)
            {
                throw new McpOAuthProtocolException(
                    "invalid_redirect_uri",
                    $"A maximum of {MaxRedirectUrisPerClient} redirect URIs is allowed."
                );
            }

            throw new DomainValidationException(
                $"A maximum of {MaxRedirectUrisPerClient} redirect URIs is allowed.",
                "Too many redirect URIs"
            );
        }

        return normalized;
    }

    private static string SerializeRedirectUris(
        IReadOnlyList<string> uris,
        bool throwProtocolException
    )
    {
        var json = JsonSerializer.Serialize(uris);
        if (json.Length > MaxRedirectUrisJsonLength)
        {
            if (throwProtocolException)
            {
                throw new McpOAuthProtocolException(
                    "invalid_redirect_uri",
                    "Redirect URIs exceed maximum allowed length."
                );
            }

            throw new DomainValidationException(
                "Redirect URIs exceed maximum allowed length.",
                "Redirect URIs too long"
            );
        }

        return json;
    }

    private static IReadOnlyList<string> DeserializeRedirectUris(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static IReadOnlyList<string> ParseScopes(string? rawScope)
    {
        if (string.IsNullOrWhiteSpace(rawScope))
        {
            return DefaultScopes;
        }

        var parts = rawScope
            .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return parts.Length > 0 ? parts : DefaultScopes;
    }

    private static bool IsValidBase64UrlChallenge(string value)
    {
        if (value.Length < 43 || value.Length > 128)
        {
            return false;
        }

        foreach (var c in value)
        {
            var isValid =
                (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-'
                || c == '_';
            if (!isValid)
            {
                return false;
            }
        }

        return true;
    }

    private static string AppendQueryParameters(
        string baseUri,
        IEnumerable<(string Key, string Value)> parameters
    )
    {
        var uriBuilder = new UriBuilder(baseUri);
        var queryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(uriBuilder.Query))
        {
            var existing = uriBuilder.Query.TrimStart('?');
            if (!string.IsNullOrEmpty(existing))
            {
                queryParts.Add(existing);
            }
        }

        foreach (var (key, value) in parameters)
        {
            queryParts.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}");
        }

        uriBuilder.Query = string.Join("&", queryParts);
        return uriBuilder.Uri.AbsoluteUri;
    }

    private static string? TrimOrNull(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    private static string ResolveEffectiveRole(User user)
    {
        return
            user.IsAdmin
            && (
                string.IsNullOrWhiteSpace(user.Role)
                || string.Equals(user.Role, AppRoles.User, StringComparison.OrdinalIgnoreCase)
            )
            ? AppRoles.Admin
            : (string.IsNullOrWhiteSpace(user.Role) ? AppRoles.User : user.Role);
    }

    private static McpOAuthClientDto MapClientDto(McpOAuthClient client, int activeSessionCount)
    {
        return new McpOAuthClientDto(
            Id: client.Id,
            Name: client.Name,
            ClientId: client.ClientId,
            ClientSecretPrefix: client.ClientSecretPrefix,
            RedirectUris: DeserializeRedirectUris(client.RedirectUrisJson),
            CreatedAt: client.CreatedAt,
            LastUsedAt: client.LastUsedAt,
            RevokedAt: client.RevokedAt,
            IsActive: client.RevokedAt is null,
            ActiveSessionCount: activeSessionCount
        );
    }

    private sealed record ValidatedAuthorizeRequest(
        User User,
        McpOAuthClient Client,
        string RedirectUri,
        string RedirectHost,
        IReadOnlyList<string> Scopes,
        string NormalizedScope,
        string? CodeChallenge,
        string? CodeChallengeMethod
    );
}
