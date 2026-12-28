using App.Core.Timers;

namespace App.API.Hubs;

public interface IKitchenTimersClient
{
    Task KitchenTimersChanged(KitchenTimersChangedEventDto changeEvent);
}
