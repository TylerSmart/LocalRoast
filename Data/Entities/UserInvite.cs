using App.Core.Authentication;

namespace App.Data.Entities;

public sealed class UserInvite : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CreatedByUserId { get; set; }

    public string Label { get; set; } = string.Empty;

    public string? Email { get; set; }

    public string? NormalizedEmail { get; set; }

    public string Role { get; set; } = AppRoles.User;

    public string TokenPrefix { get; set; } = string.Empty;

    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RedeemedAt { get; set; }

    public Guid? RedeemedByUserId { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User CreatedByUser { get; set; } = null!;

    public User? RedeemedByUser { get; set; }
}
