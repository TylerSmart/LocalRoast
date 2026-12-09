using System.ComponentModel.DataAnnotations;

namespace App.Core.Authentication;

public sealed record UserInviteDto(
    Guid Id,
    string Label,
    string? Email,
    string TokenPrefix,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RedeemedAt,
    string? RedeemedByUsername,
    DateTimeOffset? RevokedAt,
    bool IsActive,
    string Role = AppRoles.User
)
{
    public bool IsRevoked => RevokedAt is not null;
    public bool IsRedeemed => RedeemedAt is not null;
    public bool IsExpired => ExpiresAt <= DateTimeOffset.UtcNow;
}

public sealed record CreatedUserInviteDto(UserInviteDto Invite, string PlaintextToken);

public sealed record CreateUserInviteRequest(
    [Required, MinLength(2), MaxLength(100)] string Label,
    [EmailAddress, MaxLength(256)] string? Email = null,
    [Range(1, 365)] int ExpirationDays = 7,
    [MaxLength(50)] string Role = AppRoles.User
);
