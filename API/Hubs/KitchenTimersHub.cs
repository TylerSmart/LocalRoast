using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace App.API.Hubs;

[Authorize]
public sealed class KitchenTimersHub : Hub<IKitchenTimersClient>
{
    public const string HouseholdGroup = "kitchen-timers:household";

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, HouseholdGroup);
        await base.OnConnectedAsync();
    }
}
