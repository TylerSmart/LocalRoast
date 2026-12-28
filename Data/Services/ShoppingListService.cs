using App.Core.Exceptions;
using App.Core.FoodCatalog;
using App.Core.Interfaces;
using App.Core.MealPlans;
using App.Core.Recipes;
using App.Core.Shopping;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class ShoppingListService(
    AppDbContext dbContext,
    IUserContext? userContext = null,
    TimeProvider? timeProvider = null,
    IShoppingRealtimeNotifier? realtimeNotifier = null
) : IShoppingListService
{
    public async Task<IReadOnlyList<ShoppingListSummaryDto>> GetShoppingListsAsync(
        CancellationToken cancellationToken = default
    )
    {
        await ShoppingListSeeder.EnsureDefaultShoppingListAsync(dbContext, cancellationToken);

        return await dbContext
            .ShoppingLists.AsNoTracking()
            .OrderByDescending(l => l.IsDefault)
            .ThenByDescending(l => l.IsPinned)
            .ThenByDescending(l => l.ModifiedAt)
            .ThenBy(l => l.Name)
            .Select(l => new ShoppingListSummaryDto(
                l.Id,
                l.Name,
                l.IsPinned,
                l.Items.Count(i => !i.IsPantryStapleExcluded && !i.IsChecked),
                l.Items.Count(i => !i.IsPantryStapleExcluded && i.IsChecked),
                l.Items.Count(i => i.IsPantryStapleExcluded),
                l.CreatedAt,
                l.ModifiedAt,
                l.IsDefault
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<ShoppingListDetailDto?> GetShoppingListByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var list = await dbContext
            .ShoppingLists.AsNoTracking()
            .AsSplitQuery()
            .Include(l => l.Items)
                .ThenInclude(i => i.FoodItem)
            .Include(l => l.Items)
                .ThenInclude(i => i.Sources)
            .FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

        if (list is null)
        {
            return null;
        }

        var activeItems = list
            .Items.Where(i => !i.IsPantryStapleExcluded && !i.IsChecked)
            .OrderBy(i => i.DisplayName)
            .ThenBy(i => i.Dimension)
            .ThenBy(i => i.SortOrder)
            .Select(MapItemDto)
            .ToList();

        var checkedItems = list
            .Items.Where(i => !i.IsPantryStapleExcluded && i.IsChecked)
            .OrderByDescending(i => i.CheckedAt)
            .ThenBy(i => i.DisplayName)
            .Select(MapItemDto)
            .ToList();

        var excludedPantryItems = list
            .Items.Where(i => i.IsPantryStapleExcluded)
            .OrderBy(i => i.DisplayName)
            .ThenBy(i => i.Dimension)
            .Select(MapItemDto)
            .ToList();

        return new ShoppingListDetailDto(
            list.Id,
            list.Name,
            list.IsPinned,
            activeItems,
            checkedItems,
            excludedPantryItems,
            list.CreatedAt,
            list.ModifiedAt,
            list.IsDefault
        );
    }

    public async Task<ShoppingListDetailDto> CreateShoppingListAsync(
        CreateShoppingListRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 150)
        {
            throw new DomainValidationException(
                "Shopping list name must be between 1 and 150 characters."
            );
        }

        var normName = trimmedName.ToLowerInvariant();
        var exists = await dbContext.ShoppingLists.AnyAsync(
            l => l.NormalizedName == normName,
            cancellationToken
        );
        if (exists)
        {
            throw new ConflictException(
                $"A shopping list with the name '{trimmedName}' already exists."
            );
        }

        var list = new ShoppingList
        {
            Name = trimmedName,
            NormalizedName = normName,
            IsPinned = request.IsPinned,
        };

        dbContext.ShoppingLists.Add(list);
        await dbContext.SaveChangesAsync(cancellationToken);

        var created = (await GetShoppingListByIdAsync(list.Id, cancellationToken))!;
        await BroadcastChangeAsync(ShoppingRealtimeEventType.ListCreated, list.Id, created);
        return created;
    }

    public async Task<ShoppingListDetailDto?> UpdateShoppingListAsync(
        Guid id,
        UpdateShoppingListRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var list = await dbContext.ShoppingLists.FirstOrDefaultAsync(
            l => l.Id == id,
            cancellationToken
        );
        if (list is null)
        {
            return null;
        }

        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 150)
        {
            throw new DomainValidationException(
                "Shopping list name must be between 1 and 150 characters."
            );
        }

        var normName = trimmedName.ToLowerInvariant();
        if (normName != list.NormalizedName)
        {
            var exists = await dbContext.ShoppingLists.AnyAsync(
                l => l.Id != id && l.NormalizedName == normName,
                cancellationToken
            );
            if (exists)
            {
                throw new ConflictException(
                    $"A shopping list with the name '{trimmedName}' already exists."
                );
            }
        }

        list.Name = trimmedName;
        list.NormalizedName = normName;
        list.IsPinned = list.IsDefault || request.IsPinned;

        await dbContext.SaveChangesAsync(cancellationToken);

        var updated = await GetShoppingListByIdAsync(id, cancellationToken);
        if (updated is not null)
        {
            await BroadcastChangeAsync(ShoppingRealtimeEventType.ListUpdated, id, updated);
        }
        return updated;
    }

    public async Task<bool> DeleteShoppingListAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var list = await dbContext.ShoppingLists.FirstOrDefaultAsync(
            l => l.Id == id,
            cancellationToken
        );
        if (list is null)
        {
            return false;
        }

        if (list.IsDefault)
        {
            throw new DomainValidationException(
                "The default shopping list cannot be deleted. Clear its items instead."
            );
        }

        dbContext.ShoppingLists.Remove(list);
        await dbContext.SaveChangesAsync(cancellationToken);
        await BroadcastChangeAsync(ShoppingRealtimeEventType.ListDeleted, id);
        return true;
    }

    public async Task<ShoppingListItemDto?> AddItemAsync(
        Guid shoppingListId,
        CreateShoppingListItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var listExists = await dbContext.ShoppingLists.AnyAsync(
            l => l.Id == shoppingListId,
            cancellationToken
        );
        if (!listExists)
        {
            return null;
        }

        var trimmedDisplayName = request.DisplayName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedDisplayName) || trimmedDisplayName.Length > 200)
        {
            throw new DomainValidationException(
                "Item display name must be between 1 and 200 characters."
            );
        }

        if (request.Quantity.HasValue && request.Quantity.Value <= 0m)
        {
            throw new DomainValidationException("Quantity must be greater than zero.");
        }

        if (
            request.Quantity.HasValue
            && request.MaxQuantity.HasValue
            && request.MaxQuantity.Value < request.Quantity.Value
        )
        {
            throw new DomainValidationException("Max quantity cannot be less than quantity.");
        }

        var foodItemId = request.FoodItemId;
        if (!foodItemId.HasValue)
        {
            var matchedFoodItem = await FindFoodItemByNameAsync(
                trimmedDisplayName,
                cancellationToken
            );
            if (matchedFoodItem is not null)
            {
                foodItemId = matchedFoodItem.Id;
            }
        }

        var dim = ShoppingConsolidator.GetDimension(request.Unit, request.Quantity);

        if (request.ConsolidateIfCompatible)
        {
            var key = ShoppingConsolidator.BuildConsolidationKey(
                foodItemId,
                trimmedDisplayName,
                dim,
                request.Unit,
                request.CustomUnitName
            );

            var existingItems = await dbContext
                .ShoppingListItems.Include(i => i.Sources)
                .Where(i =>
                    i.ShoppingListId == shoppingListId && !i.IsPantryStapleExcluded && !i.IsChecked
                )
                .ToListAsync(cancellationToken);

            var match = existingItems.FirstOrDefault(i =>
                ShoppingConsolidator.BuildConsolidationKey(
                    i.FoodItemId,
                    i.DisplayName,
                    i.Dimension,
                    i.Unit,
                    i.CustomUnitName
                ) == key
            );

            if (match is not null)
            {
                var inputExisting = new ConsolidatableIngredientInput(
                    match.FoodItemId,
                    match.DisplayName,
                    false,
                    match.Quantity,
                    match.MaxQuantity,
                    match.Unit,
                    match.CustomUnitName,
                    match.Notes,
                    ShoppingListSourceKind.Manual,
                    null,
                    null,
                    "Existing",
                    null
                );

                var inputNew = new ConsolidatableIngredientInput(
                    foodItemId,
                    trimmedDisplayName,
                    false,
                    request.Quantity,
                    request.MaxQuantity,
                    request.Unit,
                    request.CustomUnitName,
                    request.Notes,
                    ShoppingListSourceKind.Manual,
                    null,
                    null,
                    "Manual",
                    null
                );

                var consolidated = ShoppingConsolidator.Consolidate([inputExisting, inputNew]);
                if (consolidated.Count > 0)
                {
                    var bucket = consolidated[0];
                    match.Quantity = bucket.Quantity;
                    match.MaxQuantity = bucket.MaxQuantity;
                    match.Unit = bucket.Unit;
                    match.CustomUnitName = bucket.CustomUnitName;
                    match.Dimension = bucket.Dimension;
                    match.Notes = bucket.MergedNotes;
                    if (request.CategoryOverride.HasValue)
                    {
                        match.CategoryOverride = request.CategoryOverride;
                    }

                    await dbContext.SaveChangesAsync(cancellationToken);
                    var updatedExisting = await GetItemDtoByIdAsync(match.Id, cancellationToken);
                    await BroadcastChangeAsync(
                        ShoppingRealtimeEventType.ItemAdded,
                        shoppingListId,
                        changedItem: updatedExisting
                    );
                    return updatedExisting;
                }
            }
        }

        var maxSort =
            await dbContext
                .ShoppingListItems.Where(i =>
                    i.ShoppingListId == shoppingListId && !i.IsPantryStapleExcluded && !i.IsChecked
                )
                .Select(i => (int?)i.SortOrder)
                .MaxAsync(cancellationToken)
            ?? -1;

        var newItem = new ShoppingListItem
        {
            ShoppingListId = shoppingListId,
            FoodItemId = foodItemId,
            DisplayName = trimmedDisplayName,
            Quantity = request.Quantity,
            MaxQuantity = request.MaxQuantity,
            Unit = request.Unit,
            CustomUnitName =
                request.Unit == MeasurementUnit.Custom
                    ? ShoppingConsolidator.ClampString(
                        request.CustomUnitName,
                        ShoppingConsolidator.MaxCustomUnitNameLength
                    )
                    : null,
            Dimension = dim,
            Notes = ShoppingConsolidator.ClampString(
                request.Notes,
                ShoppingConsolidator.MaxNotesLength
            ),
            CategoryOverride = request.CategoryOverride,
            IsPantryStapleExcluded = false,
            IsChecked = false,
            SortOrder = maxSort + 1,
        };

        dbContext.ShoppingListItems.Add(newItem);
        await dbContext.SaveChangesAsync(cancellationToken);

        var createdItem = await GetItemDtoByIdAsync(newItem.Id, cancellationToken);
        await BroadcastChangeAsync(
            ShoppingRealtimeEventType.ItemAdded,
            shoppingListId,
            changedItem: createdItem
        );
        return createdItem;
    }

    public async Task<ShoppingListItemDto?> UpdateItemAsync(
        Guid shoppingListId,
        Guid itemId,
        UpdateShoppingListItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var item = await dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Include(i => i.FoodItem)
            .FirstOrDefaultAsync(
                i => i.Id == itemId && i.ShoppingListId == shoppingListId,
                cancellationToken
            );

        if (item is null)
        {
            return null;
        }

        var trimmedDisplayName = request.DisplayName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedDisplayName) || trimmedDisplayName.Length > 200)
        {
            throw new DomainValidationException(
                "Item display name must be between 1 and 200 characters."
            );
        }

        if (request.Quantity.HasValue && request.Quantity.Value <= 0m)
        {
            throw new DomainValidationException("Quantity must be greater than zero.");
        }

        if (
            request.Quantity.HasValue
            && request.MaxQuantity.HasValue
            && request.MaxQuantity.Value < request.Quantity.Value
        )
        {
            throw new DomainValidationException("Max quantity cannot be less than quantity.");
        }

        item.DisplayName = trimmedDisplayName;
        item.Quantity = request.Quantity;
        item.MaxQuantity = request.MaxQuantity;
        item.Unit = request.Unit;
        item.CustomUnitName =
            request.Unit == MeasurementUnit.Custom ? request.CustomUnitName?.Trim() : null;
        item.Dimension = ShoppingConsolidator.GetDimension(request.Unit, request.Quantity);
        item.Notes = request.Notes?.Trim();
        item.CategoryOverride = request.CategoryOverride;
        item.IsPantryStapleExcluded = request.IsPantryStapleExcluded;

        await dbContext.SaveChangesAsync(cancellationToken);

        var updatedDto = MapItemDto(item);
        await BroadcastChangeAsync(
            ShoppingRealtimeEventType.ItemUpdated,
            shoppingListId,
            changedItem: updatedDto
        );
        return updatedDto;
    }

    public async Task<ShoppingListItemDto?> SetItemCheckedAsync(
        Guid shoppingListId,
        Guid itemId,
        SetShoppingListItemCheckedRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var item = await dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Include(i => i.FoodItem)
            .FirstOrDefaultAsync(
                i => i.Id == itemId && i.ShoppingListId == shoppingListId,
                cancellationToken
            );

        if (item is null)
        {
            return null;
        }

        var (actorId, actorName) = await ResolveActorAsync(cancellationToken);

        if (request.IsChecked)
        {
            item.IsChecked = true;
            item.CheckedAt = (timeProvider ?? TimeProvider.System).GetUtcNow();
            item.CheckedByUserId = actorId;
            item.CheckedByDisplayName = actorName;
            item.IsPantryStapleExcluded = false;
        }
        else
        {
            item.IsChecked = false;
            item.CheckedAt = null;
            item.CheckedByUserId = null;
            item.CheckedByDisplayName = null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var checkedDto = MapItemDto(item);
        await BroadcastChangeAsync(
            ShoppingRealtimeEventType.ItemCheckedChanged,
            shoppingListId,
            changedItem: checkedDto
        );
        return checkedDto;
    }

    public async Task<ShoppingListItemDto?> PromotePantryStapleItemAsync(
        Guid shoppingListId,
        Guid itemId,
        CancellationToken cancellationToken = default
    )
    {
        var item = await dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Include(i => i.FoodItem)
            .FirstOrDefaultAsync(
                i => i.Id == itemId && i.ShoppingListId == shoppingListId,
                cancellationToken
            );

        if (item is null)
        {
            return null;
        }

        if (!item.IsPantryStapleExcluded)
        {
            return MapItemDto(item);
        }

        var targetKey = ShoppingConsolidator.BuildConsolidationKey(
            item.FoodItemId,
            item.DisplayName,
            item.Dimension,
            item.Unit,
            item.CustomUnitName
        );

        var activePeers = await dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Include(i => i.FoodItem)
            .Where(i =>
                i.ShoppingListId == shoppingListId
                && !i.IsPantryStapleExcluded
                && !i.IsChecked
                && i.Id != itemId
            )
            .ToListAsync(cancellationToken);

        var matchingActive = activePeers.FirstOrDefault(i =>
            ShoppingConsolidator.BuildConsolidationKey(
                i.FoodItemId,
                i.DisplayName,
                i.Dimension,
                i.Unit,
                i.CustomUnitName
            ) == targetKey
        );

        if (matchingActive is not null)
        {
            var inputs = new List<ConsolidatableIngredientInput>();

            inputs.Add(
                new ConsolidatableIngredientInput(
                    matchingActive.FoodItemId,
                    matchingActive.DisplayName,
                    false,
                    matchingActive.Quantity,
                    matchingActive.MaxQuantity,
                    matchingActive.Unit,
                    matchingActive.CustomUnitName,
                    matchingActive.Notes,
                    ShoppingListSourceKind.Manual,
                    null,
                    null,
                    "Existing",
                    null
                )
            );

            inputs.Add(
                new ConsolidatableIngredientInput(
                    item.FoodItemId,
                    item.DisplayName,
                    false,
                    item.Quantity,
                    item.MaxQuantity,
                    item.Unit,
                    item.CustomUnitName,
                    item.Notes,
                    ShoppingListSourceKind.Manual,
                    null,
                    null,
                    "Promoted",
                    null
                )
            );

            var consolidated = ShoppingConsolidator.Consolidate(inputs);
            if (consolidated.Count > 0)
            {
                var bucket = consolidated[0];
                matchingActive.Quantity = bucket.Quantity;
                matchingActive.MaxQuantity = bucket.MaxQuantity;
                matchingActive.Unit = bucket.Unit;
                matchingActive.CustomUnitName = bucket.CustomUnitName;
                matchingActive.Dimension = bucket.Dimension;
                matchingActive.Notes = bucket.MergedNotes;

                foreach (var src in item.Sources.ToList())
                {
                    var promotedSource = new ShoppingListItemSource
                    {
                        ShoppingListItemId = matchingActive.Id,
                        SourceKind = src.SourceKind,
                        MealPlanEntryId = src.MealPlanEntryId,
                        RecipeId = src.RecipeId,
                        SourceLabel =
                            ShoppingConsolidator.ClampString(
                                src.SourceLabel,
                                ShoppingConsolidator.MaxSourceLabelLength
                            ) ?? "Manual",
                        ScheduledDate = src.ScheduledDate,
                        ContributedQuantity = src.ContributedQuantity,
                        ContributedMaxQuantity = src.ContributedMaxQuantity,
                    };
                    matchingActive.Sources.Add(promotedSource);
                    dbContext.ShoppingListItemSources.Add(promotedSource);
                }

                dbContext.ShoppingListItems.Remove(item);
                await dbContext.SaveChangesAsync(cancellationToken);

                var promotedMergedDto = MapItemDto(matchingActive);
                await BroadcastChangeAsync(
                    ShoppingRealtimeEventType.ItemPromoted,
                    shoppingListId,
                    changedItem: promotedMergedDto
                );
                return promotedMergedDto;
            }
        }

        item.IsPantryStapleExcluded = false;
        item.IsChecked = false;

        var maxSort =
            await dbContext
                .ShoppingListItems.Where(i =>
                    i.ShoppingListId == shoppingListId && !i.IsPantryStapleExcluded && !i.IsChecked
                )
                .Select(i => (int?)i.SortOrder)
                .MaxAsync(cancellationToken)
            ?? -1;
        item.SortOrder = maxSort + 1;

        await dbContext.SaveChangesAsync(cancellationToken);

        var promotedDto = MapItemDto(item);
        await BroadcastChangeAsync(
            ShoppingRealtimeEventType.ItemPromoted,
            shoppingListId,
            changedItem: promotedDto
        );
        return promotedDto;
    }

    public async Task<bool> DeleteItemAsync(
        Guid shoppingListId,
        Guid itemId,
        CancellationToken cancellationToken = default
    )
    {
        var item = await dbContext.ShoppingListItems.FirstOrDefaultAsync(
            i => i.Id == itemId && i.ShoppingListId == shoppingListId,
            cancellationToken
        );

        if (item is null)
        {
            return false;
        }

        dbContext.ShoppingListItems.Remove(item);
        await dbContext.SaveChangesAsync(cancellationToken);
        await BroadcastChangeAsync(
            ShoppingRealtimeEventType.ItemDeleted,
            shoppingListId,
            deletedItemId: itemId
        );
        return true;
    }

    public async Task<ClearCheckedItemsResultDto?> ClearCheckedItemsAsync(
        Guid shoppingListId,
        CancellationToken cancellationToken = default
    )
    {
        var listExists = await dbContext.ShoppingLists.AnyAsync(
            l => l.Id == shoppingListId,
            cancellationToken
        );
        if (!listExists)
        {
            return null;
        }

        var checkedItems = await dbContext
            .ShoppingListItems.Where(i =>
                i.ShoppingListId == shoppingListId && !i.IsPantryStapleExcluded && i.IsChecked
            )
            .ToListAsync(cancellationToken);

        var count = checkedItems.Count;
        dbContext.ShoppingListItems.RemoveRange(checkedItems);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (count > 0)
        {
            await BroadcastChangeAsync(
                ShoppingRealtimeEventType.CheckedItemsCleared,
                shoppingListId
            );
        }

        return new ClearCheckedItemsResultDto(count);
    }

    public async Task<ClearShoppingListResultDto?> ClearAllItemsAsync(
        Guid shoppingListId,
        CancellationToken cancellationToken = default
    )
    {
        var listExists = await dbContext.ShoppingLists.AnyAsync(
            l => l.Id == shoppingListId,
            cancellationToken
        );
        if (!listExists)
        {
            return null;
        }

        var items = await dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Where(i => i.ShoppingListId == shoppingListId)
            .ToListAsync(cancellationToken);

        var count = items.Count;
        if (count > 0)
        {
            dbContext.ShoppingListItemSources.RemoveRange(items.SelectMany(i => i.Sources));
            dbContext.ShoppingListItems.RemoveRange(items);
            await dbContext.SaveChangesAsync(cancellationToken);
            await BroadcastChangeAsync(ShoppingRealtimeEventType.AllItemsCleared, shoppingListId);
        }

        return new ClearShoppingListResultDto(count);
    }

    public async Task<ShoppingListGenerationPreviewDto?> PreviewGenerateFromMealPlanAsync(
        Guid shoppingListId,
        GenerateFromMealPlanRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ValidateDateRange(request.StartDate, request.EndDate);

        var listExists = await dbContext.ShoppingLists.AnyAsync(
            l => l.Id == shoppingListId,
            cancellationToken
        );
        if (!listExists)
        {
            return null;
        }

        var extraction = await ExtractMealPlanDataAsync(shoppingListId, request, cancellationToken);
        return await BuildPreviewDtoAsync(request, extraction, cancellationToken);
    }

    public async Task<ShoppingListGenerationPreviewDto> PreviewGenerateFromNewListAsync(
        GenerateFromMealPlanRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateDateRange(request.StartDate, request.EndDate);

        var extraction = await ExtractMealPlanDataAsync(null, request, cancellationToken);
        return await BuildPreviewDtoAsync(request, extraction, cancellationToken);
    }

    public async Task<ShoppingListGenerationResultDto> CreateAndGenerateFromMealPlanAsync(
        CreateAndGenerateFromMealPlanRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Generation is null)
        {
            throw new DomainValidationException("Generation parameters are required.");
        }

        ValidateDateRange(request.Generation.StartDate, request.Generation.EndDate);

        var createdList = await CreateShoppingListAsync(
            new CreateShoppingListRequest(request.Name, request.IsPinned),
            cancellationToken
        );

        var result = await GenerateFromMealPlanAsync(
            createdList.Id,
            request.Generation,
            cancellationToken
        );

        return result!;
    }

    private async Task<ShoppingListGenerationPreviewDto> BuildPreviewDtoAsync(
        GenerateFromMealPlanRequest request,
        MealPlanExtractionResult extraction,
        CancellationToken cancellationToken
    )
    {
        var categoryMap = await ResolveBucketCategoriesAsync(
            extraction.ConsolidatedBuckets,
            cancellationToken
        );

        var activeCandidates = extraction
            .ConsolidatedBuckets.Where(b => !extraction.IsPantryStapleExcluded(b))
            .Select(b => MapCandidateDto(b, categoryMap))
            .ToList();

        var excludedPantryCandidates = extraction
            .ConsolidatedBuckets.Where(extraction.IsPantryStapleExcluded)
            .Select(b => MapCandidateDto(b, categoryMap))
            .ToList();

        return new ShoppingListGenerationPreviewDto(
            request.StartDate,
            request.EndDate,
            extraction.EligibleMealsCount,
            extraction.NewMealsToImportCount,
            extraction.IgnoredLeftoversCount,
            extraction.IgnoredNotesCount,
            extraction.AlreadyImportedMeals,
            activeCandidates,
            excludedPantryCandidates
        );
    }

    public async Task<ShoppingListGenerationResultDto?> GenerateFromMealPlanAsync(
        Guid shoppingListId,
        GenerateFromMealPlanRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ValidateDateRange(request.StartDate, request.EndDate);

        var listExists = await dbContext.ShoppingLists.AnyAsync(
            l => l.Id == shoppingListId,
            cancellationToken
        );
        if (!listExists)
        {
            return null;
        }

        var extraction = await ExtractMealPlanDataAsync(shoppingListId, request, cancellationToken);

        if (
            request.DuplicatePolicy == DuplicateMealPolicy.ReplaceAlreadyImported
            && extraction.AlreadyImportedMeals.Count > 0
        )
        {
            var entryIdsToReplace = extraction
                .AlreadyImportedMeals.Select(m => m.MealPlanEntryId)
                .ToHashSet();

            var sourcesToRemove = await dbContext
                .ShoppingListItemSources.Include(s => s.ShoppingListItem)
                .Where(s =>
                    s.ShoppingListItem.ShoppingListId == shoppingListId
                    && s.MealPlanEntryId.HasValue
                    && entryIdsToReplace.Contains(s.MealPlanEntryId.Value)
                )
                .ToListAsync(cancellationToken);

            var affectedItemIds = sourcesToRemove
                .Select(s => s.ShoppingListItemId)
                .Distinct()
                .ToList();

            dbContext.ShoppingListItemSources.RemoveRange(sourcesToRemove);
            await dbContext.SaveChangesAsync(cancellationToken);

            var itemsToCheck = await dbContext
                .ShoppingListItems.Include(i => i.Sources)
                .Where(i => affectedItemIds.Contains(i.Id))
                .ToListAsync(cancellationToken);

            foreach (var item in itemsToCheck)
            {
                if (item.Sources.Count == 0)
                {
                    dbContext.ShoppingListItems.Remove(item);
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var excludedKeys = BuildExcludedKeySet(request.ExcludeConsolidationKeys);
        var activeCount = 0;
        var excludedCount = 0;
        var bucketsToMerge = new List<(ConsolidatedShoppingBucket Bucket, bool IsExcluded)>(
            extraction.ConsolidatedBuckets.Count
        );

        foreach (var bucket in extraction.ConsolidatedBuckets)
        {
            var isExcluded = extraction.IsPantryStapleExcluded(bucket);
            if (
                !isExcluded
                && excludedKeys is not null
                && excludedKeys.Contains(bucket.ConsolidationKey)
            )
            {
                continue;
            }

            if (isExcluded)
            {
                excludedCount++;
            }
            else
            {
                activeCount++;
            }

            bucketsToMerge.Add((bucket, isExcluded));
        }

        await MergeBucketsIntoListAsync(shoppingListId, bucketsToMerge, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        var updatedDetail = (await GetShoppingListByIdAsync(shoppingListId, cancellationToken))!;
        await BroadcastChangeAsync(
            ShoppingRealtimeEventType.ItemsGenerated,
            shoppingListId,
            updatedDetail
        );

        return new ShoppingListGenerationResultDto(
            updatedDetail,
            extraction.NewMealsToImportCount,
            extraction.SkippedDuplicateMealsCount,
            extraction.IgnoredLeftoversCount,
            extraction.IgnoredNotesCount,
            activeCount,
            excludedCount
        );
    }

    public async Task<ShoppingListGenerationResultDto> CreateAndAddRecipeIngredientsAsync(
        CreateAndAddRecipeToShoppingListRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Recipe is null)
        {
            throw new DomainValidationException("Recipe parameters are required.");
        }

        if (request.Recipe.TargetServings is <= 0m)
        {
            throw new DomainValidationException("Target servings must be greater than zero.");
        }

        var recipeExists = await dbContext.Recipes.AnyAsync(
            r => r.Id == request.Recipe.RecipeId,
            cancellationToken
        );
        if (!recipeExists)
        {
            throw new DomainValidationException("Referenced recipe not found.");
        }

        var createdList = await CreateShoppingListAsync(
            new CreateShoppingListRequest(request.Name, request.IsPinned),
            cancellationToken
        );

        var result = await AddRecipeIngredientsAsync(
            createdList.Id,
            request.Recipe,
            cancellationToken
        );

        return result!;
    }

    public async Task<ShoppingListGenerationPreviewDto?> PreviewAddRecipeIngredientsAsync(
        Guid shoppingListId,
        AddRecipeToShoppingListRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.TargetServings is <= 0m)
        {
            throw new DomainValidationException("Target servings must be greater than zero.");
        }

        if (shoppingListId != Guid.Empty)
        {
            var listExists = await dbContext.ShoppingLists.AnyAsync(
                l => l.Id == shoppingListId,
                cancellationToken
            );
            if (!listExists)
            {
                return null;
            }
        }

        var consolidated = await ExtractSingleRecipeBucketsAsync(request, cancellationToken);
        var categoryMap = await ResolveBucketCategoriesAsync(consolidated, cancellationToken);

        bool IsExcluded(ConsolidatedShoppingBucket b) =>
            b.IsPantryStaple
            && !(request.PromotePantryFoodItemIds?.Contains(b.FoodItemId ?? Guid.Empty) ?? false);

        var activeCandidates = consolidated
            .Where(b => !IsExcluded(b))
            .Select(b => MapCandidateDto(b, categoryMap))
            .ToList();

        var excludedPantryCandidates = consolidated
            .Where(IsExcluded)
            .Select(b => MapCandidateDto(b, categoryMap))
            .ToList();

        var today = DateOnly.FromDateTime(
            (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime
        );
        return new ShoppingListGenerationPreviewDto(
            today,
            today,
            1,
            1,
            0,
            0,
            [],
            activeCandidates,
            excludedPantryCandidates
        );
    }

    public async Task<ShoppingListGenerationResultDto?> AddRecipeIngredientsAsync(
        Guid shoppingListId,
        AddRecipeToShoppingListRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.TargetServings is <= 0m)
        {
            throw new DomainValidationException("Target servings must be greater than zero.");
        }

        var listExists = await dbContext.ShoppingLists.AnyAsync(
            l => l.Id == shoppingListId,
            cancellationToken
        );
        if (!listExists)
        {
            return null;
        }

        var consolidated = await ExtractSingleRecipeBucketsAsync(request, cancellationToken);
        var excludedKeys = BuildExcludedKeySet(request.ExcludeConsolidationKeys);
        var activeCount = 0;
        var excludedCount = 0;
        var bucketsToMerge = new List<(ConsolidatedShoppingBucket Bucket, bool IsExcluded)>(
            consolidated.Count
        );

        foreach (var bucket in consolidated)
        {
            var isExcluded =
                bucket.IsPantryStaple
                && !(
                    request.PromotePantryFoodItemIds?.Contains(bucket.FoodItemId ?? Guid.Empty)
                    ?? false
                );

            if (
                !isExcluded
                && excludedKeys is not null
                && excludedKeys.Contains(bucket.ConsolidationKey)
            )
            {
                continue;
            }

            if (isExcluded)
            {
                excludedCount++;
            }
            else
            {
                activeCount++;
            }

            bucketsToMerge.Add((bucket, isExcluded));
        }

        await MergeBucketsIntoListAsync(shoppingListId, bucketsToMerge, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        var updatedDetail = (await GetShoppingListByIdAsync(shoppingListId, cancellationToken))!;
        await BroadcastChangeAsync(
            ShoppingRealtimeEventType.ItemsGenerated,
            shoppingListId,
            updatedDetail
        );

        return new ShoppingListGenerationResultDto(
            updatedDetail,
            1,
            0,
            0,
            0,
            activeCount,
            excludedCount
        );
    }

    public async Task<IReadOnlyList<FrequentShoppingItemDto>> GetFrequentItemsAsync(
        int limit = 12,
        CancellationToken cancellationToken = default
    )
    {
        var safeLimit = Math.Clamp(limit, 1, 30);

        var rows = await dbContext
            .ShoppingListItems.AsNoTracking()
            .Where(i =>
                !i.IsPantryStapleExcluded && (i.FoodItem == null || !i.FoodItem.IsPantryStaple)
            )
            .Select(i => new
            {
                i.FoodItemId,
                FoodItemName = i.FoodItem != null ? i.FoodItem.Name : null,
                FoodItemCategory = i.FoodItem != null ? (FoodCategory?)i.FoodItem.Category : null,
                i.DisplayName,
                i.CategoryOverride,
                IsManual = !i.Sources.Any(),
                i.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return [];
        }

        return rows.GroupBy(
                r =>
                    r.FoodItemId.HasValue
                        ? $"fi:{r.FoodItemId.Value:N}"
                        : $"name:{r.DisplayName.Trim().ToLowerInvariant()}",
                StringComparer.OrdinalIgnoreCase
            )
            .Select(g =>
            {
                var latest = g.OrderByDescending(x => x.IsManual)
                    .ThenByDescending(x => x.CreatedAt)
                    .First();
                var name = latest.FoodItemName ?? latest.DisplayName.Trim();
                var category =
                    latest.CategoryOverride
                    ?? latest.FoodItemCategory
                    ?? FoodCategoryClassifier.Classify(name);
                var score = g.Sum(x => x.IsManual ? 2 : 1);
                return new
                {
                    Dto = new FrequentShoppingItemDto(latest.FoodItemId, name, category, g.Count()),
                    Score = score,
                    HasManual = g.Any(x => x.IsManual),
                    LatestCreated = g.Max(x => x.CreatedAt),
                };
            })
            .Where(x => x.HasManual || x.Dto.OccurrenceCount >= 2)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.LatestCreated)
            .ThenBy(x => x.Dto.DisplayName)
            .Take(safeLimit)
            .Select(x => x.Dto)
            .ToList();
    }

    public async Task<IReadOnlyList<RecentPurchasedFoodDto>> GetRecentPurchasedFoodItemsAsync(
        int limit = 12,
        CancellationToken cancellationToken = default
    )
    {
        var safeLimit = Math.Clamp(limit, 1, 30);

        var checkedRows = await dbContext
            .ShoppingListItems.AsNoTracking()
            .Where(i =>
                i.IsChecked
                && i.FoodItemId.HasValue
                && i.FoodItem != null
                && !i.FoodItem.IsPantryStaple
            )
            .OrderByDescending(i => i.ModifiedAt)
            .Select(i => new
            {
                FoodItemId = i.FoodItemId!.Value,
                Name = i.FoodItem!.Name,
                LastSeenAt = i.ModifiedAt,
            })
            .Take(120)
            .ToListAsync(cancellationToken);

        var sourceRows = checkedRows;
        if (sourceRows.Count == 0)
        {
            sourceRows = await dbContext
                .ShoppingListItems.AsNoTracking()
                .Where(i =>
                    i.FoodItemId.HasValue && i.FoodItem != null && !i.FoodItem.IsPantryStaple
                )
                .OrderByDescending(i => i.ModifiedAt)
                .Select(i => new
                {
                    FoodItemId = i.FoodItemId!.Value,
                    Name = i.FoodItem!.Name,
                    LastSeenAt = i.ModifiedAt,
                })
                .Take(120)
                .ToListAsync(cancellationToken);
        }

        return sourceRows
            .GroupBy(x => x.FoodItemId)
            .Select(g =>
            {
                var latest = g.OrderByDescending(x => x.LastSeenAt).First();
                return new RecentPurchasedFoodDto(
                    latest.FoodItemId,
                    latest.Name,
                    latest.LastSeenAt
                );
            })
            .OrderByDescending(x => x.LastSeenAt)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(safeLimit)
            .ToList();
    }

    private async Task<IReadOnlyList<ConsolidatedShoppingBucket>> ExtractSingleRecipeBucketsAsync(
        AddRecipeToShoppingListRequest request,
        CancellationToken cancellationToken
    )
    {
        var recipe = await dbContext
            .Recipes.AsNoTracking()
            .Include(r => r.Ingredients)
                .ThenInclude(i => i.FoodItem)
            .FirstOrDefaultAsync(r => r.Id == request.RecipeId, cancellationToken);

        if (recipe is null)
        {
            throw new DomainValidationException("Referenced recipe not found.");
        }

        var targetServings = request.TargetServings ?? recipe.BaseServings;
        var scale = recipe.BaseServings > 0m ? targetServings / recipe.BaseServings : 1m;

        var allInputs = new List<ConsolidatableIngredientInput>();
        var visitedRecipes = new HashSet<Guid> { recipe.Id };
        var foodFamilyLookup = await LoadFoodHierarchyLookupAsync(cancellationToken);

        await CollectRecipeInputsAsync(
            recipe,
            scale,
            request.IncludeSubRecipes,
            request.IncludeOptionalIngredients,
            recipe.Title,
            null,
            null,
            ShoppingListSourceKind.SingleRecipe,
            visitedRecipes,
            allInputs,
            foodFamilyLookup,
            cancellationToken
        );

        return ShoppingConsolidator.Consolidate(allInputs);
    }

    private static void ValidateDateRange(DateOnly startDate, DateOnly endDate)
    {
        if (endDate < startDate)
        {
            throw new DomainValidationException(
                "End date must be greater than or equal to start date."
            );
        }

        if ((endDate.DayNumber - startDate.DayNumber) > 92)
        {
            throw new DomainValidationException("Date range cannot exceed 92 days.");
        }
    }

    private sealed record MealPlanExtractionResult(
        int EligibleMealsCount,
        int NewMealsToImportCount,
        int SkippedDuplicateMealsCount,
        int IgnoredLeftoversCount,
        int IgnoredNotesCount,
        IReadOnlyList<AlreadyImportedMealDto> AlreadyImportedMeals,
        IReadOnlyList<ConsolidatedShoppingBucket> ConsolidatedBuckets,
        Func<ConsolidatedShoppingBucket, bool> IsPantryStapleExcluded
    );

    private async Task<MealPlanExtractionResult> ExtractMealPlanDataAsync(
        Guid? shoppingListId,
        GenerateFromMealPlanRequest request,
        CancellationToken cancellationToken
    )
    {
        var firstSunday = MealPlanDateHelper.NormalizeToSunday(request.StartDate);
        var lastSaturday = MealPlanDateHelper.NormalizeToSunday(request.EndDate).AddDays(6);

        var q = dbContext.MealPlanEntries.AsNoTracking().Include(e => e.Recipe).AsQueryable();

        if (request.IncludeOnDeck)
        {
            q = q.Where(e =>
                (
                    !e.IsOnDeck
                    && e.ScheduledDate >= request.StartDate
                    && e.ScheduledDate <= request.EndDate
                )
                || (e.IsOnDeck && e.WeekStartDate >= firstSunday && e.WeekStartDate <= lastSaturday)
            );
        }
        else
        {
            q = q.Where(e =>
                !e.IsOnDeck
                && e.ScheduledDate >= request.StartDate
                && e.ScheduledDate <= request.EndDate
            );
        }

        var rawEntries = await q.ToListAsync(cancellationToken);

        var ignoredLeftovers = rawEntries.Count(e =>
            e.IsLeftovers || e.EntryType == MealPlanEntryType.Leftovers
        );
        var ignoredNotes = rawEntries.Count(e =>
            !e.IsLeftovers && (e.EntryType == MealPlanEntryType.FreeformNote || e.RecipeId == null)
        );

        var candidateEntries = rawEntries
            .Where(e =>
                !e.IsLeftovers && e.EntryType == MealPlanEntryType.Recipe && e.RecipeId.HasValue
            )
            .ToList();

        var existingSources = shoppingListId.HasValue
            ? await dbContext
                .ShoppingListItemSources.AsNoTracking()
                .Where(s =>
                    s.ShoppingListItem.ShoppingListId == shoppingListId.Value
                    && s.MealPlanEntryId != null
                )
                .Select(s => s.MealPlanEntryId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken)
            : [];

        var alreadyImportedSet = existingSources.ToHashSet();

        var alreadyImportedMeals = candidateEntries
            .Where(e => alreadyImportedSet.Contains(e.Id))
            .Select(e => new AlreadyImportedMealDto(
                e.Id,
                e.Recipe?.Title ?? e.CustomTitle ?? "Meal",
                e.ScheduledDate,
                e.IsOnDeck
            ))
            .ToList();

        List<MealPlanEntry> entriesToProcess;
        int skippedDuplicates;

        if (request.DuplicatePolicy == DuplicateMealPolicy.SkipAlreadyImported)
        {
            entriesToProcess = candidateEntries
                .Where(e => !alreadyImportedSet.Contains(e.Id))
                .ToList();
            skippedDuplicates = alreadyImportedMeals.Count;
        }
        else
        {
            entriesToProcess = candidateEntries;
            skippedDuplicates = 0;
        }

        var allInputs = new List<ConsolidatableIngredientInput>();
        var recipeIds = entriesToProcess.Select(e => e.RecipeId!.Value).Distinct().ToList();
        var foodFamilyLookup = await LoadFoodHierarchyLookupAsync(cancellationToken);

        var recipesMap = await dbContext
            .Recipes.AsNoTracking()
            .Include(r => r.Ingredients)
                .ThenInclude(i => i.FoodItem)
            .Where(r => recipeIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r, cancellationToken);

        foreach (var entry in entriesToProcess)
        {
            if (!recipesMap.TryGetValue(entry.RecipeId!.Value, out var recipe))
            {
                continue;
            }

            var targetServings = entry.TargetServings ?? recipe.BaseServings;
            var scale = recipe.BaseServings > 0m ? targetServings / recipe.BaseServings : 1m;
            var label = ShoppingConsolidator.FormatMealPlanSourceLabel(
                entry.ScheduledDate,
                entry.IsOnDeck,
                recipe.Title
            );

            var visited = new HashSet<Guid> { recipe.Id };

            await CollectRecipeInputsAsync(
                recipe,
                scale,
                request.IncludeSubRecipes,
                request.IncludeOptionalIngredients,
                label,
                entry.Id,
                entry.ScheduledDate,
                ShoppingListSourceKind.MealPlanEntry,
                visited,
                allInputs,
                foodFamilyLookup,
                cancellationToken
            );
        }

        var buckets = ShoppingConsolidator.Consolidate(allInputs);

        bool IsExcluded(ConsolidatedShoppingBucket b) =>
            b.IsPantryStaple
            && !(request.PromotePantryFoodItemIds?.Contains(b.FoodItemId ?? Guid.Empty) ?? false);

        return new MealPlanExtractionResult(
            candidateEntries.Count,
            entriesToProcess.Count,
            skippedDuplicates,
            ignoredLeftovers,
            ignoredNotes,
            alreadyImportedMeals,
            buckets,
            IsExcluded
        );
    }

    private sealed record FoodHierarchyNode(
        Guid Id,
        string Name,
        bool IsPantryStaple,
        Guid? ParentFoodItemId
    );

    private async Task<Dictionary<Guid, FoodHierarchyNode>> LoadFoodHierarchyLookupAsync(
        CancellationToken cancellationToken
    )
    {
        var hasParents = await dbContext
            .FoodItems.AsNoTracking()
            .AnyAsync(f => f.ParentFoodItemId != null, cancellationToken);
        if (!hasParents)
        {
            return [];
        }

        return await dbContext
            .FoodItems.AsNoTracking()
            .Select(f => new FoodHierarchyNode(f.Id, f.Name, f.IsPantryStaple, f.ParentFoodItemId))
            .ToDictionaryAsync(f => f.Id, cancellationToken);
    }

    private static (Guid Id, string Name, bool IsPantryStaple, string? ChildNote) ResolveRootFood(
        Guid foodItemId,
        string currentName,
        bool currentIsPantryStaple,
        IReadOnlyDictionary<Guid, FoodHierarchyNode> hierarchy
    )
    {
        if (hierarchy.Count == 0 || !hierarchy.TryGetValue(foodItemId, out var node))
        {
            return (foodItemId, currentName, currentIsPantryStaple, null);
        }

        if (!node.ParentFoodItemId.HasValue)
        {
            return (foodItemId, currentName, currentIsPantryStaple, null);
        }

        var originalChildName = node.Name;
        var visited = new HashSet<Guid> { node.Id };
        var cursor = node;
        while (
            cursor.ParentFoodItemId.HasValue
            && hierarchy.TryGetValue(cursor.ParentFoodItemId.Value, out var parent)
            && visited.Add(parent.Id)
        )
        {
            cursor = parent;
        }

        return cursor.Id == foodItemId
            ? (foodItemId, currentName, currentIsPantryStaple, null)
            : (cursor.Id, cursor.Name, cursor.IsPantryStaple, originalChildName);
    }

    private async Task CollectRecipeInputsAsync(
        Recipe recipe,
        decimal scaleFactor,
        bool includeSubRecipes,
        bool includeOptional,
        string sourceLabel,
        Guid? mealPlanEntryId,
        DateOnly? scheduledDate,
        ShoppingListSourceKind sourceKind,
        HashSet<Guid> visitedRecipes,
        List<ConsolidatableIngredientInput> targetInputs,
        IReadOnlyDictionary<Guid, FoodHierarchyNode> foodFamilyLookup,
        CancellationToken cancellationToken
    )
    {
        foreach (var ing in recipe.Ingredients.OrderBy(i => i.SortOrder))
        {
            if (!includeOptional && ing.IsOptional)
            {
                continue;
            }

            if (ing.LinkedRecipeId.HasValue && includeSubRecipes)
            {
                var subRecipeId = ing.LinkedRecipeId.Value;
                if (!visitedRecipes.Contains(subRecipeId))
                {
                    visitedRecipes.Add(subRecipeId);
                    var subRecipe = await dbContext
                        .Recipes.AsNoTracking()
                        .Include(r => r.Ingredients)
                            .ThenInclude(i => i.FoodItem)
                        .FirstOrDefaultAsync(r => r.Id == subRecipeId, cancellationToken);

                    if (subRecipe is not null)
                    {
                        var preferred = ing.GetPreferredMeasurement();
                        RecipeMeasurement? altMeasure =
                            ing.PreferAlternativeMeasurement
                                ? new RecipeMeasurement(
                                    ing.Quantity,
                                    ing.Unit,
                                    ing.MaxQuantity,
                                    ing.CustomUnitName
                                )
                            : ing.AlternativeQuantity.HasValue && ing.AlternativeUnit.HasValue
                                ? new RecipeMeasurement(
                                    ing.AlternativeQuantity,
                                    ing.AlternativeUnit,
                                    ing.AlternativeMaxQuantity,
                                    ing.AlternativeCustomUnitName
                                )
                            : null;
                        var batchMultiplier = CulinaryMath.ComputeSubRecipeBatchMultiplier(
                            preferred.Quantity,
                            preferred.Unit,
                            preferred.CustomUnitName,
                            ing.OriginalRawText,
                            altMeasure,
                            subRecipe.BaseServings,
                            subRecipe.YieldDisplay
                        );
                        var subScale = scaleFactor * batchMultiplier;
                        await CollectRecipeInputsAsync(
                            subRecipe,
                            subScale,
                            includeSubRecipes,
                            includeOptional,
                            ShoppingConsolidator.ClampString(
                                $"{sourceLabel} ({subRecipe.Title})",
                                ShoppingConsolidator.MaxSourceLabelLength
                            ) ?? sourceLabel,
                            mealPlanEntryId,
                            scheduledDate,
                            sourceKind,
                            visitedRecipes,
                            targetInputs,
                            foodFamilyLookup,
                            cancellationToken
                        );
                    }
                }
                continue;
            }

            var isUnresolvedRecipeReference = !string.IsNullOrWhiteSpace(ing.UnresolvedRecipeTitle);
            var foodItemId = isUnresolvedRecipeReference ? null : ing.FoodItemId;
            var foodItemName = isUnresolvedRecipeReference
                ? ing.UnresolvedRecipeTitle
                : ing.FoodItem?.Name;
            var isPantryStaple = ing.FoodItem?.IsPantryStaple ?? false;

            if (foodItemId is null && !isUnresolvedRecipeReference)
            {
                var matched = await FindFoodItemByNameAsync(ing.DisplayName, cancellationToken);
                if (matched is not null)
                {
                    foodItemId = matched.Id;
                    foodItemName = matched.Name;
                    isPantryStaple = matched.IsPantryStaple;
                }
            }

            var effectiveNotes = ing.PreparationNote;
            if (foodItemId.HasValue && !isUnresolvedRecipeReference)
            {
                var (rootId, rootName, rootStaple, childNote) = ResolveRootFood(
                    foodItemId.Value,
                    foodItemName ?? ing.DisplayName,
                    isPantryStaple,
                    foodFamilyLookup
                );
                if (rootId != foodItemId.Value)
                {
                    foodItemId = rootId;
                    foodItemName = rootName;
                    isPantryStaple = rootStaple;
                    if (
                        !string.IsNullOrWhiteSpace(childNote)
                        && !string.Equals(childNote, rootName, StringComparison.OrdinalIgnoreCase)
                    )
                    {
                        effectiveNotes = string.IsNullOrWhiteSpace(effectiveNotes)
                            ? childNote
                            : $"{effectiveNotes}; {childNote}";
                    }
                }
            }

            var measurement = ing.GetPreferredMeasurement();
            var qty = measurement.Quantity.HasValue
                ? measurement.Quantity.Value * scaleFactor
                : (decimal?)null;
            var maxQty = measurement.MaxQuantity.HasValue
                ? measurement.MaxQuantity.Value * scaleFactor
                : (decimal?)null;

            targetInputs.Add(
                new ConsolidatableIngredientInput(
                    foodItemId,
                    foodItemName ?? ing.DisplayName,
                    isPantryStaple,
                    qty,
                    maxQty,
                    measurement.Unit,
                    measurement.CustomUnitName,
                    effectiveNotes,
                    sourceKind,
                    mealPlanEntryId,
                    recipe.Id,
                    sourceLabel,
                    scheduledDate
                )
            );
        }
    }

    private async Task MergeBucketsIntoListAsync(
        Guid shoppingListId,
        IReadOnlyList<(ConsolidatedShoppingBucket Bucket, bool IsExcluded)> bucketsToMerge,
        CancellationToken cancellationToken
    )
    {
        if (bucketsToMerge.Count == 0)
        {
            return;
        }

        var existingItems = await dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Where(i => i.ShoppingListId == shoppingListId && !i.IsChecked)
            .ToListAsync(cancellationToken);

        var nextActiveSortOrder =
            existingItems.Where(i => !i.IsPantryStapleExcluded).Select(i => (int?)i.SortOrder).Max()
                + 1
            ?? 0;
        var nextExcludedSortOrder =
            existingItems.Where(i => i.IsPantryStapleExcluded).Select(i => (int?)i.SortOrder).Max()
                + 1
            ?? 0;

        var itemsByKey = new Dictionary<(bool IsExcluded, string Key), ShoppingListItem>();
        foreach (var existing in existingItems)
        {
            var key = ShoppingConsolidator.BuildConsolidationKey(
                existing.FoodItemId,
                existing.DisplayName,
                existing.Dimension,
                existing.Unit,
                existing.CustomUnitName
            );
            itemsByKey.TryAdd((existing.IsPantryStapleExcluded, key), existing);
        }

        foreach (var (bucket, isPantryStapleExcluded) in bucketsToMerge)
        {
            if (
                itemsByKey.TryGetValue(
                    (isPantryStapleExcluded, bucket.ConsolidationKey),
                    out var match
                )
            )
            {
                var inputs = new List<ConsolidatableIngredientInput>
                {
                    new(
                        match.FoodItemId,
                        match.DisplayName,
                        isPantryStapleExcluded,
                        match.Quantity,
                        match.MaxQuantity,
                        match.Unit,
                        match.CustomUnitName,
                        match.Notes,
                        ShoppingListSourceKind.Manual,
                        null,
                        null,
                        "Existing",
                        null
                    ),
                    new(
                        bucket.FoodItemId,
                        bucket.DisplayName,
                        isPantryStapleExcluded,
                        bucket.Quantity,
                        bucket.MaxQuantity,
                        bucket.Unit,
                        bucket.CustomUnitName,
                        bucket.MergedNotes,
                        ShoppingListSourceKind.Manual,
                        null,
                        null,
                        "New",
                        null
                    ),
                };

                var consolidated = ShoppingConsolidator.Consolidate(inputs);
                if (consolidated.Count > 0)
                {
                    var combined = consolidated[0];
                    match.Quantity = combined.Quantity;
                    match.MaxQuantity = combined.MaxQuantity;
                    match.Unit = combined.Unit;
                    match.CustomUnitName = ShoppingConsolidator.ClampString(
                        combined.CustomUnitName,
                        ShoppingConsolidator.MaxCustomUnitNameLength
                    );
                    match.Dimension = combined.Dimension;
                    match.Notes = ShoppingConsolidator.ClampString(
                        combined.MergedNotes,
                        ShoppingConsolidator.MaxNotesLength
                    );
                }

                foreach (var src in bucket.Sources)
                {
                    var newSource = new ShoppingListItemSource
                    {
                        ShoppingListItemId = match.Id,
                        SourceKind = src.SourceKind,
                        MealPlanEntryId = src.MealPlanEntryId,
                        RecipeId = src.RecipeId,
                        SourceLabel =
                            ShoppingConsolidator.ClampString(
                                src.SourceLabel,
                                ShoppingConsolidator.MaxSourceLabelLength
                            ) ?? "Recipe",
                        ScheduledDate = src.ScheduledDate,
                        ContributedQuantity = src.QuantityInConsolidatedUnit,
                        ContributedMaxQuantity = src.MaxQuantityInConsolidatedUnit,
                    };
                    match.Sources.Add(newSource);
                    dbContext.ShoppingListItemSources.Add(newSource);
                }
            }
            else
            {
                var sortOrder = isPantryStapleExcluded
                    ? nextExcludedSortOrder++
                    : nextActiveSortOrder++;

                var newItem = new ShoppingListItem
                {
                    ShoppingListId = shoppingListId,
                    FoodItemId = bucket.FoodItemId,
                    DisplayName =
                        ShoppingConsolidator.ClampString(
                            bucket.DisplayName,
                            ShoppingConsolidator.MaxDisplayNameLength
                        ) ?? bucket.DisplayName,
                    Quantity = bucket.Quantity,
                    MaxQuantity = bucket.MaxQuantity,
                    Unit = bucket.Unit,
                    CustomUnitName = ShoppingConsolidator.ClampString(
                        bucket.CustomUnitName,
                        ShoppingConsolidator.MaxCustomUnitNameLength
                    ),
                    Dimension = bucket.Dimension,
                    Notes = ShoppingConsolidator.ClampString(
                        bucket.MergedNotes,
                        ShoppingConsolidator.MaxNotesLength
                    ),
                    IsPantryStapleExcluded = isPantryStapleExcluded,
                    IsChecked = false,
                    SortOrder = sortOrder,
                };

                foreach (var src in bucket.Sources)
                {
                    newItem.Sources.Add(
                        new ShoppingListItemSource
                        {
                            ShoppingListItemId = newItem.Id,
                            SourceKind = src.SourceKind,
                            MealPlanEntryId = src.MealPlanEntryId,
                            RecipeId = src.RecipeId,
                            SourceLabel =
                                ShoppingConsolidator.ClampString(
                                    src.SourceLabel,
                                    ShoppingConsolidator.MaxSourceLabelLength
                                ) ?? "Recipe",
                            ScheduledDate = src.ScheduledDate,
                            ContributedQuantity = src.QuantityInConsolidatedUnit,
                            ContributedMaxQuantity = src.MaxQuantityInConsolidatedUnit,
                        }
                    );
                }

                dbContext.ShoppingListItems.Add(newItem);
                itemsByKey[(isPantryStapleExcluded, bucket.ConsolidationKey)] = newItem;
            }
        }
    }

    private async Task<ShoppingListItemDto?> GetItemDtoByIdAsync(
        Guid itemId,
        CancellationToken cancellationToken
    )
    {
        var item = await dbContext
            .ShoppingListItems.AsNoTracking()
            .Include(i => i.FoodItem)
            .Include(i => i.Sources)
            .FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);

        return item is not null ? MapItemDto(item) : null;
    }

    private static ShoppingListItemDto MapItemDto(ShoppingListItem i)
    {
        var formatted = CulinaryMath.ScaleAndConvert(
            i.Quantity,
            i.MaxQuantity,
            i.Unit,
            i.CustomUnitName,
            1m,
            UnitSystem.Original
        );

        var sources = i
            .Sources.Select(s => new ShoppingListItemSourceDto(
                s.Id,
                s.SourceKind,
                s.MealPlanEntryId,
                s.RecipeId,
                s.SourceLabel,
                s.ScheduledDate,
                s.ContributedQuantity,
                s.ContributedMaxQuantity
            ))
            .ToList();

        return new ShoppingListItemDto(
            i.Id,
            i.ShoppingListId,
            i.FoodItemId,
            i.FoodItem?.Name,
            i.DisplayName,
            i.Quantity,
            i.MaxQuantity,
            i.Unit,
            i.CustomUnitName,
            formatted.UnitLabel,
            formatted.FormattedAmount,
            i.Dimension,
            i.Notes,
            i.IsPantryStapleExcluded,
            i.IsChecked,
            i.CheckedAt,
            i.CheckedByUserId,
            i.CheckedByDisplayName,
            i.SortOrder,
            sources,
            i.CreatedAt,
            i.ModifiedAt,
            i.CategoryOverride
                ?? i.FoodItem?.Category
                ?? FoodCategoryClassifier.Classify(i.FoodItem?.Name ?? i.DisplayName),
            i.CategoryOverride
        );
    }

    private static HashSet<string>? BuildExcludedKeySet(IReadOnlyList<string>? keys)
    {
        if (keys is null || keys.Count == 0)
        {
            return null;
        }

        var set = keys.Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return set.Count > 0 ? set : null;
    }

    private sealed record MatchedFoodItemSummary(
        Guid Id,
        string Name,
        string NormalizedName,
        bool IsPantryStaple
    );

    private async Task<MatchedFoodItemSummary?> FindFoodItemByNameAsync(
        string rawName,
        CancellationToken cancellationToken
    )
    {
        var trimmed = rawName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        var norm = trimmed.ToLowerInvariant();
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { norm };

        var lookupNorm = RecipeUnitAndSectionHelpers.NormalizeLookupKey(norm);
        if (!string.IsNullOrWhiteSpace(lookupNorm))
        {
            candidates.Add(lookupNorm);
            var words = lookupNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0)
            {
                words[^1] = RecipeUnitAndSectionHelpers.Singularize(words[^1]);
                var singularPhrase = string.Join(' ', words);
                if (!string.IsNullOrWhiteSpace(singularPhrase))
                {
                    candidates.Add(singularPhrase);
                }
            }
        }

        var normWords = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (normWords.Length > 0)
        {
            normWords[^1] = RecipeUnitAndSectionHelpers.Singularize(normWords[^1]);
            var singularDirect = string.Join(' ', normWords);
            if (!string.IsNullOrWhiteSpace(singularDirect))
            {
                candidates.Add(singularDirect);
            }
        }

        var candidateList = candidates.ToList();
        var matches = await dbContext
            .FoodItems.AsNoTracking()
            .Where(f =>
                candidateList.Contains(f.NormalizedName)
                || f.Aliases.Any(a => candidateList.Contains(a.NormalizedAlias))
            )
            .Select(f => new MatchedFoodItemSummary(
                f.Id,
                f.Name,
                f.NormalizedName,
                f.IsPantryStaple
            ))
            .ToListAsync(cancellationToken);

        if (matches.Count == 0)
        {
            return null;
        }

        return matches.FirstOrDefault(m =>
                string.Equals(m.NormalizedName, norm, StringComparison.OrdinalIgnoreCase)
            ) ?? matches[0];
    }

    private async Task<Dictionary<Guid, FoodCategory>> ResolveBucketCategoriesAsync(
        IEnumerable<ConsolidatedShoppingBucket> buckets,
        CancellationToken cancellationToken
    )
    {
        var ids = buckets
            .Where(b => b.FoodItemId.HasValue)
            .Select(b => b.FoodItemId!.Value)
            .Distinct()
            .ToList();

        if (ids.Count == 0)
        {
            return [];
        }

        return await dbContext
            .FoodItems.AsNoTracking()
            .Where(f => ids.Contains(f.Id) && f.Category.HasValue)
            .ToDictionaryAsync(f => f.Id, f => f.Category!.Value, cancellationToken);
    }

    private static ShoppingListCandidateItemDto MapCandidateDto(
        ConsolidatedShoppingBucket b,
        IReadOnlyDictionary<Guid, FoodCategory> categoryMap
    )
    {
        var formatted = CulinaryMath.ScaleAndConvert(
            b.Quantity,
            b.MaxQuantity,
            b.Unit,
            b.CustomUnitName,
            1m,
            UnitSystem.Original
        );

        var labels = b.Sources.Select(s => s.SourceLabel).Distinct().ToList();
        var category =
            b.FoodItemId.HasValue && categoryMap.TryGetValue(b.FoodItemId.Value, out var cat)
                ? cat
                : FoodCategoryClassifier.Classify(b.DisplayName);

        return new ShoppingListCandidateItemDto(
            b.FoodItemId,
            b.DisplayName,
            b.IsPantryStaple,
            b.Quantity,
            b.MaxQuantity,
            b.Unit,
            b.CustomUnitName,
            formatted.UnitLabel,
            formatted.FormattedAmount,
            b.Dimension,
            b.MergedNotes,
            labels,
            b.ConsolidationKey,
            category
        );
    }

    private async Task<(Guid? UserId, string? DisplayName)> ResolveActorAsync(
        CancellationToken cancellationToken
    )
    {
        if (userContext is null)
        {
            return (null, null);
        }

        try
        {
            var userIdStr = userContext.UserId;
            if (Guid.TryParse(userIdStr, out var userGuid))
            {
                var user = await dbContext
                    .Users.AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == userGuid, cancellationToken);
                return (userGuid, user?.Username);
            }
        }
        catch
        {
            // ignored
        }

        return (null, null);
    }

    private async Task BroadcastChangeAsync(
        ShoppingRealtimeEventType eventType,
        Guid shoppingListId,
        ShoppingListDetailDto? detail = null,
        ShoppingListItemDto? changedItem = null,
        Guid? deletedItemId = null
    )
    {
        if (realtimeNotifier is null)
        {
            return;
        }

        try
        {
            var (actorUserId, actorDisplayName) = await ResolveActorAsync(CancellationToken.None);
            if (detail is null && eventType != ShoppingRealtimeEventType.ListDeleted)
            {
                detail = await GetShoppingListByIdAsync(shoppingListId, CancellationToken.None);
            }

            var lists = await GetShoppingListsAsync(CancellationToken.None);
            var occurredAt = (timeProvider ?? TimeProvider.System).GetUtcNow();

            var listEvent = new ShoppingListRealtimeEventDto(
                EventType: eventType,
                ShoppingListId: shoppingListId,
                ShoppingList: detail,
                ChangedItem: changedItem,
                DeletedItemId: deletedItemId,
                ActorUserId: actorUserId,
                ActorDisplayName: actorDisplayName,
                OccurredAt: occurredAt
            );

            var catalogEvent = new ShoppingListsCatalogChangedDto(
                EventType: eventType,
                AffectedShoppingListId: shoppingListId,
                Lists: lists,
                OccurredAt: occurredAt
            );

            await realtimeNotifier.NotifyListChangedAsync(
                listEvent,
                catalogEvent,
                CancellationToken.None
            );
        }
        catch
        {
            // Best-effort safety: never fail persistence if realtime notification errors
        }
    }
}
