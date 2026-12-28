using App.Core.Common;
using App.Core.Recipes;

namespace App.Core.Ingestion;

public interface IIngestionService
{
    Task<IngestionQueueSummaryDto> GetSummaryAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IngestionJobSummaryDto>> GetJobsAsync(
        IngestionJobStatus? status = null,
        CancellationToken cancellationToken = default
    );

    Task<PagedResultDto<IngestionJobSummaryDto>> GetJobsPagedAsync(
        IngestionJobQueryParameters parameters,
        CancellationToken cancellationToken = default
    );

    Task<IngestionJobDetailDto?> GetJobByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<IngestionJobSummaryDto>> EnqueueWebUrlsAsync(
        EnqueueWebUrlIngestionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IngestionJobSummaryDto> EnqueueRawTextAsync(
        EnqueueRawTextIngestionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IngestionJobSummaryDto> EnqueueImagesAsync(
        IReadOnlyList<IngestionUploadFileStream> files,
        EnqueueImageIngestionMetadata metadata,
        CancellationToken cancellationToken = default
    );

    Task<IngestionJobSummaryDto> EnqueuePdfAsync(
        IngestionUploadFileStream file,
        EnqueuePdfIngestionMetadata metadata,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<IngestionJobSummaryDto>> EnqueuePdfBatchAsync(
        IReadOnlyList<IngestionUploadFileStream> files,
        EnqueuePdfBatchMetadata metadata,
        CancellationToken cancellationToken = default
    );

    Task<IngestionJobDetailDto?> PromoteSourcePageToCoverAsync(
        Guid id,
        int pageNumber,
        CancellationToken cancellationToken = default
    );

    Task<IngestionJobDetailDto?> SaveDraftAsync(
        Guid id,
        IngestionExtractedDraftDto draft,
        CancellationToken cancellationToken = default
    );

    Task<RecipeDetailDto> ApproveAndPublishAsync(
        Guid id,
        IngestionExtractedDraftDto draft,
        CancellationToken cancellationToken = default
    );

    Task<IngestionJobSummaryDto?> RetryJobAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Queues a queued, waiting or failed job to run next, even while ingestion is paused.
    /// </summary>
    Task<IngestionJobSummaryDto?> RunJobNowAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Queues an immediate refinement pass for a ReadyForReview or Published ingestion job,
    /// even while ingestion is paused or idle refinement is disabled.
    /// </summary>
    Task<IngestionJobSummaryDto?> RefineJobNowAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<RetryWaitingJobsResultDto> RetryAllWaitingJobsAsync(
        CancellationToken cancellationToken = default
    );

    Task<RetryBatchJobsResultDto> RetryBatchJobsAsync(
        RetryBatchJobsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<RetryBatchJobsResultDto> RetryBatchJobsAsync(
        IReadOnlyList<Guid>? jobIds,
        string? filter = null,
        CancellationToken cancellationToken = default
    );

    Task<IngestionReviewDiagnosticsDto?> GetReviewDiagnosticsAsync(
        Guid id,
        IngestionExtractedDraftDto draft,
        CancellationToken cancellationToken = default
    );

    Task<SubmitExternalExtractionResultDto?> SubmitExternalExtractionAsync(
        Guid id,
        SubmitExternalExtractionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<IngestionJobSourceItemDto>> GetBatchJobSourcesAsync(
        BatchJobSourceRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DiscardJobAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DuplicateUrlMatchDto>> CheckDuplicateUrlsAsync(
        CheckDuplicateUrlsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<RevalidateReviewInboxResultDto> RevalidateReviewInboxAsync(
        RevalidateReviewInboxRequest? request = null,
        CancellationToken cancellationToken = default
    );

    Task<BulkIngestionJobActionResultDto> ExecuteBulkJobActionAsync(
        BulkIngestionJobActionRequest request,
        CancellationToken cancellationToken = default
    );
}
