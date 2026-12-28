using System.Runtime.InteropServices;
using App.Core.Maintenance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.Maintenance;

public sealed class ScheduledBackupService(
    IServiceScopeFactory scopeFactory,
    IOptions<ScheduledBackupOptions> options,
    IHostEnvironment environment
) : IScheduledBackupService
{
    private const string FilePrefix = "localroast-auto-backup-";
    private const string FileExtension = ".zip";

    private string ResolveDirectoryPath()
    {
        var configured = options.Value.DirectoryPath;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        return RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
            ? "/data/backups"
            : Path.Combine(environment.ContentRootPath, "App_Data", "backups");
    }

    public Task<ScheduledBackupStatusDto> GetStatusAsync(
        CancellationToken cancellationToken = default
    )
    {
        var cfg = options.Value;
        var dir = ResolveDirectoryPath();
        var files = ListBackupFiles(dir);

        return Task.FromResult(
            new ScheduledBackupStatusDto(
                Enabled: cfg.EnableWorker,
                IntervalHours: Math.Max(1, cfg.IntervalHours),
                RetentionCount: Math.Max(1, cfg.RetentionCount),
                IncludeMedia: cfg.IncludeMedia,
                DirectoryPath: dir,
                Backups: files
            )
        );
    }

    public async Task<ScheduledBackupFileDto> RunBackupNowAsync(
        CancellationToken cancellationToken = default
    )
    {
        var cfg = options.Value;
        var dir = ResolveDirectoryPath();
        Directory.CreateDirectory(dir);

        var fileName = $"{FilePrefix}{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}{FileExtension}";
        var fullPath = Path.Combine(dir, fileName);

        using (var scope = scopeFactory.CreateScope())
        {
            var maintenance =
                scope.ServiceProvider.GetRequiredService<IAppDataMaintenanceService>();
            await using var fs = new FileStream(
                fullPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 65536,
                useAsync: true
            );
            await maintenance.ExportBackupToStreamAsync(
                fs,
                new ExportAppDataBackupRequest(cfg.IncludeMedia),
                cancellationToken
            );
            await fs.FlushAsync(cancellationToken);
        }

        PruneOldBackups(dir, Math.Max(1, cfg.RetentionCount));

        var info = new FileInfo(fullPath);
        return new ScheduledBackupFileDto(info.Name, info.Length, info.CreationTimeUtc);
    }

    private static IReadOnlyList<ScheduledBackupFileDto> ListBackupFiles(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return [];
        }

        return new DirectoryInfo(dir)
            .GetFiles($"{FilePrefix}*{FileExtension}")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new ScheduledBackupFileDto(f.Name, f.Length, f.LastWriteTimeUtc))
            .ToList();
    }

    private static void PruneOldBackups(string dir, int retentionCount)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        var oldFiles = new DirectoryInfo(dir)
            .GetFiles($"{FilePrefix}*{FileExtension}")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Skip(retentionCount)
            .ToList();

        foreach (var file in oldFiles)
        {
            try
            {
                file.Delete();
            }
            catch
            {
                // Best-effort pruning
            }
        }
    }
}
