namespace App.Core.Recipes;

public interface ICookLogService
{
    Task<IReadOnlyList<CookLogDto>> GetCookLogsForRecipeAsync(
        Guid recipeId,
        CancellationToken cancellationToken = default
    );

    Task<CookLogMutationResultDto> CreateCookLogAsync(
        Guid recipeId,
        UpsertCookLogRequest request,
        CancellationToken cancellationToken = default
    );

    Task<CookLogMutationResultDto?> UpdateCookLogAsync(
        Guid recipeId,
        Guid cookLogId,
        UpsertCookLogRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteCookLogAsync(
        Guid recipeId,
        Guid cookLogId,
        CancellationToken cancellationToken = default
    );

    Task<CookLogCoverPromotionResultDto?> PromoteCookLogPhotoToCoverAsync(
        Guid recipeId,
        Guid cookLogId,
        CancellationToken cancellationToken = default
    );

    Task<CookJournalPagedResultDto> GetRecentCookJournalAsync(
        int page = 1,
        int pageSize = 20,
        string? search = null,
        int? minRating = null,
        bool withNotesOnly = false,
        bool withPhotosOnly = false,
        CancellationToken cancellationToken = default
    );
}
