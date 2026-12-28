using App.API.Http;
using App.Core.Common;
using App.Core.Exceptions;
using App.Core.Ingestion;
using App.Core.Recipes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("ingestion/jobs")]
[Authorize]
public sealed class IngestionJobsController(IIngestionService ingestionService) : ControllerBase
{
    [HttpGet("summary")]
    [ProducesResponseType(typeof(IngestionQueueSummaryDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSummary(CancellationToken cancellationToken)
    {
        var summary = await ingestionService.GetSummaryAsync(cancellationToken);
        return Ok(summary);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResultDto<IngestionJobSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(IReadOnlyList<IngestionJobSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetJobs(
        [FromQuery] IngestionJobStatus? status,
        [FromQuery] string? search,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] bool activeWaiting = false,
        [FromQuery] IngestionJobSortBy sortBy = IngestionJobSortBy.CreatedAt,
        [FromQuery] IngestionJobSortDirection sortDirection = IngestionJobSortDirection.Desc,
        [FromQuery] IngestionChannel? channel = null,
        [FromQuery] string? diagnosticFilter = null,
        CancellationToken cancellationToken = default
    )
    {
        if (page.HasValue || pageSize.HasValue)
        {
            var paged = await ingestionService.GetJobsPagedAsync(
                new IngestionJobQueryParameters(
                    status,
                    search,
                    page ?? 1,
                    pageSize ?? 25,
                    activeWaiting,
                    sortBy,
                    sortDirection,
                    channel,
                    diagnosticFilter
                ),
                cancellationToken
            );
            return Ok(paged);
        }

        var jobs = await ingestionService.GetJobsAsync(status, cancellationToken);
        return Ok(jobs);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(IngestionJobDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetJobById(Guid id, CancellationToken cancellationToken)
    {
        var job = await ingestionService.GetJobByIdAsync(id, cancellationToken);
        return job is not null ? Ok(job) : NotFound();
    }

    [HttpPost("urls")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(
        typeof(IReadOnlyList<IngestionJobSummaryDto>),
        StatusCodes.Status202Accepted
    )]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> EnqueueWebUrls(
        [FromBody] EnqueueWebUrlIngestionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var jobs = await ingestionService.EnqueueWebUrlsAsync(request, cancellationToken);
            return Accepted(jobs);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("text")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(IngestionJobSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> EnqueueRawText(
        [FromBody] EnqueueRawTextIngestionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var job = await ingestionService.EnqueueRawTextAsync(request, cancellationToken);
            return Accepted(job);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("images")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(67_108_864)]
    [ProducesResponseType(typeof(IngestionJobSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> EnqueueImages(
        [FromForm] IFormFileCollection files,
        [FromForm] string? titleHint,
        [FromForm] string? sourceBookTitle,
        [FromForm] int? sourceBookPage,
        CancellationToken cancellationToken
    )
    {
        if (files is null || files.Count == 0)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Validation Failed",
                    Detail = "At least one image file is required.",
                }
            );
        }

        try
        {
            var uploadStreams = files
                .Select(f => new IngestionUploadFileStream(
                    f.OpenReadStream(),
                    f.FileName,
                    f.ContentType,
                    f.Length
                ))
                .ToList();

            var metadata = new EnqueueImageIngestionMetadata(
                TitleHint: titleHint,
                SourceBookTitle: sourceBookTitle,
                SourceBookPage: sourceBookPage
            );

            var job = await ingestionService.EnqueueImagesAsync(
                uploadStreams,
                metadata,
                cancellationToken
            );
            return AcceptedAtAction(nameof(GetJobById), new { id = job.Id }, job);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("pdf")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(28_311_552)]
    [ProducesResponseType(typeof(IngestionJobSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> EnqueuePdf(
        [FromForm] IFormFile file,
        [FromForm] string? titleHint,
        [FromForm] string? sourceBookTitle,
        [FromForm] int? sourceBookPage,
        CancellationToken cancellationToken
    )
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Validation Failed",
                    Detail = "A valid PDF file is required.",
                }
            );
        }

        try
        {
            var uploadStream = new IngestionUploadFileStream(
                file.OpenReadStream(),
                file.FileName,
                file.ContentType,
                file.Length
            );

            var metadata = new EnqueuePdfIngestionMetadata(
                TitleHint: titleHint,
                SourceBookTitle: sourceBookTitle,
                SourceBookPage: sourceBookPage
            );

            var job = await ingestionService.EnqueuePdfAsync(
                uploadStream,
                metadata,
                cancellationToken
            );
            return AcceptedAtAction(nameof(GetJobById), new { id = job.Id }, job);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("pdf/bulk")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(134_217_728)]
    [ProducesResponseType(
        typeof(IReadOnlyList<IngestionJobSummaryDto>),
        StatusCodes.Status202Accepted
    )]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> EnqueuePdfBatch(
        [FromForm] IFormFileCollection files,
        [FromForm] string? sourceBookTitle,
        [FromForm] bool? splitMultiPage,
        CancellationToken cancellationToken
    )
    {
        if (files is null || files.Count == 0)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Validation Failed",
                    Detail = "At least one valid PDF file is required.",
                }
            );
        }

        try
        {
            var uploadStreams = files
                .Select(f => new IngestionUploadFileStream(
                    f.OpenReadStream(),
                    f.FileName,
                    f.ContentType,
                    f.Length
                ))
                .ToList();

            var metadata = new EnqueuePdfBatchMetadata(
                SourceBookTitle: sourceBookTitle,
                SplitMultiPage: splitMultiPage ?? false
            );

            var jobs = await ingestionService.EnqueuePdfBatchAsync(
                uploadStreams,
                metadata,
                cancellationToken
            );
            return Accepted(jobs);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/cover-from-page")]
    [ProducesResponseType(typeof(IngestionJobDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PromoteSourcePageToCover(
        Guid id,
        [FromBody] PromotePageToCoverRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var updated = await ingestionService.PromoteSourcePageToCoverAsync(
                id,
                request.PageNumber,
                cancellationToken
            );
            return updated is not null ? Ok(updated) : NotFound();
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPut("{id:guid}/draft")]
    [ProducesResponseType(typeof(IngestionJobDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SaveDraft(
        Guid id,
        [FromBody] IngestionExtractedDraftDto draft,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var updated = await ingestionService.SaveDraftAsync(id, draft, cancellationToken);
            return updated is not null ? Ok(updated) : NotFound();
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/review-diagnostics")]
    [ProducesResponseType(typeof(IngestionReviewDiagnosticsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReviewDiagnostics(
        Guid id,
        [FromBody] IngestionDraftDiagnosticsRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var diagnostics = await ingestionService.GetReviewDiagnosticsAsync(
                id,
                request.Draft,
                cancellationToken
            );
            return diagnostics is not null ? Ok(diagnostics) : NotFound();
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ApproveAndPublish(
        Guid id,
        [FromBody] IngestionExtractedDraftDto draft,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var recipe = await ingestionService.ApproveAndPublishAsync(
                id,
                draft,
                cancellationToken
            );
            return CreatedAtAction("GetRecipeById", "Recipes", new { id = recipe.Id }, recipe);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/retry")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(IngestionJobSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RetryJob(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var retried = await ingestionService.RetryJobAsync(id, cancellationToken);
            return retried is not null ? Accepted(retried) : NotFound();
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/run-now")]
    [ProducesResponseType(typeof(IngestionJobSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RunJobNow(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var queued = await ingestionService.RunJobNowAsync(id, cancellationToken);
            return queued is not null ? Accepted(queued) : NotFound();
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/refine-now")]
    [ProducesResponseType(typeof(IngestionJobSummaryDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RefineJobNow(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var queued = await ingestionService.RefineJobNowAsync(id, cancellationToken);
            return queued is not null ? Accepted(queued) : NotFound();
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("retry-waiting")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(RetryWaitingJobsResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> RetryAllWaitingJobs(CancellationToken cancellationToken)
    {
        var result = await ingestionService.RetryAllWaitingJobsAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("retry-batch")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(RetryBatchJobsResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> RetryBatchJobs(
        [FromBody] RetryBatchJobsRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await ingestionService.RetryBatchJobsAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DiscardJob(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await ingestionService.DiscardJobAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    [HttpPost("batch-source")]
    [ProducesResponseType(
        typeof(IReadOnlyList<IngestionJobSourceItemDto>),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetBatchJobSources(
        [FromBody] BatchJobSourceRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var sources = await ingestionService.GetBatchJobSourcesAsync(
                request,
                cancellationToken
            );
            return Ok(sources);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/submit-extraction")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(SubmitExternalExtractionResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SubmitExternalExtraction(
        Guid id,
        [FromBody] SubmitExternalExtractionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await ingestionService.SubmitExternalExtractionAsync(
                id,
                request,
                cancellationToken
            );
            return result is not null ? Ok(result) : NotFound();
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("check-duplicates")]
    [ProducesResponseType(typeof(IReadOnlyList<DuplicateUrlMatchDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CheckDuplicateUrls(
        [FromBody] CheckDuplicateUrlsRequest request,
        CancellationToken cancellationToken
    )
    {
        var matches = await ingestionService.CheckDuplicateUrlsAsync(request, cancellationToken);
        return Ok(matches);
    }

    [HttpPost("revalidate-review")]
    [ProducesResponseType(typeof(RevalidateReviewInboxResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevalidateReviewInbox(
        [FromBody] RevalidateReviewInboxRequest? request,
        CancellationToken cancellationToken
    )
    {
        var result = await ingestionService.RevalidateReviewInboxAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpPost("bulk-action")]
    [ProducesResponseType(typeof(BulkIngestionJobActionResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ExecuteBulkJobAction(
        [FromBody] BulkIngestionJobActionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await ingestionService.ExecuteBulkJobActionAsync(
                request,
                cancellationToken
            );
            return Ok(result);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("claim-share/{token}")]
    [ProducesResponseType(
        typeof(IReadOnlyList<IngestionJobSummaryDto>),
        StatusCodes.Status202Accepted
    )]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ClaimShareTarget(
        string token,
        [FromServices] IShareTargetStagingStore stagingStore,
        CancellationToken cancellationToken
    )
    {
        var bundle = stagingStore.TryClaimBundle(token);
        if (bundle is null)
        {
            return NotFound();
        }

        try
        {
            var pdfFiles = bundle
                .Files.Where(f =>
                    string.Equals(
                        Path.GetExtension(f.OriginalFileName),
                        ".pdf",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                .ToList();
            var imageFiles = bundle.Files.Except(pdfFiles).ToList();
            var created = new List<IngestionJobSummaryDto>();

            if (imageFiles.Count > 0)
            {
                var streams = new List<FileStream>();
                try
                {
                    var uploads = new List<IngestionUploadFileStream>();
                    foreach (var f in imageFiles)
                    {
                        var fs = System.IO.File.OpenRead(f.TempPath);
                        streams.Add(fs);
                        uploads.Add(
                            new IngestionUploadFileStream(
                                fs,
                                f.OriginalFileName,
                                f.ContentType,
                                f.ContentLength
                            )
                        );
                    }

                    var job = await ingestionService.EnqueueImagesAsync(
                        uploads,
                        new EnqueueImageIngestionMetadata(TitleHint: bundle.Title),
                        cancellationToken
                    );
                    created.Add(job);
                }
                finally
                {
                    foreach (var s in streams)
                    {
                        await s.DisposeAsync();
                    }
                }
            }

            if (pdfFiles.Count == 1)
            {
                await using var fs = System.IO.File.OpenRead(pdfFiles[0].TempPath);
                var job = await ingestionService.EnqueuePdfAsync(
                    new IngestionUploadFileStream(
                        fs,
                        pdfFiles[0].OriginalFileName,
                        pdfFiles[0].ContentType,
                        pdfFiles[0].ContentLength
                    ),
                    new EnqueuePdfIngestionMetadata(TitleHint: bundle.Title),
                    cancellationToken
                );
                created.Add(job);
            }
            else if (pdfFiles.Count > 1)
            {
                var streams = new List<FileStream>();
                try
                {
                    var uploads = new List<IngestionUploadFileStream>();
                    foreach (var f in pdfFiles)
                    {
                        var fs = System.IO.File.OpenRead(f.TempPath);
                        streams.Add(fs);
                        uploads.Add(
                            new IngestionUploadFileStream(
                                fs,
                                f.OriginalFileName,
                                f.ContentType,
                                f.ContentLength
                            )
                        );
                    }

                    var jobs = await ingestionService.EnqueuePdfBatchAsync(
                        uploads,
                        new EnqueuePdfBatchMetadata(),
                        cancellationToken
                    );
                    created.AddRange(jobs);
                }
                finally
                {
                    foreach (var s in streams)
                    {
                        await s.DisposeAsync();
                    }
                }
            }

            return Accepted(created);
        }
        finally
        {
            stagingStore.CleanupBundle(bundle);
        }
    }
}
