using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Common;
using App.Core.Exceptions;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using App.Core.Recipes;
using App.Core.Shopping;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed partial class FoodCatalogService(
    AppDbContext dbContext,
    IShoppingListService? shoppingListService = null,
    IShoppingRealtimeNotifier? shoppingRealtimeNotifier = null,
    TimeProvider? timeProvider = null,
    IIngestionQueueSignal? queueSignal = null
) : IFoodCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static string NormalizeKey(string input)
    {
        var trimmed = input?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new DomainValidationException("Value cannot be empty.");
        }
        return trimmed.ToLowerInvariant();
    }

    private static IQueryable<FoodItem> ApplyFiltering(
        IQueryable<FoodItem> q,
        FoodItemQueryParameters query
    )
    {
        if (query.IsPantryStaple.HasValue)
        {
            q = q.Where(f => f.IsPantryStaple == query.IsPantryStaple.Value);
        }

        if (query.Category.HasValue)
        {
            q = q.Where(f => f.Category == query.Category.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var norm = query.Search.Trim().ToLowerInvariant();
            q = q.Where(f =>
                f.NormalizedName.Contains(norm)
                || f.Aliases.Any(a => a.NormalizedAlias.Contains(norm))
            );
        }

        return q;
    }

    private static IOrderedQueryable<FoodItem> ApplySorting(
        IQueryable<FoodItem> query,
        FoodItemSortBy sortBy,
        FoodItemSortDirection sortDirection
    ) =>
        (sortBy, sortDirection) switch
        {
            (FoodItemSortBy.RecipeCount, FoodItemSortDirection.Desc) => query
                .OrderByDescending(f =>
                    f.RecipeIngredients.Select(ri => ri.RecipeId).Distinct().Count()
                )
                .ThenBy(f => f.NormalizedName)
                .ThenBy(f => f.Id),
            (FoodItemSortBy.RecipeCount, FoodItemSortDirection.Asc) => query
                .OrderBy(f => f.RecipeIngredients.Select(ri => ri.RecipeId).Distinct().Count())
                .ThenBy(f => f.NormalizedName)
                .ThenBy(f => f.Id),
            (FoodItemSortBy.CreatedAt, FoodItemSortDirection.Desc) => query
                .OrderByDescending(f => f.CreatedAt)
                .ThenBy(f => f.NormalizedName)
                .ThenBy(f => f.Id),
            (FoodItemSortBy.CreatedAt, FoodItemSortDirection.Asc) => query
                .OrderBy(f => f.CreatedAt)
                .ThenBy(f => f.NormalizedName)
                .ThenBy(f => f.Id),
            (FoodItemSortBy.ModifiedAt, FoodItemSortDirection.Desc) => query
                .OrderByDescending(f => f.ModifiedAt)
                .ThenByDescending(f => f.CreatedAt)
                .ThenBy(f => f.Id),
            (FoodItemSortBy.ModifiedAt, FoodItemSortDirection.Asc) => query
                .OrderBy(f => f.ModifiedAt)
                .ThenBy(f => f.CreatedAt)
                .ThenBy(f => f.Id),
            (FoodItemSortBy.Name, FoodItemSortDirection.Desc) => query
                .OrderByDescending(f => f.NormalizedName)
                .ThenBy(f => f.Id),
            _ => query.OrderBy(f => f.NormalizedName).ThenBy(f => f.Id),
        };

    public async Task<PagedResultDto<FoodItemDto>> GetFoodItemsPagedAsync(
        FoodItemQueryParameters query,
        CancellationToken cancellationToken = default
    )
    {
        var q = ApplyFiltering(dbContext.FoodItems.AsNoTracking(), query);

        var totalCount = await q.CountAsync(cancellationToken);
        var page = Math.Max(1, query.Page ?? 1);
        var pageSize = Math.Clamp(query.PageSize ?? 30, 1, 200);
        var sortBy = query.SortBy ?? FoodItemSortBy.Name;
        var sortDirection = query.SortDirection ?? FoodItemSortDirection.Asc;

        var items = await ApplySorting(q, sortBy, sortDirection)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(f => new FoodItemDto(
                f.Id,
                f.Name,
                f.IsPantryStaple,
                f.Aliases.Select(a => a.Alias).ToList(),
                f.RecipeIngredients.Select(ri => ri.RecipeId).Distinct().Count(),
                f.CreatedAt,
                f.ModifiedAt,
                f.ShoppingListItems.Count(),
                f.Category ?? FoodCategory.Other,
                f.ParentFoodItemId,
                f.ParentFoodItem != null ? f.ParentFoodItem.Name : null,
                f.ChildFoodItems.Count()
            ))
            .ToListAsync(cancellationToken);

        return new PagedResultDto<FoodItemDto>(items, totalCount, page, pageSize);
    }

    public async Task<IReadOnlyList<FoodItemDto>> GetFoodItemsAsync(
        FoodItemQueryParameters query,
        CancellationToken cancellationToken = default
    )
    {
        var q = ApplyFiltering(dbContext.FoodItems.AsNoTracking(), query);
        var sortBy = query.SortBy ?? FoodItemSortBy.Name;
        var sortDirection = query.SortDirection ?? FoodItemSortDirection.Asc;

        return await ApplySorting(q, sortBy, sortDirection)
            .Select(f => new FoodItemDto(
                f.Id,
                f.Name,
                f.IsPantryStaple,
                f.Aliases.Select(a => a.Alias).ToList(),
                f.RecipeIngredients.Select(ri => ri.RecipeId).Distinct().Count(),
                f.CreatedAt,
                f.ModifiedAt,
                f.ShoppingListItems.Count(),
                f.Category ?? FoodCategory.Other,
                f.ParentFoodItemId,
                f.ParentFoodItem != null ? f.ParentFoodItem.Name : null,
                f.ChildFoodItems.Count()
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<FoodItemDto?> GetFoodItemByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return await dbContext
            .FoodItems.AsNoTracking()
            .Where(f => f.Id == id)
            .Select(f => new FoodItemDto(
                f.Id,
                f.Name,
                f.IsPantryStaple,
                f.Aliases.Select(a => a.Alias).ToList(),
                f.RecipeIngredients.Select(ri => ri.RecipeId).Distinct().Count(),
                f.CreatedAt,
                f.ModifiedAt,
                f.ShoppingListItems.Count(),
                f.Category ?? FoodCategory.Other,
                f.ParentFoodItemId,
                f.ParentFoodItem != null ? f.ParentFoodItem.Name : null,
                f.ChildFoodItems.Count()
            ))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<FoodItemDto> CreateFoodItemAsync(
        CreateFoodItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var cleanName = request.Name?.Trim();
        if (!FoodNameSanitizer.IsValidFoodName(cleanName))
        {
            throw new DomainValidationException(
                $"Food item name cannot be a placeholder or invalid name like '{request.Name}'."
            );
        }
        var normName = NormalizeKey(cleanName);

        var nameCollides =
            await dbContext.FoodItems.AnyAsync(f => f.NormalizedName == normName, cancellationToken)
            || await dbContext.FoodItemAliases.AnyAsync(
                a => a.NormalizedAlias == normName,
                cancellationToken
            );

        if (nameCollides)
        {
            throw new ConflictException(
                $"A food item or alias with the name '{request.Name}' already exists."
            );
        }

        var cleanAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (request.Aliases is not null)
        {
            foreach (var alias in request.Aliases)
            {
                var trimmed = alias?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    var normAlias = trimmed.ToLowerInvariant();
                    if (normAlias != normName)
                    {
                        cleanAliases.Add(trimmed);
                    }
                }
            }
        }

        foreach (var alias in cleanAliases)
        {
            var normAlias = alias.ToLowerInvariant();
            var aliasCollides =
                await dbContext.FoodItems.AnyAsync(
                    f => f.NormalizedName == normAlias,
                    cancellationToken
                )
                || await dbContext.FoodItemAliases.AnyAsync(
                    a => a.NormalizedAlias == normAlias,
                    cancellationToken
                );

            if (aliasCollides)
            {
                throw new ConflictException(
                    $"Alias '{alias}' collides with an existing food item or alias."
                );
            }
        }

        if (request.ParentFoodItemId.HasValue)
        {
            await ValidateParentFoodItemAsync(
                null,
                request.ParentFoodItemId.Value,
                cancellationToken
            );
        }

        var foodItem = new FoodItem
        {
            Name = request.Name.Trim(),
            NormalizedName = normName,
            IsPantryStaple = request.IsPantryStaple,
            Category = request.Category ?? FoodCategoryClassifier.Classify(request.Name),
            ParentFoodItemId = request.ParentFoodItemId,
        };

        foreach (var alias in cleanAliases)
        {
            foodItem.Aliases.Add(
                new FoodItemAlias { Alias = alias, NormalizedAlias = alias.ToLowerInvariant() }
            );
        }

        dbContext.FoodItems.Add(foodItem);
        await dbContext.SaveChangesAsync(cancellationToken);

        return (await GetFoodItemByIdAsync(foodItem.Id, cancellationToken))!;
    }

    public async Task<FoodItemDto?> UpdateFoodItemAsync(
        Guid id,
        UpdateFoodItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var foodItem = await dbContext
            .FoodItems.Include(f => f.Aliases)
            .FirstOrDefaultAsync(f => f.Id == id, cancellationToken);

        if (foodItem is null)
        {
            return null;
        }

        var cleanName = request.Name?.Trim();
        if (!FoodNameSanitizer.IsValidFoodName(cleanName))
        {
            throw new DomainValidationException(
                $"Food item name cannot be a placeholder or invalid name like '{request.Name}'."
            );
        }
        var normName = NormalizeKey(cleanName);

        if (normName != foodItem.NormalizedName)
        {
            var nameCollides =
                await dbContext.FoodItems.AnyAsync(
                    f => f.Id != id && f.NormalizedName == normName,
                    cancellationToken
                )
                || await dbContext.FoodItemAliases.AnyAsync(
                    a => a.FoodItemId != id && a.NormalizedAlias == normName,
                    cancellationToken
                );

            if (nameCollides)
            {
                throw new ConflictException(
                    $"A food item or alias with the name '{request.Name}' already exists."
                );
            }
        }

        var cleanAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (request.Aliases is not null)
        {
            foreach (var alias in request.Aliases)
            {
                var trimmed = alias?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    var normAlias = trimmed.ToLowerInvariant();
                    if (normAlias != normName)
                    {
                        cleanAliases.Add(trimmed);
                    }
                }
            }
        }

        foreach (var alias in cleanAliases)
        {
            var normAlias = alias.ToLowerInvariant();
            var aliasCollides =
                await dbContext.FoodItems.AnyAsync(
                    f => f.Id != id && f.NormalizedName == normAlias,
                    cancellationToken
                )
                || await dbContext.FoodItemAliases.AnyAsync(
                    a => a.FoodItemId != id && a.NormalizedAlias == normAlias,
                    cancellationToken
                );

            if (aliasCollides)
            {
                throw new ConflictException(
                    $"Alias '{alias}' collides with an existing food item or alias."
                );
            }
        }

        if (request.ParentFoodItemId.HasValue)
        {
            await ValidateParentFoodItemAsync(
                id,
                request.ParentFoodItemId.Value,
                cancellationToken
            );
        }

        foodItem.Name = request.Name.Trim();
        foodItem.NormalizedName = normName;
        foodItem.IsPantryStaple = request.IsPantryStaple;
        if (request.Category.HasValue)
        {
            foodItem.Category = request.Category.Value;
        }
        foodItem.ParentFoodItemId = request.ParentFoodItemId;

        var existingAliases = foodItem.Aliases.ToList();
        foreach (var existing in existingAliases)
        {
            if (!cleanAliases.Contains(existing.Alias))
            {
                dbContext.FoodItemAliases.Remove(existing);
            }
        }

        foreach (var alias in cleanAliases)
        {
            if (
                !foodItem.Aliases.Any(a =>
                    a.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                var newAlias = new FoodItemAlias
                {
                    FoodItemId = foodItem.Id,
                    Alias = alias,
                    NormalizedAlias = alias.ToLowerInvariant(),
                };
                foodItem.Aliases.Add(newAlias);
                dbContext.FoodItemAliases.Add(newAlias);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        queueSignal?.NotifyBackgroundWorkAvailable();

        return await GetFoodItemByIdAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteFoodItemAsync(
        Guid id,
        bool unlinkFromRecipes = false,
        CancellationToken cancellationToken = default
    )
    {
        var foodItem = await dbContext.FoodItems.FirstOrDefaultAsync(
            f => f.Id == id,
            cancellationToken
        );
        if (foodItem is null)
        {
            return false;
        }

        var linkedIngredients = await dbContext
            .RecipeIngredients.Where(ri => ri.FoodItemId == id)
            .ToListAsync(cancellationToken);

        var linkedReplacements = await dbContext
            .RecipeIngredientReplacements.Where(r => r.FoodItemId == id)
            .ToListAsync(cancellationToken);

        if (linkedIngredients.Count > 0 || linkedReplacements.Count > 0)
        {
            if (!unlinkFromRecipes)
            {
                throw new ConflictException(
                    "Cannot delete a food item that is used in one or more recipes."
                );
            }

            foreach (var ri in linkedIngredients)
            {
                ri.FoodItemId = null;
            }
            foreach (var rep in linkedReplacements)
            {
                rep.FoodItemId = null;
            }
        }

        var linkedShoppingItems = await dbContext
            .ShoppingListItems.Where(i => i.FoodItemId == id)
            .ToListAsync(cancellationToken);
        foreach (var item in linkedShoppingItems)
        {
            item.FoodItemId = null;
        }

        var childItems = await dbContext
            .FoodItems.Where(f => f.ParentFoodItemId == id)
            .ToListAsync(cancellationToken);
        foreach (var child in childItems)
        {
            child.ParentFoodItemId = null;
        }

        dbContext.FoodItems.Remove(foodItem);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<BulkDeleteFoodItemsResultDto> BulkDeleteFoodItemsAsync(
        BulkDeleteFoodItemsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var distinctIds = (request.FoodItemIds ?? [])
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctIds.Count == 0)
        {
            throw new DomainValidationException("At least one food item ID must be specified.");
        }

        if (distinctIds.Count > 200)
        {
            throw new DomainValidationException(
                "Cannot delete more than 200 food items in a single request."
            );
        }

        var foodItems = await dbContext
            .FoodItems.Include(f => f.Aliases)
            .Where(f => distinctIds.Contains(f.Id))
            .ToListAsync(cancellationToken);

        if (foodItems.Count == 0)
        {
            return new BulkDeleteFoodItemsResultDto(0, 0, 0, 0);
        }

        var existingIds = foodItems.Select(f => f.Id).ToList();

        var linkedIngredients = await dbContext
            .RecipeIngredients.Where(ri =>
                ri.FoodItemId.HasValue && existingIds.Contains(ri.FoodItemId.Value)
            )
            .ToListAsync(cancellationToken);

        var linkedReplacements = await dbContext
            .RecipeIngredientReplacements.Where(r =>
                r.FoodItemId.HasValue && existingIds.Contains(r.FoodItemId.Value)
            )
            .ToListAsync(cancellationToken);

        if (linkedIngredients.Count > 0 || linkedReplacements.Count > 0)
        {
            if (!request.UnlinkFromRecipes)
            {
                var blockedCount = linkedIngredients
                    .Select(ri => ri.FoodItemId!.Value)
                    .Concat(linkedReplacements.Select(r => r.FoodItemId!.Value))
                    .Distinct()
                    .Count();

                throw new ConflictException(
                    $"Cannot delete {blockedCount} selected food {(blockedCount == 1 ? "item" : "items")} because {(blockedCount == 1 ? "it is" : "they are")} used in one or more recipes."
                );
            }

            foreach (var ri in linkedIngredients)
            {
                ri.FoodItemId = null;
            }
            foreach (var rep in linkedReplacements)
            {
                rep.FoodItemId = null;
            }
        }

        var linkedShoppingItems = await dbContext
            .ShoppingListItems.Where(i =>
                i.FoodItemId.HasValue && existingIds.Contains(i.FoodItemId.Value)
            )
            .ToListAsync(cancellationToken);

        foreach (var item in linkedShoppingItems)
        {
            item.FoodItemId = null;
        }

        await using var tx = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var aliasesToRemove = foodItems.SelectMany(f => f.Aliases).ToList();
        if (aliasesToRemove.Count > 0)
        {
            dbContext.FoodItemAliases.RemoveRange(aliasesToRemove);
        }

        var childrenOfDeleted = await dbContext
            .FoodItems.Where(f =>
                f.ParentFoodItemId.HasValue && existingIds.Contains(f.ParentFoodItemId.Value)
            )
            .ToListAsync(cancellationToken);
        foreach (var child in childrenOfDeleted)
        {
            child.ParentFoodItemId = null;
        }
        foreach (var deleting in foodItems)
        {
            deleting.ParentFoodItemId = null;
        }

        dbContext.FoodItems.RemoveRange(foodItems);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken);
        }

        var unlinkedRecipeCount = request.UnlinkFromRecipes
            ? linkedIngredients.Select(ri => ri.RecipeId).Distinct().Count()
            : 0;

        return new BulkDeleteFoodItemsResultDto(
            foodItems.Count,
            unlinkedRecipeCount,
            request.UnlinkFromRecipes ? linkedIngredients.Count : 0,
            linkedShoppingItems.Count
        );
    }

    public async Task<PagedResultDto<FoodItemRecipeUsageDto>> GetFoodItemRecipesPagedAsync(
        Guid foodItemId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default
    )
    {
        var exists = await dbContext.FoodItems.AnyAsync(f => f.Id == foodItemId, cancellationToken);
        if (!exists)
        {
            throw new NotFoundException($"Food item '{foodItemId}' was not found.");
        }

        var q = dbContext
            .Recipes.AsNoTracking()
            .Where(r => r.Ingredients.Any(i => i.FoodItemId == foodItemId));

        var totalCount = await q.CountAsync(cancellationToken);
        var pageNum = Math.Max(1, page);
        var size = Math.Clamp(pageSize, 1, 100);

        var items = await q.OrderBy(r => r.Title)
            .Skip((pageNum - 1) * size)
            .Take(size)
            .Select(r => new FoodItemRecipeUsageDto(
                r.Id,
                r.Title,
                r.Slug,
                r.ThumbnailImagePath,
                r.Status,
                r.Ingredients.Where(i => i.FoodItemId == foodItemId)
                    .Select(i => i.DisplayName)
                    .ToList()
            ))
            .ToListAsync(cancellationToken);

        return new PagedResultDto<FoodItemRecipeUsageDto>(items, totalCount, pageNum, size);
    }

    public async Task<IReadOnlyList<FoodItemRecipeUsageDto>> GetFoodItemRecipesAsync(
        Guid foodItemId,
        CancellationToken cancellationToken = default
    )
    {
        var exists = await dbContext.FoodItems.AnyAsync(f => f.Id == foodItemId, cancellationToken);
        if (!exists)
        {
            throw new NotFoundException($"Food item '{foodItemId}' was not found.");
        }

        return await dbContext
            .Recipes.AsNoTracking()
            .Where(r => r.Ingredients.Any(i => i.FoodItemId == foodItemId))
            .OrderBy(r => r.Title)
            .Select(r => new FoodItemRecipeUsageDto(
                r.Id,
                r.Title,
                r.Slug,
                r.ThumbnailImagePath,
                r.Status,
                r.Ingredients.Where(i => i.FoodItemId == foodItemId)
                    .Select(i => i.DisplayName)
                    .ToList()
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<UnlinkFoodItemRecipesResultDto> UnlinkFoodItemRecipesAsync(
        Guid foodItemId,
        CancellationToken cancellationToken = default
    )
    {
        var foodItem = await dbContext.FoodItems.FirstOrDefaultAsync(
            f => f.Id == foodItemId,
            cancellationToken
        );
        if (foodItem is null)
        {
            throw new NotFoundException($"Food item '{foodItemId}' was not found.");
        }

        var linkedIngredients = await dbContext
            .RecipeIngredients.Where(ri => ri.FoodItemId == foodItemId)
            .ToListAsync(cancellationToken);

        var linkedReplacements = await dbContext
            .RecipeIngredientReplacements.Where(r => r.FoodItemId == foodItemId)
            .ToListAsync(cancellationToken);

        var distinctRecipeCount = linkedIngredients.Select(ri => ri.RecipeId).Distinct().Count();

        foreach (var ri in linkedIngredients)
        {
            ri.FoodItemId = null;
        }
        foreach (var rep in linkedReplacements)
        {
            rep.FoodItemId = null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return new UnlinkFoodItemRecipesResultDto(
            foodItemId,
            distinctRecipeCount,
            linkedIngredients.Count
        );
    }

    public async Task<MergeFoodItemsResultDto> MergeFoodItemsAsync(
        MergeFoodItemsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.TargetFoodItemId == Guid.Empty)
        {
            throw new DomainValidationException("Target food item ID must be specified.");
        }

        var distinctSourceIds = (request.SourceFoodItemIds ?? [])
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctSourceIds.Count == 0)
        {
            throw new DomainValidationException(
                "At least one source food item ID must be specified."
            );
        }

        if (distinctSourceIds.Contains(request.TargetFoodItemId))
        {
            throw new DomainValidationException("Cannot merge a food item into itself.");
        }

        var target = await dbContext
            .FoodItems.Include(f => f.Aliases)
            .FirstOrDefaultAsync(f => f.Id == request.TargetFoodItemId, cancellationToken);

        if (target is null)
        {
            throw new NotFoundException("Target food item not found.");
        }

        var sources = await dbContext
            .FoodItems.Include(f => f.Aliases)
            .Where(f => distinctSourceIds.Contains(f.Id))
            .ToListAsync(cancellationToken);

        if (sources.Count != distinctSourceIds.Count)
        {
            throw new NotFoundException("One or more source food items not found.");
        }

        await using var tx = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // Re-point RecipeIngredients & RecipeIngredientReplacements
        var repointedRecipeIngredients = await dbContext
            .RecipeIngredients.Where(ri =>
                ri.FoodItemId.HasValue && distinctSourceIds.Contains(ri.FoodItemId.Value)
            )
            .ToListAsync(cancellationToken);

        foreach (var ri in repointedRecipeIngredients)
        {
            ri.FoodItemId = target.Id;
        }

        var repointedReplacements = await dbContext
            .RecipeIngredientReplacements.Where(r =>
                r.FoodItemId.HasValue && distinctSourceIds.Contains(r.FoodItemId.Value)
            )
            .ToListAsync(cancellationToken);

        foreach (var rep in repointedReplacements)
        {
            rep.FoodItemId = target.Id;
        }

        var repointedRecipeIngredientCount = repointedRecipeIngredients.Count;

        // Re-point ShoppingListItems & consolidate
        var sourceShoppingItems = await dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Where(i => i.FoodItemId.HasValue && distinctSourceIds.Contains(i.FoodItemId.Value))
            .ToListAsync(cancellationToken);

        var repointedShoppingListItemCount = sourceShoppingItems.Count;
        var affectedListIds = sourceShoppingItems.Select(i => i.ShoppingListId).Distinct().ToList();

        var sourceNames = sources.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in sourceShoppingItems)
        {
            item.FoodItemId = target.Id;
            if (sourceNames.Contains(item.DisplayName))
            {
                item.DisplayName = target.Name;
            }
        }

        var consolidatedCount = 0;
        if (affectedListIds.Count > 0)
        {
            var targetShoppingItems = await dbContext
                .ShoppingListItems.Include(i => i.Sources)
                .Where(i => affectedListIds.Contains(i.ShoppingListId) && i.FoodItemId == target.Id)
                .ToListAsync(cancellationToken);

            var allListItemsOnAffected = sourceShoppingItems
                .Concat(targetShoppingItems)
                .DistinctBy(i => i.Id)
                .ToList();

            var groups = allListItemsOnAffected.GroupBy(item =>
                (
                    item.ShoppingListId,
                    item.IsChecked,
                    item.IsPantryStapleExcluded,
                    ConsolidationKey: ShoppingConsolidator.BuildConsolidationKey(
                        target.Id,
                        target.Name,
                        ShoppingConsolidator.GetDimension(item.Unit, item.Quantity),
                        item.Unit,
                        item.CustomUnitName
                    )
                )
            );

            foreach (var group in groups)
            {
                var itemList = group.ToList();
                if (itemList.Count > 1)
                {
                    var inputs = new List<ConsolidatableIngredientInput>();
                    foreach (var item in itemList)
                    {
                        if (item.Sources.Count > 0)
                        {
                            foreach (var s in item.Sources)
                            {
                                inputs.Add(
                                    new ConsolidatableIngredientInput(
                                        target.Id,
                                        target.Name,
                                        target.IsPantryStaple,
                                        s.ContributedQuantity ?? item.Quantity,
                                        s.ContributedMaxQuantity ?? item.MaxQuantity,
                                        item.Unit,
                                        item.CustomUnitName,
                                        item.Notes,
                                        s.SourceKind,
                                        s.MealPlanEntryId,
                                        s.RecipeId,
                                        s.SourceLabel,
                                        s.ScheduledDate
                                    )
                                );
                            }
                        }
                        else
                        {
                            inputs.Add(
                                new ConsolidatableIngredientInput(
                                    target.Id,
                                    target.Name,
                                    target.IsPantryStaple,
                                    item.Quantity,
                                    item.MaxQuantity,
                                    item.Unit,
                                    item.CustomUnitName,
                                    item.Notes,
                                    ShoppingListSourceKind.Manual,
                                    null,
                                    null,
                                    "Manual",
                                    null
                                )
                            );
                        }
                    }

                    var consolidatedBuckets = ShoppingConsolidator.Consolidate(inputs);
                    if (consolidatedBuckets.Count > 0)
                    {
                        var bucket = consolidatedBuckets[0];
                        var surviving =
                            itemList.FirstOrDefault(i => !sourceShoppingItems.Contains(i))
                            ?? itemList.First();

                        surviving.Quantity = bucket.Quantity;
                        surviving.MaxQuantity = bucket.MaxQuantity;
                        surviving.Unit = bucket.Unit;
                        surviving.CustomUnitName = bucket.CustomUnitName;
                        surviving.Dimension = bucket.Dimension;
                        surviving.Notes = bucket.MergedNotes;
                        surviving.DisplayName = target.Name;

                        dbContext.ShoppingListItemSources.RemoveRange(surviving.Sources);
                        surviving.Sources.Clear();
                        foreach (var src in bucket.Sources)
                        {
                            var newSource = new ShoppingListItemSource
                            {
                                ShoppingListItemId = surviving.Id,
                                SourceKind = src.SourceKind,
                                MealPlanEntryId = src.MealPlanEntryId,
                                RecipeId = src.RecipeId,
                                SourceLabel = src.SourceLabel,
                                ScheduledDate = src.ScheduledDate,
                                ContributedQuantity = src.QuantityInConsolidatedUnit,
                                ContributedMaxQuantity = src.MaxQuantityInConsolidatedUnit,
                            };
                            dbContext.ShoppingListItemSources.Add(newSource);
                        }

                        foreach (var redundant in itemList.Where(i => i.Id != surviving.Id))
                        {
                            dbContext.ShoppingListItemSources.RemoveRange(redundant.Sources);
                            dbContext.ShoppingListItems.Remove(redundant);
                            consolidatedCount++;
                        }
                    }
                }
            }
        }

        // Review inbox drafts hygiene
        var readyJobs = await dbContext
            .IngestionJobs.Where(j =>
                j.Status == IngestionJobStatus.ReadyForReview && j.ExtractedDraftJson != null
            )
            .ToListAsync(cancellationToken);

        foreach (var job in readyJobs)
        {
            try
            {
                var draft = JsonSerializer.Deserialize<IngestionExtractedDraftDto>(
                    job.ExtractedDraftJson!,
                    JsonOptions
                );

                if (
                    draft?.Ingredients is not null
                    && draft.Ingredients.Any(i =>
                        i.MatchedFoodItemId.HasValue
                        && distinctSourceIds.Contains(i.MatchedFoodItemId.Value)
                    )
                )
                {
                    var updatedIngredients = draft
                        .Ingredients.Select(ing =>
                        {
                            if (
                                ing.MatchedFoodItemId.HasValue
                                && distinctSourceIds.Contains(ing.MatchedFoodItemId.Value)
                            )
                            {
                                return ing with
                                {
                                    MatchedFoodItemId = target.Id,
                                    MatchedFoodItemName = target.Name,
                                };
                            }
                            return ing;
                        })
                        .ToList();

                    draft = draft with { Ingredients = updatedIngredients };
                    job.ExtractedDraftJson = JsonSerializer.Serialize(draft, JsonOptions);
                }
            }
            catch
            {
                // Ignore parse errors on drafts
            }
        }

        // Aliases & source removal
        var addedAliases = new List<string>();
        var knownNormKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            target.NormalizedName,
        };

        foreach (var a in target.Aliases)
        {
            knownNormKeys.Add(a.NormalizedAlias);
        }

        if (request.KeepSourceNamesAsAliases)
        {
            foreach (var source in sources)
            {
                var sourceAliases = source.Aliases.ToList();
                foreach (var alias in sourceAliases)
                {
                    if (knownNormKeys.Add(alias.NormalizedAlias))
                    {
                        alias.FoodItemId = target.Id;
                        addedAliases.Add(alias.Alias);
                    }
                    else
                    {
                        dbContext.FoodItemAliases.Remove(alias);
                    }
                }
            }

            foreach (var source in sources)
            {
                if (knownNormKeys.Add(source.NormalizedName))
                {
                    var newAlias = new FoodItemAlias
                    {
                        FoodItemId = target.Id,
                        Alias = source.Name,
                        NormalizedAlias = source.NormalizedName,
                    };
                    dbContext.FoodItemAliases.Add(newAlias);
                    addedAliases.Add(source.Name);
                }
            }
        }
        else
        {
            foreach (var source in sources)
            {
                foreach (var alias in source.Aliases)
                {
                    dbContext.FoodItemAliases.Remove(alias);
                }
            }
        }

        // Repoint any child food items referencing a merged source before deleting sources
        var childrenOfSources = await dbContext
            .FoodItems.Where(f =>
                f.ParentFoodItemId.HasValue && distinctSourceIds.Contains(f.ParentFoodItemId.Value)
            )
            .ToListAsync(cancellationToken);
        foreach (var child in childrenOfSources)
        {
            child.ParentFoodItemId = child.Id == target.Id ? null : target.Id;
        }
        if (
            target.ParentFoodItemId.HasValue
            && distinctSourceIds.Contains(target.ParentFoodItemId.Value)
        )
        {
            target.ParentFoodItemId = null;
        }
        foreach (var src in sources)
        {
            src.ParentFoodItemId = null;
        }

        dbContext.FoodItems.RemoveRange(sources);

        await dbContext.SaveChangesAsync(cancellationToken);

        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken);
        }

        queueSignal?.NotifyBackgroundWorkAvailable();

        // Broadcast realtime SignalR updates if affected
        if (
            affectedListIds.Count > 0
            && shoppingListService is not null
            && shoppingRealtimeNotifier is not null
        )
        {
            var now = timeProvider?.GetUtcNow() ?? DateTimeOffset.UtcNow;
            var catalogSummary = await shoppingListService.GetShoppingListsAsync(cancellationToken);

            foreach (var listId in affectedListIds)
            {
                var listDetail = await shoppingListService.GetShoppingListByIdAsync(
                    listId,
                    cancellationToken
                );
                if (listDetail is not null)
                {
                    var listEvt = new ShoppingListRealtimeEventDto(
                        ShoppingRealtimeEventType.ListUpdated,
                        listId,
                        listDetail,
                        null,
                        null,
                        null,
                        "System",
                        now
                    );
                    var catEvt = new ShoppingListsCatalogChangedDto(
                        ShoppingRealtimeEventType.ListUpdated,
                        listId,
                        catalogSummary,
                        now
                    );
                    await shoppingRealtimeNotifier.NotifyListChangedAsync(
                        listEvt,
                        catEvt,
                        cancellationToken
                    );
                }
            }
        }

        var targetDto = (await GetFoodItemByIdAsync(target.Id, cancellationToken))!;
        return new MergeFoodItemsResultDto(
            targetDto,
            sources.Count,
            repointedRecipeIngredientCount,
            repointedShoppingListItemCount,
            consolidatedCount,
            addedAliases
        );
    }

    public async Task<FoodCatalogHygieneSummaryDto> GetHygieneSummaryAsync(
        CancellationToken cancellationToken = default
    )
    {
        var items = await dbContext
            .FoodItems.AsNoTracking()
            .Select(f => new
            {
                f.Id,
                f.Name,
                f.NormalizedName,
                f.IsPantryStaple,
                f.Category,
                f.ParentFoodItemId,
                ParentFoodItemName = f.ParentFoodItem != null ? f.ParentFoodItem.Name : null,
                ChildCount = f.ChildFoodItems.Count(),
                Aliases = f.Aliases.Select(a => a.Alias).ToList(),
                ReferencedRecipeCount = f
                    .RecipeIngredients.Select(ri => ri.RecipeId)
                    .Distinct()
                    .Count(),
                ReferencedReplacementCount = f.RecipeIngredients.Count,
                HasReplacementRefs = false,
                ReferencedShoppingListItemCount = f.ShoppingListItems.Count(),
                f.CreatedAt,
                f.ModifiedAt,
            })
            .ToListAsync(cancellationToken);

        var replacementUsedIds = (
            await dbContext
                .RecipeIngredientReplacements.AsNoTracking()
                .Where(r => r.FoodItemId.HasValue)
                .Select(r => r.FoodItemId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken)
        ).ToHashSet();

        var unusedOrphanCount = items.Count(i =>
            i.ReferencedRecipeCount == 0
            && i.ReferencedShoppingListItemCount == 0
            && i.ChildCount == 0
            && !replacementUsedIds.Contains(i.Id)
        );
        var singleUseCount = items.Count(i => i.ReferencedRecipeCount == 1);
        var aliasCount = items.Sum(i => i.Aliases.Count);

        var duplicates = await GetDuplicateCandidatesAsync(200, cancellationToken);
        var stapleSplitCount = duplicates.Count(d => d.IsStapleSplit);

        return new FoodCatalogHygieneSummaryDto(
            TotalCount: items.Count,
            UnusedOrphanCount: unusedOrphanCount,
            SingleUseCount: singleUseCount,
            SuspectedDuplicateCount: duplicates.Count,
            StapleSplitCount: stapleSplitCount,
            AliasCount: aliasCount
        );
    }

    public async Task<IReadOnlyList<FoodCatalogDuplicateCandidateDto>> GetDuplicateCandidatesAsync(
        int limit = 50,
        CancellationToken cancellationToken = default
    )
    {
        var safeLimit = Math.Clamp(limit, 1, 200);
        var rawItems = await dbContext
            .FoodItems.AsNoTracking()
            .Select(f => new
            {
                f.Id,
                f.Name,
                f.NormalizedName,
                f.IsPantryStaple,
                Category = f.Category ?? FoodCategory.Other,
                f.ParentFoodItemId,
                ParentFoodItemName = f.ParentFoodItem != null ? f.ParentFoodItem.Name : null,
                ChildCount = f.ChildFoodItems.Count(),
                Aliases = f.Aliases.Select(a => a.Alias).ToList(),
                ReferencedRecipeCount = f
                    .RecipeIngredients.Select(ri => ri.RecipeId)
                    .Distinct()
                    .Count(),
                ReferencedShoppingListItemCount = f.ShoppingListItems.Count(),
                f.CreatedAt,
                f.ModifiedAt,
            })
            .ToListAsync(cancellationToken);

        if (rawItems.Count < 2)
        {
            return [];
        }

        // Load latest dominant catalog embedding vectors when present
        var dominantModelTag = await dbContext
            .CatalogEmbeddings.AsNoTracking()
            .GroupBy(e => e.ModelTag)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefaultAsync(cancellationToken);

        var vectorsByNormText = new Dictionary<string, float[]>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(dominantModelTag))
        {
            var embRows = await dbContext
                .CatalogEmbeddings.AsNoTracking()
                .Where(e => e.ModelTag == dominantModelTag)
                .Select(e => new
                {
                    e.NormalizedText,
                    e.Dimensions,
                    e.VectorBytes,
                })
                .ToListAsync(cancellationToken);

            foreach (var row in embRows)
            {
                if (row.Dimensions > 0 && row.VectorBytes.Length == row.Dimensions * sizeof(float))
                {
                    vectorsByNormText[row.NormalizedText] = MemoryMarshal
                        .Cast<byte, float>(row.VectorBytes.AsSpan())
                        .ToArray();
                }
            }
        }

        var items = rawItems
            .Select(r =>
            {
                var dto = new FoodItemDto(
                    r.Id,
                    r.Name,
                    r.IsPantryStaple,
                    r.Aliases,
                    r.ReferencedRecipeCount,
                    r.CreatedAt,
                    r.ModifiedAt,
                    r.ReferencedShoppingListItemCount,
                    r.Category,
                    r.ParentFoodItemId,
                    r.ParentFoodItemName,
                    r.ChildCount
                );
                var embKey = NormalizeEmbeddingLookupKey(r.Name);
                vectorsByNormText.TryGetValue(embKey, out var vec);
                var core = ExtractModifierStrippedCore(r.NormalizedName);
                var tokens = TokenizeFoodName(r.NormalizedName);
                return new
                {
                    Dto = dto,
                    r.NormalizedName,
                    Core = core,
                    Tokens = tokens,
                    Vector = vec,
                };
            })
            .ToList();

        // Build blocking buckets on tokens + modifier-stripped cores so O(N^2) never runs for 1,600+ items
        var buckets = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        void AddToBucket(string key, int idx)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return;
            }
            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
            }
            list.Add(idx);
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!string.IsNullOrEmpty(item.Core))
            {
                AddToBucket($"core:{item.Core}", i);
            }
            foreach (var tok in item.Tokens)
            {
                if (tok.Length >= 3)
                {
                    AddToBucket($"tok:{tok}", i);
                }
            }
        }

        var seenPairs = new HashSet<(int Low, int High)>();
        var candidates = new List<FoodCatalogDuplicateCandidateDto>();

        void EvaluatePair(int idxA, int idxB, bool requireHighVector)
        {
            var lo = Math.Min(idxA, idxB);
            var hi = Math.Max(idxA, idxB);
            if (!seenPairs.Add((lo, hi)))
            {
                return;
            }

            var a = items[lo];
            var b = items[hi];

            // Skip items already modeled in an explicit Shop-As family relationship
            if (a.Dto.ParentFoodItemId == b.Dto.Id || b.Dto.ParentFoodItemId == a.Dto.Id)
            {
                return;
            }

            var sameCore =
                !string.IsNullOrEmpty(a.Core)
                && string.Equals(a.Core, b.Core, StringComparison.Ordinal);

            double? vecCos = null;
            if (a.Vector is not null && b.Vector is not null && a.Vector.Length == b.Vector.Length)
            {
                vecCos = Math.Clamp(DotProduct(a.Vector, b.Vector), 0.0, 1.0);
            }

            if (requireHighVector)
            {
                if (!vecCos.HasValue || vecCos.Value < 0.88)
                {
                    return;
                }
            }

            var lex = CatalogVectorSearchService.ComputeLexicalSimilarity(
                a.NormalizedName,
                b.NormalizedName
            );

            double score;
            string reason;
            if (sameCore)
            {
                score = Math.Max(0.93, Math.Max(lex, vecCos ?? 0.0));
                reason = "Shared base ingredient (modifier variant)";
            }
            else if (vecCos.HasValue)
            {
                score = Math.Round((0.60 * vecCos.Value) + (0.40 * lex), 4);
                reason = lex >= 0.72 ? "Semantic & lexical similarity" : "Semantic synonym match";
            }
            else
            {
                score = Math.Round(lex, 4);
                reason = "Similar name or pluralization";
            }

            if (!sameCore && score < 0.72 && (!vecCos.HasValue || vecCos.Value < 0.88))
            {
                return;
            }

            var aWeight = a.Dto.ReferencedRecipeCount + a.Dto.ReferencedShoppingListItemCount;
            var bWeight = b.Dto.ReferencedRecipeCount + b.Dto.ReferencedShoppingListItemCount;
            var aIsTarget =
                aWeight != bWeight ? aWeight > bWeight
                : a.Dto.IsPantryStaple != b.Dto.IsPantryStaple ? a.Dto.IsPantryStaple
                : a.Dto.Name.Length != b.Dto.Name.Length ? a.Dto.Name.Length < b.Dto.Name.Length
                : string.CompareOrdinal(a.NormalizedName, b.NormalizedName) <= 0;

            var target = aIsTarget ? a.Dto : b.Dto;
            var source = aIsTarget ? b.Dto : a.Dto;

            var isStapleSplit = target.IsPantryStaple != source.IsPantryStaple;
            var isCategorySplit = target.Category != source.Category;

            if (
                isStapleSplit
                && !reason.Contains("staple split", StringComparison.OrdinalIgnoreCase)
            )
            {
                reason = $"{reason} · Staple mismatch";
            }

            candidates.Add(
                new FoodCatalogDuplicateCandidateDto(
                    SuggestedTarget: target,
                    CandidateSource: source,
                    SimilarityScore: Math.Round(score, 4),
                    Reason: reason,
                    IsStapleSplit: isStapleSplit,
                    IsCategorySplit: isCategorySplit
                )
            );
        }

        // Pass 1: Lexical & modifier-core blocks
        foreach (var bucket in buckets.Values)
        {
            if (bucket.Count < 2 || bucket.Count > 120)
            {
                continue;
            }

            for (var i = 0; i < bucket.Count; i++)
            {
                for (var j = i + 1; j < bucket.Count; j++)
                {
                    EvaluatePair(bucket[i], bucket[j], requireHighVector: false);
                }
            }
        }

        // Pass 2: Cross-word vector synonym sweep across top 200 most-referenced embedded items
        var topEmbeddedIndices = items
            .Select((item, idx) => (Item: item, Index: idx))
            .Where(x => x.Item.Vector is not null)
            .OrderByDescending(x => x.Item.Dto.ReferencedRecipeCount)
            .Take(200)
            .Select(x => x.Index)
            .ToList();

        var allEmbeddedIndices = items
            .Select((item, idx) => (Item: item, Index: idx))
            .Where(x => x.Item.Vector is not null)
            .Select(x => x.Index)
            .ToList();

        foreach (var i in topEmbeddedIndices)
        {
            foreach (var j in allEmbeddedIndices)
            {
                if (i == j)
                {
                    continue;
                }
                EvaluatePair(i, j, requireHighVector: true);
            }
        }

        return candidates
            .OrderByDescending(c => c.IsStapleSplit)
            .ThenByDescending(c => c.SimilarityScore)
            .ThenByDescending(c =>
                c.SuggestedTarget.ReferencedRecipeCount + c.CandidateSource.ReferencedRecipeCount
            )
            .ThenBy(c => c.SuggestedTarget.Name, StringComparer.OrdinalIgnoreCase)
            .Take(safeLimit)
            .ToList();
    }

    public async Task<BulkUpdateFoodItemsResultDto> BulkUpdateFoodItemsAsync(
        BulkUpdateFoodItemsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var distinctIds = (request.FoodItemIds ?? [])
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctIds.Count == 0 || distinctIds.Count > 200)
        {
            throw new DomainValidationException(
                "Provide between 1 and 200 food item IDs for bulk update."
            );
        }

        if (request.ClearParentFoodItem && request.ParentFoodItemId.HasValue)
        {
            throw new DomainValidationException(
                "Cannot set and clear ParentFoodItemId in the same request."
            );
        }

        if (
            !request.Category.HasValue
            && !request.IsPantryStaple.HasValue
            && !request.ParentFoodItemId.HasValue
            && !request.ClearParentFoodItem
        )
        {
            throw new DomainValidationException("Specify at least one field to update.");
        }

        if (request.ParentFoodItemId.HasValue)
        {
            var parentId = request.ParentFoodItemId.Value;
            if (distinctIds.Contains(parentId))
            {
                throw new DomainValidationException(
                    "A food item cannot be assigned as its own parent."
                );
            }

            foreach (var itemId in distinctIds)
            {
                await ValidateParentFoodItemAsync(itemId, parentId, cancellationToken);
            }
        }

        var items = await dbContext
            .FoodItems.Where(f => distinctIds.Contains(f.Id))
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            if (request.Category.HasValue)
            {
                item.Category = request.Category.Value;
            }
            if (request.IsPantryStaple.HasValue)
            {
                item.IsPantryStaple = request.IsPantryStaple.Value;
            }
            if (request.ClearParentFoodItem)
            {
                item.ParentFoodItemId = null;
            }
            else if (request.ParentFoodItemId.HasValue)
            {
                item.ParentFoodItemId = request.ParentFoodItemId.Value;
            }
        }

        if (items.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            queueSignal?.NotifyBackgroundWorkAvailable();
        }

        return new BulkUpdateFoodItemsResultDto(items.Count);
    }

    public async Task<BulkDeleteFoodItemsResultDto> PurgeUnusedFoodItemsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var replacementUsedIds = (
            await dbContext
                .RecipeIngredientReplacements.AsNoTracking()
                .Where(r => r.FoodItemId.HasValue)
                .Select(r => r.FoodItemId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken)
        ).ToHashSet();

        var unusedCandidates = await dbContext
            .FoodItems.Include(f => f.Aliases)
            .Where(f =>
                !f.RecipeIngredients.Any() && !f.ShoppingListItems.Any() && !f.ChildFoodItems.Any()
            )
            .ToListAsync(cancellationToken);

        var toDelete = unusedCandidates.Where(f => !replacementUsedIds.Contains(f.Id)).ToList();

        if (toDelete.Count == 0)
        {
            return new BulkDeleteFoodItemsResultDto(0, 0, 0, 0);
        }

        var deleteIds = toDelete.Select(f => f.Id).ToHashSet();
        var orphansClearingParent = toDelete.Where(f => f.ParentFoodItemId.HasValue).ToList();
        foreach (var item in orphansClearingParent)
        {
            item.ParentFoodItemId = null;
        }

        await using var tx = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var aliases = toDelete.SelectMany(f => f.Aliases).ToList();
        if (aliases.Count > 0)
        {
            dbContext.FoodItemAliases.RemoveRange(aliases);
        }

        dbContext.FoodItems.RemoveRange(toDelete);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken);
        }

        return new BulkDeleteFoodItemsResultDto(toDelete.Count, 0, 0, 0);
    }

    private async Task ValidateParentFoodItemAsync(
        Guid? selfId,
        Guid parentFoodItemId,
        CancellationToken cancellationToken
    )
    {
        if (selfId.HasValue && selfId.Value == parentFoodItemId)
        {
            throw new DomainValidationException(
                "A food item cannot be set as its own Shop-As parent."
            );
        }

        var hierarchy = await dbContext
            .FoodItems.AsNoTracking()
            .ToDictionaryAsync(f => f.Id, f => f.ParentFoodItemId, cancellationToken);

        if (!hierarchy.ContainsKey(parentFoodItemId))
        {
            throw new DomainValidationException("The selected parent food item does not exist.");
        }

        if (!selfId.HasValue)
        {
            return;
        }

        var visited = new HashSet<Guid> { selfId.Value };
        Guid? cursor = parentFoodItemId;
        while (cursor.HasValue)
        {
            if (!visited.Add(cursor.Value))
            {
                throw new DomainValidationException(
                    "Invalid parent food item: assignment would create a circular family hierarchy."
                );
            }

            hierarchy.TryGetValue(cursor.Value, out cursor);
        }
    }

    private static readonly HashSet<string> FoodVariantModifiers = new(StringComparer.Ordinal)
    {
        "unsalted",
        "salted",
        "extra",
        "virgin",
        "fresh",
        "freshly",
        "dried",
        "dry",
        "ground",
        "chopped",
        "minced",
        "diced",
        "sliced",
        "shredded",
        "grated",
        "organic",
        "large",
        "medium",
        "small",
        "low",
        "reduced",
        "sodium",
        "kosher",
        "fine",
        "finely",
        "coarse",
        "coarsely",
        "whole",
        "raw",
        "cooked",
        "canned",
        "frozen",
        "crushed",
        "powdered",
        "packed",
        "unbleached",
        "all-purpose",
    };

    private static string[] TokenizeFoodName(string normalizedName) =>
        NonAlphaNumFoodRegex()
            .Replace(normalizedName.ToLowerInvariant(), " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(RecipeUnitAndSectionHelpers.Singularize)
            .ToArray();

    private static string ExtractModifierStrippedCore(string normalizedName)
    {
        var tokens = TokenizeFoodName(normalizedName)
            .Where(t => !FoodVariantModifiers.Contains(t))
            .ToArray();
        return tokens.Length > 0 ? string.Join(' ', tokens) : string.Empty;
    }

    private static string NormalizeEmbeddingLookupKey(string value)
    {
        var collapsed = WhitespaceCollapseFoodRegex().Replace(value.Trim(), " ").ToLowerInvariant();
        return collapsed.Length > 400 ? collapsed[..400] : collapsed;
    }

    private static double DotProduct(float[] a, float[] b)
    {
        var len = Math.Min(a.Length, b.Length);
        double sum = 0.0;
        for (var i = 0; i < len; i++)
        {
            sum += a[i] * (double)b[i];
        }
        return sum;
    }

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonAlphaNumFoodRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceCollapseFoodRegex();
}
