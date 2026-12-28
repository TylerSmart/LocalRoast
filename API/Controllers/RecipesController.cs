using App.API.Http;
using App.Core.Exceptions;
using App.Core.Recipes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("recipes")]
[Authorize]
public sealed class RecipesController(
    IRecipeService recipeService,
    IExternalRecipeImportService externalRecipeImportService
) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(RecipePagedResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(IReadOnlyList<RecipeSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRecipes(
        [FromQuery] RecipeQueryParameters query,
        CancellationToken cancellationToken
    )
    {
        if (query.Page.HasValue || query.PageSize.HasValue)
        {
            var paged = await recipeService.GetRecipesPagedAsync(query, cancellationToken);
            return Ok(paged);
        }

        var recipes = await recipeService.GetRecipesAsync(query, cancellationToken);
        return Ok(recipes);
    }

    [HttpGet("autocomplete")]
    [ProducesResponseType(
        typeof(IReadOnlyList<RecipeAutocompleteItemDto>),
        StatusCodes.Status200OK
    )]
    public async Task<IActionResult> AutocompleteRecipes(
        [FromQuery] string? query = null,
        [FromQuery] Guid? excludeRecipeId = null,
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default
    )
    {
        var results = await recipeService.SearchRecipeAutocompleteAsync(
            query,
            excludeRecipeId,
            limit,
            cancellationToken
        );
        return Ok(results);
    }

    [HttpGet("source-books")]
    [ProducesResponseType(typeof(IReadOnlyList<SourceBookOptionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSourceBooks(CancellationToken cancellationToken)
    {
        var books = await recipeService.GetSourceBooksAsync(cancellationToken);
        return Ok(books);
    }

    [HttpGet("{id:guid}/similar")]
    [ProducesResponseType(typeof(IReadOnlyList<SimilarRecipeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSimilarRecipes(
        Guid id,
        [FromQuery] int limit = 6,
        CancellationToken cancellationToken = default
    )
    {
        var similar = await recipeService.GetSimilarRecipesAsync(id, limit, cancellationToken);
        return similar is not null ? Ok(similar) : NotFound();
    }

    [HttpPost("bulk-organization")]
    [ProducesResponseType(typeof(BulkRecipeOrganizationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> BulkUpdateRecipeOrganization(
        [FromBody] BulkRecipeOrganizationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await recipeService.BulkUpdateRecipeOrganizationAsync(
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

    [HttpGet("random")]
    [ProducesResponseType(typeof(IReadOnlyList<RecipeDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRandomRecipes(
        [FromQuery] RandomRecipeQueryParameters query,
        CancellationToken cancellationToken = default
    )
    {
        var recipes = await recipeService.GetRandomRecipesAsync(query, cancellationToken);
        return Ok(recipes);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRecipeById(Guid id, CancellationToken cancellationToken)
    {
        var recipe = await recipeService.GetRecipeByIdAsync(id, cancellationToken);
        return recipe is not null ? Ok(recipe) : NotFound();
    }

    [HttpPost]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateRecipe(
        [FromBody] UpsertRecipeRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var recipe = await recipeService.CreateRecipeAsync(request, cancellationToken);
            return CreatedAtAction(nameof(GetRecipeById), new { id = recipe.Id }, recipe);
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

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateRecipe(
        Guid id,
        [FromBody] UpsertRecipeRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var recipe = await recipeService.UpdateRecipeAsync(id, request, cancellationToken);
            return recipe is not null ? Ok(recipe) : NotFound();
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

    [HttpDelete("{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteRecipe(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var deleted = await recipeService.DeleteRecipeAsync(id, cancellationToken);
            return deleted ? NoContent() : NotFound();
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

    [HttpPut("{id:guid}/organization")]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateRecipeOrganization(
        Guid id,
        [FromBody] UpdateRecipeOrganizationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var updated = await recipeService.UpdateRecipeOrganizationAsync(
                id,
                request,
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
    }

    [HttpPost("match-ingredients")]
    [ProducesResponseType(typeof(IReadOnlyList<IngredientMatchResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> MatchRecipesByIngredients(
        [FromBody] IngredientMatchRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var results = await recipeService.MatchRecipesByIngredientsAsync(
                request,
                cancellationToken
            );
            return Ok(results);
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

    [HttpPost("step-amounts/detect")]
    [ProducesResponseType(typeof(IReadOnlyList<DetectedStepAmountDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public IActionResult DetectStepAmounts([FromBody] DetectStepAmountsRequest request) =>
        Ok(recipeService.DetectStepAmounts(request.Instruction));

    [HttpPost("{id:guid}/attachments")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(28_311_552)]
    [ProducesResponseType(typeof(RecipeAttachmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddRecipeAttachment(
        Guid id,
        [FromForm] IFormFile file,
        [FromForm] string? label,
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
                    Detail = "An attachment file is required.",
                }
            );
        }

        try
        {
            var attachment = await recipeService.AddRecipeAttachmentAsync(
                id,
                file.OpenReadStream(),
                file.FileName,
                file.ContentType,
                file.Length,
                label,
                cancellationToken
            );

            return attachment is not null
                ? CreatedAtAction(nameof(GetRecipeById), new { id }, attachment)
                : NotFound();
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

    [HttpDelete("{id:guid}/attachments/{attachmentId:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteRecipeAttachment(
        Guid id,
        Guid attachmentId,
        CancellationToken cancellationToken
    )
    {
        var deleted = await recipeService.DeleteRecipeAttachmentAsync(
            id,
            attachmentId,
            cancellationToken
        );

        return deleted ? NoContent() : NotFound();
    }

    [HttpPost("{id:guid}/refine-now")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> QueueRefinementNow(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var updated = await recipeService.QueueRefinementNowAsync(id, cancellationToken);
            return updated is not null ? Accepted(updated) : NotFound();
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

    [HttpDelete("{id:guid}/refinement-status")]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DismissRefinementFailure(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var updated = await recipeService.DismissRefinementFailureAsync(id, cancellationToken);
        return updated is not null ? Ok(updated) : NotFound();
    }

    [HttpPost("{id:guid}/fork")]
    [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ForkRecipe(
        Guid id,
        [FromBody] ForkRecipeRequest? request,
        CancellationToken cancellationToken
    )
    {
        var forked = await recipeService.ForkRecipeAsync(id, request, cancellationToken);
        return forked is not null
            ? CreatedAtAction(nameof(GetRecipeById), new { id = forked.Id }, forked)
            : NotFound();
    }

    [HttpPost("import-external")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(67_108_864)]
    [ProducesResponseType(typeof(ExternalRecipeImportResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ImportExternalRecipes(
        IFormFile? file,
        [FromForm] ExternalRecipeImportFormat format = ExternalRecipeImportFormat.Auto,
        CancellationToken cancellationToken = default
    )
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Validation Failed",
                    Detail = "A non-empty recipe export file is required.",
                }
            );
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var result = await externalRecipeImportService.ImportAsync(
                stream,
                file.FileName,
                format,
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

    [HttpGet("export/markdown")]
    [Produces("text/markdown")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportCookbookMarkdown(
        [FromQuery] Guid? collectionId = null,
        [FromQuery] Guid[]? recipeIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var details = await LoadRecipesForExportAsync(collectionId, recipeIds, cancellationToken);
        var markdown = RecipeExportFormatter.FormatMarkdownCookbook(details);
        var bytes = System.Text.Encoding.UTF8.GetBytes(markdown);
        return File(bytes, "text/markdown; charset=utf-8", "localroast-cookbook.md");
    }

    [HttpGet("export/printable")]
    [Produces("text/html")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportCookbookPrintable(
        [FromQuery] Guid? collectionId = null,
        [FromQuery] Guid[]? recipeIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var details = await LoadRecipesForExportAsync(collectionId, recipeIds, cancellationToken);
        var html = RecipeExportFormatter.FormatPrintableCookbookHtml(details);
        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
        return File(bytes, "text/html; charset=utf-8", "localroast-cookbook.html");
    }

    private async Task<IReadOnlyList<RecipeDetailDto>> LoadRecipesForExportAsync(
        Guid? collectionId,
        Guid[]? recipeIds,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<Guid> targetIds;
        if (recipeIds is { Length: > 0 })
        {
            targetIds = recipeIds.Distinct().Take(500).ToList();
        }
        else
        {
            var summaries = await recipeService.GetRecipesAsync(
                new RecipeQueryParameters(
                    CollectionId: collectionId,
                    SortBy: RecipeSortBy.Title,
                    SortDirection: RecipeSortDirection.Asc
                ),
                cancellationToken
            );
            targetIds = summaries.Select(s => s.Id).Take(500).ToList();
        }

        var details = new List<RecipeDetailDto>(targetIds.Count);
        foreach (var id in targetIds)
        {
            var detail = await recipeService.GetRecipeByIdAsync(id, cancellationToken);
            if (detail is not null)
            {
                details.Add(detail);
            }
        }
        return details;
    }
}
