using System.ComponentModel.DataAnnotations;
using App.Core.Authentication;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class UserInviteService(
    AppDbContext dbContext,
    TimeProvider? timeProvider = null,
    IRoleCatalog? roleCatalog = null
) : IUserInviteService
{
    private const int MaxActiveInvites = 50;
    private static readonly EmailAddressAttribute EmailValidator = new();
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly IRoleCatalog _roleCatalog = roleCatalog ?? new DefaultRoleCatalog();

    public async Task<IReadOnlyList<UserInviteDto>> GetInvitesAsync(
        Guid adminUserId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureAdminUserAsync(adminUserId, cancellationToken);

        var now = _timeProvider.GetUtcNow();
        var invites = await dbContext
            .UserInvites.AsNoTracking()
            .Include(i => i.RedeemedByUser)
            .ToListAsync(cancellationToken);

        return invites
            .OrderByDescending(i => IsInviteActive(i, now))
            .ThenByDescending(i => i.CreatedAt)
            .Select(i => MapDto(i, now))
            .ToList();
    }

    public async Task<CreatedUserInviteDto> CreateInviteAsync(
        Guid adminUserId,
        CreateUserInviteRequest request,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureAdminUserAsync(adminUserId, cancellationToken);

        var trimmedLabel = request.Label?.Trim() ?? string.Empty;
        if (trimmedLabel.Length < 2 || trimmedLabel.Length > 100)
        {
            throw new DomainValidationException(
                "Invitation label must be between 2 and 100 characters long.",
                "Invalid invitation label"
            );
        }

        string? normalizedEmail = null;
        string? trimmedEmail = null;
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            trimmedEmail = request.Email.Trim();
            if (trimmedEmail.Length > 256 || !EmailValidator.IsValid(trimmedEmail))
            {
                throw new DomainValidationException(
                    "Enter a valid email address or leave the field blank.",
                    "Invalid email"
                );
            }

            normalizedEmail = trimmedEmail.ToUpperInvariant();
        }

        if (request.ExpirationDays < 1 || request.ExpirationDays > 365)
        {
            throw new DomainValidationException(
                "Expiration must be between 1 and 365 days.",
                "Invalid expiration"
            );
        }

        var requestedRole = string.IsNullOrWhiteSpace(request.Role) ? AppRoles.User : request.Role;
        if (!_roleCatalog.TryGetRole(requestedRole, out var roleDefinition))
        {
            throw new DomainValidationException(
                "The selected role is not valid for this application.",
                "Invalid role"
            );
        }

        var now = _timeProvider.GetUtcNow();
        var activeCount = await dbContext.UserInvites.CountAsync(
            i => i.RevokedAt == null && i.RedeemedAt == null && i.ExpiresAt > now,
            cancellationToken
        );

        if (activeCount >= MaxActiveInvites)
        {
            throw new DomainValidationException(
                $"Maximum of {MaxActiveInvites} active invitations reached. Revoke unused invitations first.",
                "Invitation limit reached"
            );
        }

        GeneratedInviteToken generated = default;
        var unique = false;
        for (var i = 0; i < 5; i++)
        {
            generated = InviteTokenGenerator.GenerateToken();
            var exists = await dbContext.UserInvites.AnyAsync(
                inv => inv.TokenHash == generated.TokenHash,
                cancellationToken
            );
            if (!exists)
            {
                unique = true;
                break;
            }
        }

        if (!unique)
        {
            throw new InvalidOperationException("Failed to generate a unique invitation token.");
        }

        var invite = new UserInvite
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = adminUserId,
            Label = trimmedLabel,
            Email = trimmedEmail,
            NormalizedEmail = normalizedEmail,
            Role = roleDefinition.Name,
            TokenPrefix = generated.TokenPrefix,
            TokenHash = generated.TokenHash,
            ExpiresAt = now.AddDays(request.ExpirationDays),
        };

        dbContext.UserInvites.Add(invite);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new CreatedUserInviteDto(MapDto(invite, now), generated.PlaintextToken);
    }

    public async Task<UserInviteDto?> RevokeInviteAsync(
        Guid adminUserId,
        Guid inviteId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureAdminUserAsync(adminUserId, cancellationToken);

        var invite = await dbContext
            .UserInvites.Include(i => i.RedeemedByUser)
            .FirstOrDefaultAsync(i => i.Id == inviteId, cancellationToken);

        if (invite is null)
        {
            return null;
        }

        if (invite.RedeemedAt.HasValue)
        {
            throw new DomainValidationException(
                "An invitation that has already been redeemed cannot be revoked.",
                "Invitation already redeemed"
            );
        }

        var now = _timeProvider.GetUtcNow();
        if (invite.RevokedAt is null)
        {
            invite.RevokedAt = now;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return MapDto(invite, now);
    }

    public async Task<bool> DeleteInviteAsync(
        Guid adminUserId,
        Guid inviteId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureAdminUserAsync(adminUserId, cancellationToken);

        var invite = await dbContext.UserInvites.FirstOrDefaultAsync(
            i => i.Id == inviteId,
            cancellationToken
        );

        if (invite is null)
        {
            return false;
        }

        dbContext.UserInvites.Remove(invite);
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
                "Administrator privileges are required to manage user invitations."
            );
        }
    }

    private static bool IsInviteActive(UserInvite invite, DateTimeOffset now) =>
        invite.RevokedAt is null && invite.RedeemedAt is null && invite.ExpiresAt > now;

    private static UserInviteDto MapDto(UserInvite invite, DateTimeOffset now) =>
        new(
            Id: invite.Id,
            Label: invite.Label,
            Email: invite.Email,
            TokenPrefix: invite.TokenPrefix,
            CreatedAt: invite.CreatedAt,
            ExpiresAt: invite.ExpiresAt,
            RedeemedAt: invite.RedeemedAt,
            RedeemedByUsername: invite.RedeemedByUser?.Username,
            RevokedAt: invite.RevokedAt,
            IsActive: IsInviteActive(invite, now),
            Role: string.IsNullOrWhiteSpace(invite.Role) ? AppRoles.User : invite.Role
        );
}
