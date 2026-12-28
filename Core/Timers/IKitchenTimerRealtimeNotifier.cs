namespace App.Core.Timers;

public interface IKitchenTimerRealtimeNotifier
{
    Task NotifyTimersChangedAsync(
        KitchenTimersChangedEventDto changeEvent,
        CancellationToken cancellationToken = default
    );
}
