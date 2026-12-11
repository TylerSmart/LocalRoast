using App.Core.Authentication;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class UserManagementService(
    AppDbContext dbContext,
    IRoleCatalog roleCatalog,
    IEnumerable<IUserDeletionHandler>? deletionHandlers = null,
    TimeProvider? timeProvider = null
) : IUserManagementService
{
    private readonly IReadOnlyList<IUserDeletionHandler> _deletionHandlers =
        deletionHandlers?.ToList() ?? [];
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<UserManagementOverviewDto> GetOverviewAsync(
        Guid actorUserId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureAdminUserAsync(actorUserId, cancellationToken);

        var now = _timeProvider.GetUtcNow();
        var activeTokenCounts = await dbContext
            .PersonalAccessTokens.AsNoTracking()
            .Where(t => t.RevokedAt == null && (!t.ExpiresAt.HasValue || t.ExpiresAt.Value > now))
            .GroupBy(t => t.UserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, cancellationToken);

        var users = await dbContext
            .Users.AsNoTracking()
            .OrderByDescending(u => u.IsAdmin)
            .ThenBy(u => u.Username)
            .ToListAsync(cancellationToken);

        var dtos = users
            .Select(u => MapManagedUser(u, activeTokenCounts.GetValueOrDefault(u.Id, 0)))
            .ToList();

        return new UserManagementOverviewDto(dtos, roleCatalog.GetRoles());
    }

    public async Task<ManagedUserDto> UpdateUserRoleAsync(
        Guid actorUserId,
        Guid targetUserId,
        UpdateUserRoleRequest request,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureAdminUserAsync(actorUserId, cancellationToken);

        if (!roleCatalog.TryGetRole(request.Role, out var targetRoleDef))
        {
            throw new DomainValidationException(
                "The specified role is not recognized by this application.",
                "Invalid role"
            );
        }

        var targetUser = await dbContext.Users.FirstOrDefaultAsync(
            u => u.Id == targetUserId,
            cancellationToken
        );

        if (targetUser is null)
        {
            throw new NotFoundException("The requested user account could not be found.");
        }

        var targetCurrentlyAdmin =
            targetUser.IsAdmin
            || string.Equals(targetUser.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase);

        if (targetUser.Id == actorUserId && !targetRoleDef.IsAdmin)
        {
            throw new DomainValidationException(
                "You cannot remove administrator privileges from your own account.",
                "Cannot demote self"
            );
        }

        if (targetCurrentlyAdmin && !targetRoleDef.IsAdmin)
        {
            var otherAdminExists = await dbContext.Users.AnyAsync(
                u => u.Id != targetUserId && (u.IsAdmin || u.Role == AppRoles.Admin),
                cancellationToken
            );
            if (!otherAdminExists)
            {
                throw new DomainValidationException(
                    "At least one administrator account must remain.",
                    "Last administrator"
                );
            }
        }

        targetUser.Role = targetRoleDef.Name;
        targetUser.IsAdmin = targetRoleDef.IsAdmin;
        await dbContext.SaveChangesAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow();
        var activeTokenCount = await dbContext.PersonalAccessTokens.CountAsync(
            t =>
                t.UserId == targetUserId
                && t.RevokedAt == null
                && (!t.ExpiresAt.HasValue || t.ExpiresAt.Value > now),
            cancellationToken
        );

        return MapManagedUser(targetUser, activeTokenCount);
    }

    public async Task<bool> DeleteUserAsync(
        Guid actorUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureAdminUserAsync(actorUserId, cancellationToken);

        if (targetUserId == actorUserId)
        {
            throw new DomainValidationException(
                "You cannot delete your own account from user management.",
                "Cannot delete self"
            );
        }

        var targetUser = await dbContext.Users.FirstOrDefaultAsync(
            u => u.Id == targetUserId,
            cancellationToken
        );

        if (targetUser is null)
        {
            return false;
        }

        var targetIsAdmin =
            targetUser.IsAdmin
            || string.Equals(targetUser.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase);

        if (targetIsAdmin)
        {
            var otherAdminExists = await dbContext.Users.AnyAsync(
                u => u.Id != targetUserId && (u.IsAdmin || u.Role == AppRoles.Admin),
                cancellationToken
            );
            if (!otherAdminExists)
            {
                throw new DomainValidationException(
                    "At least one administrator account must remain.",
                    "Last administrator"
                );
            }
        }

        foreach (var handler in _deletionHandlers)
        {
            await handler.PrepareForUserDeletionAsync(actorUserId, targetUserId, cancellationToken);
        }

        var redeemedInvites = await dbContext
            .UserInvites.Where(i => i.RedeemedByUserId == targetUserId)
            .ToListAsync(cancellationToken);
        foreach (var invite in redeemedInvites)
        {
            invite.RedeemedByUserId = null;
        }

        var userTokens = await dbContext
            .PersonalAccessTokens.Where(t => t.UserId == targetUserId)
            .ToListAsync(cancellationToken);
        dbContext.PersonalAccessTokens.RemoveRange(userTokens);

        var ownedOAuthClientIds = await dbContext
            .McpOAuthClients.Where(c => c.OwnerUserId == targetUserId)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        var userOAuthTokens = await dbContext
            .McpOAuthTokens.Where(t =>
                t.UserId == targetUserId || ownedOAuthClientIds.Contains(t.OAuthClientId)
            )
            .ToListAsync(cancellationToken);
        dbContext.McpOAuthTokens.RemoveRange(userOAuthTokens);

        var userOAuthCodes = await dbContext
            .McpOAuthAuthorizationCodes.Where(c =>
                c.UserId == targetUserId || ownedOAuthClientIds.Contains(c.OAuthClientId)
            )
            .ToListAsync(cancellationToken);
        dbContext.McpOAuthAuthorizationCodes.RemoveRange(userOAuthCodes);

        var userOAuthClients = await dbContext
            .McpOAuthClients.Where(c => c.OwnerUserId == targetUserId)
            .ToListAsync(cancellationToken);
        dbContext.McpOAuthClients.RemoveRange(userOAuthClients);

        dbContext.Users.Remove(targetUser);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task EnsureAdminUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await dbContext
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null)
        {
            throw new NotFoundException("The authenticated user could not be found.");
        }

        if (
            !user.IsAdmin
            && !string.Equals(user.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new ForbiddenException(
                "Administrator privileges are required to manage user accounts."
            );
        }
    }

    private static ManagedUserDto MapManagedUser(User user, int activeTokenCount)
    {
        var effectiveRole =
            user.IsAdmin
            && (
                string.IsNullOrWhiteSpace(user.Role)
                || string.Equals(user.Role, AppRoles.User, StringComparison.OrdinalIgnoreCase)
            )
                ? AppRoles.Admin
                : (string.IsNullOrWhiteSpace(user.Role) ? AppRoles.User : user.Role);

        return new ManagedUserDto(
            Id: user.Id,
            Username: user.Username,
            Email: user.Email,
            Role: effectiveRole,
            IsAdmin: user.IsAdmin
                || string.Equals(effectiveRole, AppRoles.Admin, StringComparison.OrdinalIgnoreCase),
            HasPassword: !string.IsNullOrEmpty(user.PasswordHash),
            ExternalProvider: user.ExternalProvider,
            CreatedAt: user.CreatedAt,
            ActiveTokenCount: activeTokenCount
        );
    }
}
