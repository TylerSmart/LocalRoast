using System.ComponentModel;
using System.Security.Claims;
using App.Core.Exceptions;
using App.Core.Mcp;
using App.Core.Recipes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class CookbookMcpTools(
    IMcpCookbookService mcpCookbookService,
    ICookLogService cookLogService,
    IRecipeService recipeService,
    IShareLinkService shareLinkService
)
{
    [McpServerTool(
        Name = "search_recipes",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Search household recipes by keyword query, tag, collection, max cooking time, minimum rating, difficulty, or forgotten favorites."
    )]
    public Task<CallToolResult> SearchRecipesAsync(
        [Description("Keyword query to search titles, descriptions, ingredients, sources, or tags")]
            string? query = null,
        [Description("Tag name, slug, or ID to filter by")] string? tag = null,
        [Description("Collection name, slug, or ID to filter by")] string? collection = null,
        [Description("Maximum total time in minutes")] int? maxTotalTimeMinutes = null,
        [Description("Minimum star rating (1.0 - 5.0)")] decimal? minRating = null,
        [Description("Recipe difficulty (Easy, Medium, Project)")] string? difficulty = null,
        [Description("Filter to favorites (>=4 stars or cooked >=2 times) not made recently")]
            bool forgottenFavoritesOnly = false,
        [Description("Include draft recipes in review inbox")] bool includeDrafts = false,
        [Description("Maximum number of recipes to return (1-100, default 25)")] int limit = 25,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                RecipeDifficulty? diff = null;
                if (
                    !string.IsNullOrWhiteSpace(difficulty)
                    && Enum.TryParse<RecipeDifficulty>(difficulty.Trim(), true, out var parsedDiff)
                )
                {
                    diff = parsedDiff;
                }

                var request = new McpRecipeSearchRequest(
                    Query: query,
                    Tag: tag,
                    Collection: collection,
                    MaxTotalTimeMinutes: maxTotalTimeMinutes,
                    MinRating: minRating,
                    Difficulty: diff,
                    ForgottenFavoritesOnly: forgottenFavoritesOnly,
                    IncludeDrafts: includeDrafts,
                    Limit: limit
                );

                var results = await mcpCookbookService.SearchRecipesAsync(
                    request,
                    cancellationToken
                );
                return results;
            }
        );
    }

    [McpServerTool(
        Name = "get_recipe",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get a full structured recipe with ingredients, sections, steps, step ingredient callouts, timers, and cook history notes by recipe ID or slug."
    )]
    public Task<CallToolResult> GetRecipeAsync(
        [Description("Recipe unique ID (Guid)")] Guid? recipeId = null,
        [Description("Recipe kebab-case URL slug (e.g. 'garlic-butter-pasta')")]
            string? slug = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var detail = await mcpCookbookService.GetRecipeAsync(
                    recipeId,
                    slug,
                    cancellationToken
                );
                if (detail is null)
                {
                    throw new App.Core.Exceptions.NotFoundException("Recipe not found.");
                }

                return detail;
            }
        );
    }

    [McpServerTool(
        Name = "match_recipes_by_ingredients",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Rank saved recipes by matching a list of on-hand ingredient names, reporting resolved canonical food items, unresolved ingredients, and match scores."
    )]
    public Task<CallToolResult> MatchRecipesByIngredientsAsync(
        [Description(
            "List of on-hand ingredient names (e.g. ['chicken thighs', 'cilantro', 'garlic'])"
        )]
            string[] ingredients,
        [Description("Maximum number of matched recipes to return (default 15)")] int limit = 15,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var result = await mcpCookbookService.MatchRecipesByIngredientNamesAsync(
                    ingredients ?? [],
                    limit,
                    cancellationToken
                );
                return result;
            }
        );
    }

    [McpServerTool(
        Name = "list_collections_and_tags",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List all household collections, categorized tags, and supported measurement unit codes."
    )]
    public Task<CallToolResult> ListCollectionsAndTagsAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var taxonomy = await mcpCookbookService.GetHouseholdTaxonomyAsync(
                    cancellationToken
                );
                return taxonomy;
            }
        );
    }

    [McpServerTool(
        Name = "log_recipe_cook",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Record a cook log entry for a recipe (with optional rating 1-5, servings made, notes, cookedAt ISO timestamp, and meal plan entry link)."
    )]
    public Task<CallToolResult> LogRecipeCookAsync(
        [Description("Recipe unique ID (Guid)")] Guid? recipeId = null,
        [Description("Recipe kebab-case URL slug")] string? slug = null,
        [Description("Optional star rating from 1 to 5")] int? rating = null,
        [Description("Optional servings made (e.g. 4)")] decimal? servingsMade = null,
        [Description("Optional cook notes or tweaks")] string? notes = null,
        [Description("Optional ISO-8601 timestamp when cooked")] string? cookedAt = null,
        [Description("Optional meal plan entry ID to mark completed")] Guid? mealPlanEntryId = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var resolvedId = await ResolveRecipeIdAsync(recipeId, slug, cancellationToken);
                DateTimeOffset? parsedCookedAt = null;
                if (!string.IsNullOrWhiteSpace(cookedAt))
                {
                    if (!DateTimeOffset.TryParse(cookedAt.Trim(), out var dto))
                    {
                        throw new DomainValidationException(
                            $"Invalid cookedAt timestamp '{cookedAt}'."
                        );
                    }
                    parsedCookedAt = dto;
                }

                return await cookLogService.CreateCookLogAsync(
                    resolvedId,
                    new UpsertCookLogRequest(
                        CookedAt: parsedCookedAt,
                        ServingsMade: servingsMade,
                        Rating: rating,
                        Notes: notes,
                        MealPlanEntryId: mealPlanEntryId
                    ),
                    cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "list_recent_cook_logs",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List recent household cook journal entries with optional search text, minimum rating, notes-only filter, and pagination."
    )]
    public Task<CallToolResult> ListRecentCookLogsAsync(
        [Description("Optional search query matching recipe title or cook notes")]
            string? search = null,
        [Description("Optional minimum star rating (1-5)")] int? minRating = null,
        [Description("When true, returns only entries with written notes")]
            bool withNotesOnly = false,
        [Description("1-based page number (default 1)")] int page = 1,
        [Description("Page size (1-100, default 20)")] int pageSize = 20,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await cookLogService.GetRecentCookJournalAsync(
                    page: Math.Max(1, page),
                    pageSize: Math.Clamp(pageSize, 1, 100),
                    search: search,
                    minRating: minRating,
                    withNotesOnly: withNotesOnly,
                    withPhotosOnly: false,
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "find_similar_recipes",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Find recipes similar to a given recipe by ID or slug.")]
    public Task<CallToolResult> FindSimilarRecipesAsync(
        [Description("Recipe unique ID (Guid)")] Guid? recipeId = null,
        [Description("Recipe kebab-case URL slug")] string? slug = null,
        [Description("Maximum number of similar recipes to return (1-20, default 6)")]
            int limit = 6,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var resolvedId = await ResolveRecipeIdAsync(recipeId, slug, cancellationToken);
                var results = await recipeService.GetSimilarRecipesAsync(
                    resolvedId,
                    Math.Clamp(limit, 1, 20),
                    cancellationToken
                );
                return results ?? [];
            }
        );
    }

    [McpServerTool(
        Name = "update_recipe_organization",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Update the collections and tags assigned to a recipe by ID or slug. Accepts explicit GUIDs and/or collection/tag names or slugs."
    )]
    public Task<CallToolResult> UpdateRecipeOrganizationAsync(
        [Description("Recipe unique ID (Guid)")] Guid? recipeId = null,
        [Description("Recipe kebab-case URL slug")] string? slug = null,
        [Description("Collection IDs (Guids) to assign")] Guid[]? collectionIds = null,
        [Description("Tag IDs (Guids) to assign")] Guid[]? tagIds = null,
        [Description("Collection names or slugs to assign")] string[]? collectionNames = null,
        [Description("Tag names or slugs to assign")] string[]? tagNames = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var resolvedId = await ResolveRecipeIdAsync(recipeId, slug, cancellationToken);
                List<Guid>? finalCollections = collectionIds?.ToList();
                List<Guid>? finalTags = tagIds?.ToList();

                if (collectionNames is { Length: > 0 } || tagNames is { Length: > 0 })
                {
                    var taxonomy = await mcpCookbookService.GetHouseholdTaxonomyAsync(
                        cancellationToken
                    );

                    if (collectionNames is { Length: > 0 })
                    {
                        finalCollections ??= [];
                        foreach (var raw in collectionNames)
                        {
                            var match = taxonomy.Collections.FirstOrDefault(c =>
                                string.Equals(
                                    c.Name,
                                    raw.Trim(),
                                    StringComparison.OrdinalIgnoreCase
                                )
                                || string.Equals(
                                    c.Slug,
                                    raw.Trim(),
                                    StringComparison.OrdinalIgnoreCase
                                )
                            );
                            if (match is not null && !finalCollections.Contains(match.Id))
                            {
                                finalCollections.Add(match.Id);
                            }
                        }
                    }

                    if (tagNames is { Length: > 0 })
                    {
                        finalTags ??= [];
                        foreach (var raw in tagNames)
                        {
                            var match = taxonomy.Tags.FirstOrDefault(t =>
                                string.Equals(
                                    t.Name,
                                    raw.Trim(),
                                    StringComparison.OrdinalIgnoreCase
                                )
                                || string.Equals(
                                    t.Slug,
                                    raw.Trim(),
                                    StringComparison.OrdinalIgnoreCase
                                )
                            );
                            if (match is not null && !finalTags.Contains(match.Id))
                            {
                                finalTags.Add(match.Id);
                            }
                        }
                    }
                }

                var updated = await recipeService.UpdateRecipeOrganizationAsync(
                    resolvedId,
                    new UpdateRecipeOrganizationRequest(finalCollections, finalTags),
                    cancellationToken
                );
                return updated ?? throw new NotFoundException("Recipe not found.");
            }
        );
    }

    [McpServerTool(
        Name = "create_recipe_share_link",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Create a read-only public share link for a single recipe by ID or slug, with optional label and expiration."
    )]
    public Task<CallToolResult> CreateRecipeShareLinkAsync(
        [Description("Recipe unique ID (Guid)")] Guid? recipeId = null,
        [Description("Recipe kebab-case URL slug")] string? slug = null,
        [Description("Optional human-readable label for the share link")] string? label = null,
        [Description("Optional expiration duration in days from now (1-365)")]
            int? expiresInDays = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var resolvedId = await ResolveRecipeIdAsync(recipeId, slug, cancellationToken);
                DateTimeOffset? expiresAt = expiresInDays is > 0
                    ? DateTimeOffset.UtcNow.AddDays(Math.Clamp(expiresInDays.Value, 1, 365))
                    : null;

                return await shareLinkService.CreateShareLinkAsync(
                    resolvedId,
                    new CreateShareLinkRequest(Label: label, ExpiresAt: expiresAt),
                    cancellationToken
                );
            }
        );
    }

    private async Task<Guid> ResolveRecipeIdAsync(
        Guid? recipeId,
        string? slug,
        CancellationToken cancellationToken
    )
    {
        if (recipeId.HasValue && recipeId.Value != Guid.Empty)
        {
            return recipeId.Value;
        }

        if (!string.IsNullOrWhiteSpace(slug))
        {
            var detail = await mcpCookbookService.GetRecipeAsync(
                slug: slug.Trim(),
                cancellationToken: cancellationToken
            );
            if (detail is not null)
            {
                return detail.Id;
            }
        }

        throw new NotFoundException("Recipe not found. Provide a valid recipeId or slug.");
    }
}
