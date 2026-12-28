using System.ComponentModel.DataAnnotations;
using App.Core.Push;

namespace App.Core.Notifications;

public enum NotificationType
{
    General = 0,
    RecipeImported = 1,
    RecipeReviewNeeded = 2,
    RecipeImportFailed = 3,
    System = 4,
    PrepReminder = 5,
}

public sealed record UserNotificationDto(
    Guid Id,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl,
    bool IsRead,
    DateTimeOffset? ReadAt,
    DateTimeOffset CreatedAt
);

public sealed record NotificationFeedDto(int UnreadCount, IReadOnlyList<UserNotificationDto> Items);

public sealed record UserNotificationPreferenceDto(
    bool NotifyOnGeneral,
    bool NotifyOnRecipeImported,
    bool NotifyOnRecipeReviewNeeded,
    bool NotifyOnRecipeImportFailed,
    bool NotifyOnSystem,
    bool EnableWebPush,
    int? QuietHoursStartUtc,
    int? QuietHoursEndUtc,
    string? TimeZoneId = null,
    bool NotifyOnPrepReminder = false,
    int? PrepReminderLocalHour = null
);

public sealed record UpdateNotificationPreferencesRequest(
    bool NotifyOnGeneral = true,
    bool NotifyOnRecipeImported = true,
    bool NotifyOnRecipeReviewNeeded = true,
    bool NotifyOnRecipeImportFailed = true,
    bool NotifyOnSystem = true,
    bool EnableWebPush = true,
    [Range(0, 23)] int? QuietHoursStartUtc = null,
    [Range(0, 23)] int? QuietHoursEndUtc = null,
    [MaxLength(100)] string? TimeZoneId = null,
    bool NotifyOnPrepReminder = false,
    [Range(0, 23)] int? PrepReminderLocalHour = null
);

public sealed record SyncTimeZoneRequest([Required, MaxLength(100)] string TimeZoneId);

public sealed record CreateNotificationInput(
    Guid UserId,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true,
    string? PushTag = null,
    PushNotificationUrgency Urgency = PushNotificationUrgency.Normal
);

public sealed record BroadcastNotificationInput(
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true,
    string? PushTag = null,
    PushNotificationUrgency Urgency = PushNotificationUrgency.Normal
);
