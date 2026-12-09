using App.Core.Authentication;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace App.Data.Services;

public sealed class AuthService(
    AppDbContext dbContext,
    IPasswordHasher passwordHasher,
    IJwtTokenService jwtTokenService,
    IOidcService oidcService,
    IOptions<JwtOptions> jwtOptions,
    IOptions<RegistrationOptions> registrationOptions,
    TimeProvider? timeProvider = null,
    IRoleCatalog? roleCatalog = null
) : IAuthService
{
    private readonly JwtOptions _jwtOptions = jwtOptions.Value;
    private readonly RegistrationOptions _registrationOptions = registrationOptions.Value;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly IRoleCatalog _roleCatalog = roleCatalog ?? new DefaultRoleCatalog();

    public IReadOnlyList<AuthProviderDto> GetAuthProviders()
    {
        var providers = new List<AuthProviderDto>
        {
            new(Id: "local", Name: "Local Account", IsExternal: false),
        };

        var oidcConfig = oidcService.GetConfiguration();
        if (oidcConfig.Enabled)
        {
            providers.Add(
                new(
                    Id: "oidc",
                    Name: oidcConfig.ProviderName,
                    IsExternal: true,
                    OidcConfig: oidcConfig
                )
            );
        }

        return providers;
    }

    public async Task<RegistrationStatusDto> GetRegistrationStatusAsync(
        string? inviteToken = null,
        CancellationToken cancellationToken = default
    )
    {
        var mode = _registrationOptions.Mode;
        var hasInvite = !string.IsNullOrWhiteSpace(inviteToken);

        if (mode == RegistrationMode.Disabled)
        {
            return new RegistrationStatusDto(
                Mode: mode.ToString(),
                IsRegistrationAllowed: false,
                IsPublicRegistrationOpen: false,
                RequiresInvite: false,
                InviteError: hasInvite
                    ? "New account registration is disabled on this instance."
                    : null
            );
        }

        if (mode == RegistrationMode.Open)
        {
            if (hasInvite)
            {
                var invite = await FindActiveInviteAsync(inviteToken!, cancellationToken);
                return new RegistrationStatusDto(
                    Mode: mode.ToString(),
                    IsRegistrationAllowed: true,
                    IsPublicRegistrationOpen: true,
                    RequiresInvite: false,
                    LockedEmail: invite?.Email,
                    InviteError: invite is null
                        ? "This invitation link is invalid, expired, or has already been used."
                        : null
                );
            }

            return new RegistrationStatusDto(
                Mode: mode.ToString(),
                IsRegistrationAllowed: true,
                IsPublicRegistrationOpen: true,
                RequiresInvite: false
            );
        }

        if (mode == RegistrationMode.FirstUserOnly)
        {
            var hasAnyUser = await dbContext.Users.AsNoTracking().AnyAsync(cancellationToken);
            if (!hasAnyUser)
            {
                if (hasInvite)
                {
                    var invite = await FindActiveInviteAsync(inviteToken!, cancellationToken);
                    return new RegistrationStatusDto(
                        Mode: mode.ToString(),
                        IsRegistrationAllowed: true,
                        IsPublicRegistrationOpen: true,
                        RequiresInvite: false,
                        LockedEmail: invite?.Email,
                        InviteError: invite is null
                            ? "This invitation link is invalid, expired, or has already been used."
                            : null
                    );
                }

                return new RegistrationStatusDto(
                    Mode: mode.ToString(),
                    IsRegistrationAllowed: true,
                    IsPublicRegistrationOpen: true,
                    RequiresInvite: false
                );
            }
        }

        // Post-bootstrap FirstUserOnly or InviteOnly
        if (!hasInvite)
        {
            return new RegistrationStatusDto(
                Mode: mode.ToString(),
                IsRegistrationAllowed: false,
                IsPublicRegistrationOpen: false,
                RequiresInvite: true
            );
        }

        var activeInvite = await FindActiveInviteAsync(inviteToken!, cancellationToken);
        if (activeInvite is null)
        {
            return new RegistrationStatusDto(
                Mode: mode.ToString(),
                IsRegistrationAllowed: false,
                IsPublicRegistrationOpen: false,
                RequiresInvite: true,
                InviteError: "This invitation link is invalid, expired, or has already been used."
            );
        }

        return new RegistrationStatusDto(
            Mode: mode.ToString(),
            IsRegistrationAllowed: true,
            IsPublicRegistrationOpen: false,
            RequiresInvite: true,
            LockedEmail: activeInvite.Email
        );
    }

    public async Task<AuthResponse> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (_registrationOptions.Mode == RegistrationMode.Disabled)
        {
            throw new ForbiddenException("New account registration is disabled on this instance.");
        }

        var normalizedEmail = request.Email.Trim().ToUpperInvariant();
        var normalizedUsername = request.Username.Trim().ToUpperInvariant();

        var hasAnyUser = await dbContext.Users.AnyAsync(cancellationToken);
        var inviteToRedeem = await ValidateRegistrationAccessAsync(
            normalizedEmail,
            request.InviteToken,
            hasAnyUser,
            cancellationToken
        );

        var emailExists = await dbContext.Users.AnyAsync(
            u => u.NormalizedEmail == normalizedEmail,
            cancellationToken
        );
        if (emailExists)
        {
            throw new ConflictException(
                "An account with this email address already exists.",
                "Email already registered"
            );
        }

        var usernameExists = await dbContext.Users.AnyAsync(
            u => u.NormalizedUsername == normalizedUsername,
            cancellationToken
        );
        if (usernameExists)
        {
            throw new ConflictException(
                "The specified username is already in use.",
                "Username taken"
            );
        }

        var now = _timeProvider.GetUtcNow();
        var passwordHash = passwordHasher.HashPassword(request.Password);
        var (assignedRole, assignedIsAdmin) = ResolveAssignedRole(hasAnyUser, inviteToRedeem);
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = request.Email.Trim(),
            NormalizedEmail = normalizedEmail,
            Username = request.Username.Trim(),
            NormalizedUsername = normalizedUsername,
            PasswordHash = passwordHash,
            Role = assignedRole,
            IsAdmin = assignedIsAdmin,
            CreatedAt = now,
            CreatedBy = "System",
            ModifiedAt = now,
            ModifiedBy = "System",
        };

        dbContext.Users.Add(user);

        if (inviteToRedeem is not null)
        {
            inviteToRedeem.RedeemedAt = now;
            inviteToRedeem.RedeemedByUserId = user.Id;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var role = ResolveEffectiveRole(user);
        var userSummary = new UserSummary(
            user.Id,
            user.Email,
            user.Username,
            user.ThemeSettings,
            user.IsAdmin,
            role
        );
        var token = jwtTokenService.GenerateToken(userSummary);

        return new AuthResponse(
            Token: token,
            Id: user.Id,
            Email: user.Email,
            Username: user.Username,
            ExpiresAt: GetExpiresAt(),
            ThemeSettings: user.ThemeSettings,
            IsAdmin: user.IsAdmin,
            Role: role
        );
    }

    public async Task<AuthResponse?> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedEmail = request.Email.Trim().ToUpperInvariant();

        var user = await dbContext.Users.FirstOrDefaultAsync(
            u => u.NormalizedEmail == normalizedEmail,
            cancellationToken
        );

        if (
            user is null
            || string.IsNullOrEmpty(user.PasswordHash)
            || !passwordHasher.VerifyPassword(request.Password, user.PasswordHash)
        )
        {
            return null;
        }

        if (await TryPromoteBootstrapAdminAsync(user, cancellationToken))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var role = ResolveEffectiveRole(user);
        var userSummary = new UserSummary(
            user.Id,
            user.Email,
            user.Username,
            user.ThemeSettings,
            user.IsAdmin,
            role
        );
        var token = jwtTokenService.GenerateToken(userSummary);

        return new AuthResponse(
            Token: token,
            Id: user.Id,
            Email: user.Email,
            Username: user.Username,
            ExpiresAt: GetExpiresAt(),
            ThemeSettings: user.ThemeSettings,
            IsAdmin: user.IsAdmin,
            Role: role
        );
    }

    public async Task<CurrentUserDto?> GetCurrentUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var user = await dbContext
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null)
        {
            return null;
        }

        return new CurrentUserDto(
            user.Id,
            user.Email,
            user.Username,
            user.ThemeSettings,
            user.IsAdmin,
            ResolveEffectiveRole(user)
        );
    }

    public async Task<AuthResponse?> ExternalCallbackAsync(
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ExternalUserPrincipal? principal = null;

        var externalToken = !string.IsNullOrWhiteSpace(request.IdToken)
            ? request.IdToken
            : request.AccessToken;

        if (!string.IsNullOrWhiteSpace(externalToken))
        {
            principal = await oidcService.ValidateIdTokenAsync(externalToken, cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(request.Code))
        {
            principal = await oidcService.ExchangeCodeAsync(
                request.Code,
                request.RedirectUri ?? string.Empty,
                cancellationToken
            );
        }

        if (principal is null)
        {
            return null;
        }

        var userSummary = await ProvisionOrGetExternalUserAsync(
            principal,
            request.InviteToken,
            cancellationToken
        );
        var token = jwtTokenService.GenerateToken(userSummary);

        return new AuthResponse(
            Token: token,
            Id: userSummary.Id,
            Email: userSummary.Email,
            Username: userSummary.Username,
            ExpiresAt: GetExpiresAt(),
            ThemeSettings: userSummary.ThemeSettings,
            IsAdmin: userSummary.IsAdmin,
            Role: userSummary.Role
        );
    }

    public Task<UserSummary> ProvisionOrGetExternalUserAsync(
        ExternalUserPrincipal principal,
        CancellationToken cancellationToken = default
    ) => ProvisionOrGetExternalUserAsync(principal, inviteToken: null, cancellationToken);

    public async Task<UserSummary> ProvisionOrGetExternalUserAsync(
        ExternalUserPrincipal principal,
        string? inviteToken,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedEmail = principal.Email.Trim().ToUpperInvariant();

        // 1. Find by external subject
        var user = await dbContext.Users.FirstOrDefaultAsync(
            u =>
                u.ExternalProvider == principal.Provider
                && u.ExternalSubjectId == principal.SubjectId,
            cancellationToken
        );

        // 2. If not found by external subject, find by email to link account
        if (user is null)
        {
            user = await dbContext.Users.FirstOrDefaultAsync(
                u => u.NormalizedEmail == normalizedEmail,
                cancellationToken
            );

            if (user is not null && string.IsNullOrEmpty(user.ExternalSubjectId))
            {
                user.ExternalProvider = principal.Provider;
                user.ExternalSubjectId = principal.SubjectId;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        if (user is not null)
        {
            if (await TryPromoteBootstrapAdminAsync(user, cancellationToken))
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return new UserSummary(
                user.Id,
                user.Email,
                user.Username,
                user.ThemeSettings,
                user.IsAdmin,
                ResolveEffectiveRole(user)
            );
        }

        // 3. Creating a brand-new external user must pass registration mode / invite / allowlist checks
        if (_registrationOptions.Mode == RegistrationMode.Disabled)
        {
            throw new ForbiddenException("New account registration is disabled on this instance.");
        }

        var hasAnyUser = await dbContext.Users.AnyAsync(cancellationToken);
        var inviteToRedeem = await ValidateRegistrationAccessAsync(
            normalizedEmail,
            inviteToken,
            hasAnyUser,
            cancellationToken
        );

        var baseUsername = !string.IsNullOrWhiteSpace(principal.Name)
            ? principal.Name.Trim()
            : principal.Email.Split('@')[0];

        var username = baseUsername;
        var suffix = 1;
        while (
            await dbContext.Users.AnyAsync(
                u => u.NormalizedUsername == username.ToUpperInvariant(),
                cancellationToken
            )
        )
        {
            username = $"{baseUsername}{suffix++}";
        }

        var now = _timeProvider.GetUtcNow();
        var (assignedRole, assignedIsAdmin) = ResolveAssignedRole(hasAnyUser, inviteToRedeem);
        user = new User
        {
            Id = Guid.NewGuid(),
            Email = principal.Email.Trim(),
            NormalizedEmail = normalizedEmail,
            Username = username,
            NormalizedUsername = username.ToUpperInvariant(),
            ExternalProvider = principal.Provider,
            ExternalSubjectId = principal.SubjectId,
            PasswordHash = string.Empty,
            Role = assignedRole,
            IsAdmin = assignedIsAdmin,
            CreatedAt = now,
            CreatedBy = principal.Provider,
            ModifiedAt = now,
            ModifiedBy = principal.Provider,
        };

        dbContext.Users.Add(user);

        if (inviteToRedeem is not null)
        {
            inviteToRedeem.RedeemedAt = now;
            inviteToRedeem.RedeemedByUserId = user.Id;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return new UserSummary(
            user.Id,
            user.Email,
            user.Username,
            user.ThemeSettings,
            user.IsAdmin,
            ResolveEffectiveRole(user)
        );
    }

    private async Task<UserInvite?> ValidateRegistrationAccessAsync(
        string normalizedEmail,
        string? inviteToken,
        bool hasAnyUser,
        CancellationToken cancellationToken
    )
    {
        if (!string.IsNullOrWhiteSpace(inviteToken))
        {
            var invite = await FindActiveInviteAsync(inviteToken, cancellationToken);
            if (invite is null)
            {
                throw new ForbiddenException(
                    "This invitation link is invalid, expired, or has already been used."
                );
            }

            if (
                !string.IsNullOrWhiteSpace(invite.NormalizedEmail)
                && !string.Equals(invite.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
            )
            {
                throw new DomainValidationException(
                    "This invitation is restricted to a different email address.",
                    "Invitation email mismatch"
                );
            }

            return invite;
        }

        var requiresInviteOrAllowlist =
            _registrationOptions.Mode == RegistrationMode.InviteOnly
            || (_registrationOptions.Mode == RegistrationMode.FirstUserOnly && hasAnyUser);

        if (requiresInviteOrAllowlist && !IsEmailAllowlisted(normalizedEmail))
        {
            throw new ForbiddenException(
                "New account registration is closed. An administrator invitation is required."
            );
        }

        return null;
    }

    private async Task<UserInvite?> FindActiveInviteAsync(
        string inviteToken,
        CancellationToken cancellationToken
    )
    {
        if (!InviteTokenGenerator.IsWellFormedToken(inviteToken))
        {
            return null;
        }

        var hash = InviteTokenGenerator.ComputeSha256Hex(inviteToken);
        var now = _timeProvider.GetUtcNow();

        var invite = await dbContext.UserInvites.FirstOrDefaultAsync(
            i => i.TokenHash == hash,
            cancellationToken
        );

        if (
            invite is null
            || !InviteTokenGenerator.FixedTimeHashEquals(invite.TokenHash, hash)
            || invite.RevokedAt.HasValue
            || invite.RedeemedAt.HasValue
            || invite.ExpiresAt <= now
        )
        {
            return null;
        }

        return invite;
    }

    private bool IsEmailAllowlisted(string normalizedEmail)
    {
        if (_registrationOptions.AllowedEmails.Length == 0)
        {
            return false;
        }

        foreach (var allowed in _registrationOptions.AllowedEmails)
        {
            if (
                !string.IsNullOrWhiteSpace(allowed)
                && string.Equals(
                    allowed.Trim().ToUpperInvariant(),
                    normalizedEmail,
                    StringComparison.Ordinal
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> TryPromoteBootstrapAdminAsync(
        User user,
        CancellationToken cancellationToken
    )
    {
        if (user.IsAdmin)
        {
            return false;
        }

        var hasAnyAdmin = await dbContext.Users.AnyAsync(u => u.IsAdmin, cancellationToken);
        if (hasAnyAdmin)
        {
            return false;
        }

        var earliestUserId = await dbContext
            .Users.AsNoTracking()
            .OrderBy(u => u.CreatedAt)
            .ThenBy(u => u.Id)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (earliestUserId == user.Id)
        {
            user.IsAdmin = true;
            user.Role = AppRoles.Admin;
            return true;
        }

        return false;
    }

    private (string Role, bool IsAdmin) ResolveAssignedRole(
        bool hasAnyUser,
        UserInvite? inviteToRedeem
    )
    {
        if (
            !hasAnyUser
            || (
                _registrationOptions.Mode == RegistrationMode.Open
                && _registrationOptions.GrantAdminOnOpenRegistration
            )
        )
        {
            return (AppRoles.Admin, true);
        }

        if (inviteToRedeem is not null)
        {
            var roleDef = _roleCatalog.GetRequiredRoleOrDefault(inviteToRedeem.Role);
            return (roleDef.Name, roleDef.IsAdmin);
        }

        return (AppRoles.User, false);
    }

    private static string ResolveEffectiveRole(User user)
    {
        if (
            user.IsAdmin
            && (
                string.IsNullOrWhiteSpace(user.Role)
                || string.Equals(user.Role, AppRoles.User, StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            return AppRoles.Admin;
        }

        return string.IsNullOrWhiteSpace(user.Role) ? AppRoles.User : user.Role;
    }

    private DateTimeOffset? GetExpiresAt() =>
        _jwtOptions.ExpirationMinutes > 0
            ? DateTimeOffset.UtcNow.AddMinutes(_jwtOptions.ExpirationMinutes)
            : null;
}
