using App.Core.Authentication;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class LocalRoastUserDeletionHandler(AppDbContext dbContext) : IUserDeletionHandler
{
    public async Task PrepareForUserDeletionAsync(
        Guid actorAdminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default
    )
    {
        var cookLogs = await dbContext
            .CookLogs.Where(c => c.CookedByUserId == targetUserId)
            .ToListAsync(cancellationToken);

        foreach (var cookLog in cookLogs)
        {
            cookLog.CookedByUserId = null;
        }

        var timers = await dbContext
            .KitchenTimers.Where(t => t.OwnerUserId == targetUserId)
            .ToListAsync(cancellationToken);

        foreach (var timer in timers)
        {
            timer.OwnerUserId = null;
        }
    }
}
