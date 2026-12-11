namespace App.Data.Entities;

public sealed class PushSubscription : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    public string Endpoint { get; set; } = string.Empty;

    public string EndpointHash { get; set; } = string.Empty;

    public string P256dh { get; set; } = string.Empty;

    public string Auth { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    public string? UserAgent { get; set; }

    public bool IsEnabled { get; set; } = true;

    public DateTimeOffset? LastDeliveredAt { get; set; }

    public string? LastDeliveryStatus { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
