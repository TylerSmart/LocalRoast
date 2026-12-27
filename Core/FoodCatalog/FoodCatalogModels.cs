using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using App.Core.Recipes;

namespace App.Core.FoodCatalog;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FoodItemSortBy
{
    Name = 0,
    RecipeCount = 1,
    CreatedAt = 2,
    ModifiedAt = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FoodItemSortDirection
{
    Asc = 0,
    Desc = 1,
}

public record FoodItemDto(
    Guid Id,
    string Name,
    bool IsPantryStaple,
    IReadOnlyList<string> Aliases,
    int ReferencedRecipeCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    int ReferencedShoppingListItemCount = 0,
    FoodCategory Category = FoodCategory.Other
);

public record FoodItemQueryParameters(
    string? Search = null,
    bool? IsPantryStaple = null,
    int? Page = null,
    int? PageSize = null,
    FoodCategory? Category = null,
    FoodItemSortBy? SortBy = null,
    FoodItemSortDirection? SortDirection = null
);

public record CreateFoodItemRequest(
    [Required, MaxLength(150)] string Name,
    bool IsPantryStaple = false,
    IReadOnlyList<string>? Aliases = null,
    FoodCategory? Category = null
);

public record UpdateFoodItemRequest(
    [Required, MaxLength(150)] string Name,
    bool IsPantryStaple = false,
    IReadOnlyList<string>? Aliases = null,
    FoodCategory? Category = null
);

public record RecipeIngredientMergePatchInput(
    Guid RecipeIngredientId,
    [Required, MaxLength(200)] string DisplayName,
    [MaxLength(200)] string? PreparationNote = null
);

public record MergeFoodItemsRequest(
    Guid TargetFoodItemId,
    [Required, MinLength(1)] IReadOnlyList<Guid> SourceFoodItemIds,
    bool KeepSourceNamesAsAliases = true,
    [MaxLength(150)] string? TargetCanonicalName = null,
    IReadOnlyList<string>? ExplicitAliasesToKeep = null,
    IReadOnlyList<RecipeIngredientMergePatchInput>? RecipeIngredientPatches = null
);

public record MergeFoodItemsResultDto(
    FoodItemDto TargetFoodItem,
    int MergedSourceCount,
    int RepointedRecipeIngredientCount,
    int RepointedShoppingListItemCount,
    int ConsolidatedShoppingListItemCount,
    IReadOnlyList<string> AddedAliases,
    int UpdatedRecipeIngredientCount = 0
);

public record SuggestDuplicateFoodItemsRequest(
    FoodCategory? Category = null,
    [MaxLength(150)] string? Search = null,
    [Range(1, 30)] int MaxGroups = 15
);

public record DuplicateFoodItemMemberDto(
    Guid FoodItemId,
    string Name,
    FoodCategory Category,
    bool IsPantryStaple,
    int ReferencedRecipeCount,
    int ReferencedShoppingListItemCount,
    IReadOnlyList<string> Aliases,
    bool SuggestedKeepAsAlias
);

public record DuplicateRecipeIngredientEditPreviewDto(
    Guid RecipeId,
    string RecipeTitle,
    string RecipeSlug,
    Guid RecipeIngredientId,
    Guid CurrentFoodItemId,
    string CurrentFoodItemName,
    string CurrentDisplayName,
    string? CurrentPreparationNote,
    string? OriginalRawText,
    string ProposedDisplayName,
    string? ProposedPreparationNote,
    bool HasChanges
);

public record DuplicateFoodItemGroupSuggestionDto(
    string GroupId,
    Guid TargetFoodItemId,
    string TargetCurrentName,
    string SuggestedCanonicalName,
    FoodCategory SuggestedCategory,
    string Reason,
    IReadOnlyList<DuplicateFoodItemMemberDto> DuplicateSources,
    IReadOnlyList<DuplicateRecipeIngredientEditPreviewDto> AffectedRecipeIngredients
);

public record SuggestDuplicateFoodItemsResponseDto(
    string ModelUsed,
    int TotalCatalogItemsScanned,
    int CandidateClustersEvaluated,
    IReadOnlyList<DuplicateFoodItemGroupSuggestionDto> Groups
);

public record FoodItemRecipeUsageDto(
    Guid RecipeId,
    string RecipeTitle,
    string RecipeSlug,
    string? ThumbnailImagePath,
    RecipeStatus Status,
    IReadOnlyList<string> IngredientDisplayNames
);

public record UnlinkFoodItemRecipesResultDto(
    Guid FoodItemId,
    int UnlinkedRecipeCount,
    int UnlinkedIngredientCount
);

public record BulkDeleteFoodItemsRequest(
    [Required, MinLength(1), MaxLength(200)] IReadOnlyList<Guid> FoodItemIds,
    bool UnlinkFromRecipes = false
);

public record BulkDeleteFoodItemsResultDto(
    int DeletedCount,
    int UnlinkedRecipeCount,
    int UnlinkedIngredientCount,
    int UnlinkedShoppingListItemCount
);
