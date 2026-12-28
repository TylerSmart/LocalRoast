using App.Core.Maintenance;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.Maintenance;

public sealed class ScheduledBackupWorker(
    IScheduledBackupService scheduledBackupService,
    IOptions<ScheduledBackupOptions> options,
    ILogger<ScheduledBackupWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.EnableWorker)
        {
            return;
        }

        var interval = TimeSpan.FromHours(Math.Max(1, options.Value.IntervalHours));

        // Delay initial check slightly so app startup finishes cleanly
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var status = await scheduledBackupService.GetStatusAsync(stoppingToken);
                var latest = status.Backups.FirstOrDefault();
                if (latest is null || (DateTimeOffset.UtcNow - latest.CreatedAtUtc) >= interval)
                {
                    var created = await scheduledBackupService.RunBackupNowAsync(stoppingToken);
                    logger.LogInformation(
                        "Created scheduled backup snapshot {FileName} ({SizeBytes} bytes).",
                        created.FileName,
                        created.SizeBytes
                    );
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Scheduled backup sweep failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
