namespace App.Core.Maintenance;

public sealed record ResetAppDataRequest(bool KeepIngestionJobs = false);

public sealed record ResetAppDataResultDto(
    int DeletedRecipesCount,
    int DeletedMealPlansCount,
    int DeletedShoppingListsCount,
    int DeletedIngestionJobsCount,
    int DeletedFoodItemsCount,
    int DeletedTagsCount,
    int DeletedCollectionsCount,
    DateTimeOffset ResetAt,
    int RestoredDefaultTagsCount = 0,
    int ResetIngestionJobsCount = 0
);

public sealed record ExportAppDataBackupRequest(bool IncludeMedia = true);

public sealed record ImportAppDataBackupResultDto(
    int ImportedRecipesCount,
    int ImportedFoodItemsCount,
    int ImportedTagsCount,
    int ImportedCollectionsCount,
    int ImportedMealPlansCount,
    int ImportedShoppingListsCount,
    int ImportedIngestionJobsCount,
    int ImportedCookLogsCount,
    int ImportedMediaFilesCount,
    DateTimeOffset ImportedAt
);

public sealed record BackfillRecipeTimesResultDto(
    int ScannedCount,
    int UpdatedCount,
    int SkippedAlreadyTimedCount,
    int SkippedNoTimersCount
);

public sealed record BackupArchivePreviewDto(
    string FormatVersion,
    string AppName,
    DateTimeOffset ExportedAtUtc,
    bool IncludeMedia,
    int RecipesCount,
    int FoodItemsCount,
    int TagsCount,
    int CollectionsCount,
    int MealPlanEntriesCount,
    int ShoppingListsCount,
    int IngestionJobsCount,
    int CookLogsCount,
    int MediaFilesCount,
    long TotalArchiveBytes,
    int CurrentRecipesCount,
    int CurrentCookLogsCount,
    int CurrentMealPlanEntriesCount,
    IReadOnlyList<string> Warnings
);

public sealed record ScheduledBackupFileDto(
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAtUtc
);

public sealed record ScheduledBackupStatusDto(
    bool Enabled,
    int IntervalHours,
    int RetentionCount,
    bool IncludeMedia,
    string DirectoryPath,
    IReadOnlyList<ScheduledBackupFileDto> Backups
);
