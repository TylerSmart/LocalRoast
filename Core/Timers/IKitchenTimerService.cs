namespace App.Core.Timers;

public interface IKitchenTimerService
{
    Task<IReadOnlyList<KitchenTimerDto>> GetActiveTimersAsync(
        CancellationToken cancellationToken = default
    );

    Task<KitchenTimerDto> UpsertTimerAsync(
        Guid? userId,
        UpsertKitchenTimerRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteTimerAsync(Guid id, CancellationToken cancellationToken = default);

    Task<int> ClearCompletedAsync(CancellationToken cancellationToken = default);

    Task<int> ProcessDueTimerPushNotificationsAsync(CancellationToken cancellationToken = default);
}
