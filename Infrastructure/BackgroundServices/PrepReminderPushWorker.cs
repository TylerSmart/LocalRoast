using App.Core.MealPlans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.BackgroundServices;

public sealed class PrepReminderPushWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PrepReminderPushWorker> logger
) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (
            string.Equals(
                configuration["PrepReminders:EnableWorker"],
                "false",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepPrepRemindersAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "PrepReminderPushWorker sweep failed.");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal async Task SweepPrepRemindersAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var mealPlanService = scope.ServiceProvider.GetRequiredService<IMealPlanService>();
        await mealPlanService.ProcessDuePrepRemindersAsync(cancellationToken);
    }
}
