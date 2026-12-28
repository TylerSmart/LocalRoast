using App.Core.Push;
using App.Core.Timers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.BackgroundServices;

public sealed class KitchenTimerPushWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IOptions<WebPushOptions> webPushOptions,
    ILogger<KitchenTimerPushWorker> logger
) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (
            string.Equals(
                configuration["KitchenTimers:EnablePushWorker"],
                "false",
                StringComparison.OrdinalIgnoreCase
            ) || !webPushOptions.Value.Enabled
        )
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepDueTimersAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "KitchenTimerPushWorker sweep failed.");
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

    internal async Task SweepDueTimersAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var timerService = scope.ServiceProvider.GetRequiredService<IKitchenTimerService>();
        await timerService.ProcessDueTimerPushNotificationsAsync(cancellationToken);
    }
}
