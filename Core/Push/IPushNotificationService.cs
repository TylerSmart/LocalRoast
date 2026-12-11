namespace App.Core.Push;

public interface IPushNotificationService
{
    Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PushSubscriptionDto>> GetUserSubscriptionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<PushSubscriptionDto> SubscribeAsync(
        Guid userId,
        RegisterPushSubscriptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<PushSubscriptionDto?> UpdateSubscriptionAsync(
        Guid userId,
        Guid subscriptionId,
        UpdatePushSubscriptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> UnsubscribeByEndpointAsync(
        Guid userId,
        string endpoint,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteSubscriptionAsync(
        Guid userId,
        Guid subscriptionId,
        CancellationToken cancellationToken = default
    );

    Task<PushDispatchResultDto> SendTestToUserAsync(
        Guid userId,
        Guid? subscriptionId = null,
        CancellationToken cancellationToken = default
    );

    Task<PushDispatchResultDto> SendToUserAsync(
        Guid userId,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default
    );

    Task<PushDispatchResultDto> SendToUsersAsync(
        IEnumerable<Guid> userIds,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default
    );

    Task<PushDispatchResultDto> SendToAllSubscribedUsersAsync(
        PushNotificationMessage message,
        CancellationToken cancellationToken = default
    );
}
