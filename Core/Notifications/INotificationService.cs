namespace App.Core.Notifications;

public interface INotificationService
{
    Task<NotificationFeedDto> GetFeedAsync(
        Guid userId,
        bool unreadOnly = false,
        int limit = 40,
        CancellationToken cancellationToken = default
    );

    Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default);

    Task MarkReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default
    );

    Task MarkAllReadAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<UserNotificationPreferenceDto> GetPreferencesAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<UserNotificationPreferenceDto> UpdatePreferencesAsync(
        Guid userId,
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> SyncTimeZoneIfUnsetAsync(
        Guid userId,
        string timeZoneId,
        CancellationToken cancellationToken = default
    );

    Task<bool> NotifyAsync(
        CreateNotificationInput input,
        CancellationToken cancellationToken = default
    );

    Task<int> NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        BroadcastNotificationInput input,
        CancellationToken cancellationToken = default
    );

    Task<int> NotifyAllUsersAsync(
        BroadcastNotificationInput input,
        CancellationToken cancellationToken = default
    );
}
