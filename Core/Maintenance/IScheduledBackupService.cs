namespace App.Core.Maintenance;

public interface IScheduledBackupService
{
    Task<ScheduledBackupStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<ScheduledBackupFileDto> RunBackupNowAsync(CancellationToken cancellationToken = default);
}
