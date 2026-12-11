using System.Security.Claims;
using System.Text.Encodings.Web;
using App.Core.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace App.API.Authentication;

public sealed class PersonalAccessTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IPersonalAccessTokenService personalAccessTokenService,
    IMcpOAuthService mcpOAuthService,
    IConfiguration configuration
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? token = null;
        string? authorizationHeader = Request.Headers[HeaderNames.Authorization];
        if (
            !string.IsNullOrWhiteSpace(authorizationHeader)
            && authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        )
        {
            token = authorizationHeader["Bearer ".Length..].Trim();
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return AuthenticateResult.NoResult();
        }

        if (token.StartsWith(PersonalAccessTokenGenerator.Prefix, StringComparison.Ordinal))
        {
            var validatedPat = await personalAccessTokenService.ValidateAndTouchTokenAsync(
                token,
                Context.RequestAborted
            );

            if (validatedPat is null)
            {
                return AuthenticateResult.Fail(
                    "Invalid, revoked, or expired personal access token."
                );
            }

            return AuthenticateResult.Success(
                BuildTicket(
                    validatedPat.UserId,
                    validatedPat.Email,
                    validatedPat.Username,
                    validatedPat.IsAdmin,
                    validatedPat.Role,
                    [
                        new Claim("token_type", "pat"),
                        new Claim("pat_id", validatedPat.TokenId.ToString()),
                    ]
                )
            );
        }

        if (token.StartsWith(McpOAuthTokenGenerator.AccessTokenPrefix, StringComparison.Ordinal))
        {
            var validatedOAuth = await mcpOAuthService.ValidateAndTouchAccessTokenAsync(
                token,
                Context.RequestAborted
            );

            if (validatedOAuth is null)
            {
                return AuthenticateResult.Fail(
                    "Invalid, revoked, or expired MCP OAuth access token."
                );
            }

            return AuthenticateResult.Success(
                BuildTicket(
                    validatedOAuth.UserId,
                    validatedOAuth.Email,
                    validatedOAuth.Username,
                    validatedOAuth.IsAdmin,
                    validatedOAuth.Role,
                    [
                        new Claim("token_type", "mcp_oauth"),
                        new Claim("oauth_client_id", validatedOAuth.ClientId),
                        new Claim("scope", validatedOAuth.Scope),
                    ]
                )
            );
        }

        return AuthenticateResult.Fail(
            $"Personal access token ({PersonalAccessTokenGenerator.Prefix}...) or MCP OAuth access token ({McpOAuthTokenGenerator.AccessTokenPrefix}...) required for /api/mcp."
        );
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var origin = McpOAuthOriginResolver.GetPublicOrigin(Context, configuration);
        var appName = (configuration["App:Name"] ?? "App").Replace("\"", string.Empty);
        var resourceMetadataUrl = $"{origin}/.well-known/oauth-protected-resource/api/mcp";
        var hasAuthHeader = !string.IsNullOrWhiteSpace(Request.Headers[HeaderNames.Authorization]);

        var challenge = hasAuthHeader
            ? $"Bearer realm=\"{appName} MCP\", resource_metadata=\"{resourceMetadataUrl}\", error=\"invalid_token\""
            : $"Bearer realm=\"{appName} MCP\", resource_metadata=\"{resourceMetadataUrl}\"";

        Response.Headers.Append(HeaderNames.WWWAuthenticate, challenge);
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    private AuthenticationTicket BuildTicket(
        Guid userId,
        string email,
        string username,
        bool isAdmin,
        string role,
        IEnumerable<Claim> extraClaims
    )
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new("sub", userId.ToString()),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Name, username),
        };
        claims.AddRange(extraClaims);

        var effectiveRole = string.IsNullOrWhiteSpace(role)
            ? (isAdmin ? AppRoles.Admin : AppRoles.User)
            : role;

        claims.Add(new Claim(ClaimTypes.Role, effectiveRole));
        claims.Add(new Claim("role", effectiveRole));

        if (
            isAdmin
            && !string.Equals(effectiveRole, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
        )
        {
            claims.Add(new Claim(ClaimTypes.Role, AppRoles.Admin));
            claims.Add(new Claim("role", AppRoles.Admin));
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        return new AuthenticationTicket(principal, Scheme.Name);
    }
}
