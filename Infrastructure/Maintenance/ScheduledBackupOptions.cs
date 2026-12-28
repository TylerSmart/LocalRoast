namespace App.Infrastructure.Maintenance;

public sealed class ScheduledBackupOptions
{
    public const string SectionName = "ScheduledBackups";

    public bool EnableWorker { get; set; } = true;

    public string? DirectoryPath { get; set; }

    public int IntervalHours { get; set; } = 24;

    public int RetentionCount { get; set; } = 7;

    public bool IncludeMedia { get; set; }
}
