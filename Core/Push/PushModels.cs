using System.ComponentModel.DataAnnotations;

namespace App.Core.Push;

public enum PushNotificationUrgency
{
    VeryLow = 0,
    Low = 1,
    Normal = 2,
    High = 3,
}

public sealed record PushConfigDto(bool Enabled, string PublicKey);

public sealed record PushSubscriptionDto(
    Guid Id,
    string DeviceName,
    string EndpointHost,
    string EndpointHash,
    bool IsEnabled,
    DateTimeOffset? LastDeliveredAt,
    string? LastDeliveryStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record RegisterPushSubscriptionRequest(
    [Required, MaxLength(2048)] string Endpoint,
    [Required, MaxLength(256)] string P256dh,
    [Required, MaxLength(128)] string Auth,
    [MaxLength(150)] string? DeviceName = null,
    [MaxLength(512)] string? UserAgent = null
);

public sealed record UnsubscribePushRequest([Required, MaxLength(2048)] string Endpoint);

public sealed record UpdatePushSubscriptionRequest(
    [Required, MaxLength(150)] string DeviceName,
    bool IsEnabled = true
);

public sealed record PushNotificationMessage(
    string Title,
    string Body,
    string? Url = null,
    string? Tag = null,
    string? Icon = null,
    string? Badge = null,
    PushNotificationUrgency Urgency = PushNotificationUrgency.Normal,
    int TtlSeconds = 86400,
    IReadOnlyDictionary<string, string>? Data = null,
    string? Topic = null
);

public sealed record PushDeliveryAttemptDto(
    Guid SubscriptionId,
    string DeviceName,
    bool Success,
    bool SubscriptionExpired,
    string ResponseSummary
);

public sealed record PushDispatchResultDto(
    int SubscriptionsTargeted,
    int SuccessCount,
    int FailureCount,
    int ExpiredRemovedCount,
    IReadOnlyList<PushDeliveryAttemptDto> Attempts
);

public sealed record WebPushSendRequest(
    string Endpoint,
    string P256dh,
    string Auth,
    string PayloadJson,
    string VapidPublicKey,
    string VapidPrivateKey,
    string VapidSubject,
    PushNotificationUrgency Urgency = PushNotificationUrgency.Normal,
    int TtlSeconds = 86400,
    string? Topic = null
);

public sealed record WebPushSendOutcome(
    bool Success,
    bool IsSubscriptionExpired,
    int StatusCode,
    string ResponseSummary
);
