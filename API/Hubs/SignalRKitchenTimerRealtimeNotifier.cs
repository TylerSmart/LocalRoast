using App.Core.Timers;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace App.API.Hubs;

public sealed class SignalRKitchenTimerRealtimeNotifier(
    IHubContext<KitchenTimersHub, IKitchenTimersClient> hubContext,
    ILogger<SignalRKitchenTimerRealtimeNotifier> logger
) : IKitchenTimerRealtimeNotifier
{
    public async Task NotifyTimersChangedAsync(
        KitchenTimersChangedEventDto changeEvent,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            await hubContext
                .Clients.Group(KitchenTimersHub.HouseholdGroup)
                .KitchenTimersChanged(changeEvent);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to broadcast SignalR kitchen timer update.");
        }
    }
}
