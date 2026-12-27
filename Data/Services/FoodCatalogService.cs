using System.Text.Json;
using App.Core.Common;
using App.Core.Exceptions;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using App.Core.Shopping;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class FoodCatalogService(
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
                f.Category ?? FoodCategory.Other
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
                f.Category ?? FoodCategory.Other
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
                f.Category ?? FoodCategory.Other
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

        var foodItem = new FoodItem
        {
            Name = request.Name.Trim(),
            NormalizedName = normName,
            IsPantryStaple = request.IsPantryStaple,
            Category = request.Category ?? FoodCategoryClassifier.Classify(request.Name),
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

        foodItem.Name = request.Name.Trim();
        foodItem.NormalizedName = normName;
        foodItem.IsPantryStaple = request.IsPantryStaple;
        if (request.Category.HasValue)
        {
            foodItem.Category = request.Category.Value;
        }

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

        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            dbContext.ChangeTracker.Clear();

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

            // Flush FK unlinks before deleting FoodItems to satisfy Restrict FK constraints.
            if (
                linkedIngredients.Count > 0
                || linkedReplacements.Count > 0
                || linkedShoppingItems.Count > 0
            )
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var aliasesToRemove = foodItems.SelectMany(f => f.Aliases).ToList();
            if (aliasesToRemove.Count > 0)
            {
                dbContext.FoodItemAliases.RemoveRange(aliasesToRemove);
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
        });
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

        var cleanTargetCanonicalName = string.IsNullOrWhiteSpace(request.TargetCanonicalName)
            ? null
            : request.TargetCanonicalName.Trim();
        if (cleanTargetCanonicalName is not null)
        {
            if (!FoodNameSanitizer.IsValidFoodName(cleanTargetCanonicalName))
            {
                throw new DomainValidationException(
                    $"Target food item name cannot be a placeholder or invalid name like '{request.TargetCanonicalName}'."
                );
            }

            if (cleanTargetCanonicalName.Length > 150)
            {
                throw new DomainValidationException(
                    "Target food item name cannot exceed 150 characters."
                );
            }
        }

        if (request.RecipeIngredientPatches is { Count: > 0 })
        {
            foreach (var patch in request.RecipeIngredientPatches)
            {
                if (patch.RecipeIngredientId == Guid.Empty)
                {
                    throw new DomainValidationException(
                        "Recipe ingredient patch ID must be specified."
                    );
                }
                if (
                    string.IsNullOrWhiteSpace(patch.DisplayName)
                    || patch.DisplayName.Trim().Length > 200
                )
                {
                    throw new DomainValidationException(
                        "Patched ingredient display name must be between 1 and 200 characters."
                    );
                }
                if (patch.PreparationNote is not null && patch.PreparationNote.Trim().Length > 200)
                {
                    throw new DomainValidationException(
                        "Patched ingredient preparation note cannot exceed 200 characters."
                    );
                }
            }
        }

        var excludedCollisionIds = new HashSet<Guid>(distinctSourceIds)
        {
            request.TargetFoodItemId,
        };
        var nowUtc = timeProvider?.GetUtcNow() ?? DateTimeOffset.UtcNow;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        var outcome = await strategy.ExecuteAsync(async () =>
        {
            dbContext.ChangeTracker.Clear();

            await using var tx = dbContext.Database.IsRelational()
                ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
                : null;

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

            var oldTargetName = target.Name;
            var finalTargetName = cleanTargetCanonicalName ?? target.Name;
            var finalTargetNormName = NormalizeKey(finalTargetName);
            var targetRenamed =
                cleanTargetCanonicalName is not null
                && !string.Equals(target.Name, cleanTargetCanonicalName, StringComparison.Ordinal);

            if (cleanTargetCanonicalName is not null)
            {
                var collidesWithExternal =
                    await dbContext.FoodItems.AnyAsync(
                        f =>
                            !excludedCollisionIds.Contains(f.Id)
                            && f.NormalizedName == finalTargetNormName,
                        cancellationToken
                    )
                    || await dbContext.FoodItemAliases.AnyAsync(
                        a =>
                            !excludedCollisionIds.Contains(a.FoodItemId)
                            && a.NormalizedAlias == finalTargetNormName,
                        cancellationToken
                    );

                if (collidesWithExternal)
                {
                    throw new ConflictException(
                        $"A food item or alias with the name '{cleanTargetCanonicalName}' already exists."
                    );
                }
            }

            var sourceNameById = sources.ToDictionary(s => s.Id, s => s.Name);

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
                var sourceFoodName =
                    rep.FoodItemId.HasValue
                    && sourceNameById.TryGetValue(rep.FoodItemId.Value, out var sName)
                        ? sName
                        : null;
                rep.FoodItemId = target.Id;

                if (request.RecipeIngredientPatches is not null)
                {
                    var (cleanRepDisplay, cleanRepPrep, hasRepChanges) =
                        FoodNameSanitizer.PlanIngredientCleanupForMerge(
                            rep.DisplayName,
                            rep.PreparationNote,
                            null,
                            sourceFoodName,
                            finalTargetName
                        );
                    if (hasRepChanges)
                    {
                        rep.DisplayName = cleanRepDisplay;
                        rep.PreparationNote = cleanRepPrep;
                    }
                }
            }

            var repointedRecipeIngredientCount = repointedRecipeIngredients.Count;

            // Apply optional in-place RecipeIngredient text/prep-note cleanups without changing RecipeIngredient.Id
            var updatedRecipeIngredientCount = 0;
            if (request.RecipeIngredientPatches is { Count: > 0 } patches)
            {
                var targetOwnedIngredients = await dbContext
                    .RecipeIngredients.Where(ri => ri.FoodItemId == target.Id)
                    .ToListAsync(cancellationToken);

                var patchableById = repointedRecipeIngredients
                    .Concat(targetOwnedIngredients)
                    .DistinctBy(ri => ri.Id)
                    .ToDictionary(ri => ri.Id);

                var touchedRecipeIds = new HashSet<Guid>();
                foreach (var patch in patches)
                {
                    if (!patchableById.TryGetValue(patch.RecipeIngredientId, out var ri))
                    {
                        continue;
                    }

                    var nextDisplay = patch.DisplayName.Trim();
                    var nextPrep =
                        App.Core.Recipes.RecipeUnitAndSectionHelpers.CleanPreparationNote(
                            patch.PreparationNote,
                            200
                        );

                    if (
                        !string.Equals(ri.DisplayName, nextDisplay, StringComparison.Ordinal)
                        || !string.Equals(ri.PreparationNote, nextPrep, StringComparison.Ordinal)
                    )
                    {
                        ri.DisplayName = nextDisplay;
                        ri.PreparationNote = nextPrep;
                        updatedRecipeIngredientCount++;
                        touchedRecipeIds.Add(ri.RecipeId);
                    }
                }

                if (touchedRecipeIds.Count > 0)
                {
                    var touchedRecipes = await dbContext
                        .Recipes.Where(r => touchedRecipeIds.Contains(r.Id))
                        .ToListAsync(cancellationToken);
                    foreach (var r in touchedRecipes)
                    {
                        r.ModifiedAt = nowUtc;
                    }
                }
            }

            // Re-point ShoppingListItems & consolidate
            var sourceShoppingItems = await dbContext
                .ShoppingListItems.Include(i => i.Sources)
                .Where(i => i.FoodItemId.HasValue && distinctSourceIds.Contains(i.FoodItemId.Value))
                .ToListAsync(cancellationToken);

            var repointedShoppingListItemCount = sourceShoppingItems.Count;
            var affectedListIds = sourceShoppingItems
                .Select(i => i.ShoppingListId)
                .Distinct()
                .ToList();

            var sourceNames = sources
                .Select(s => s.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in sourceShoppingItems)
            {
                item.FoodItemId = target.Id;
                if (sourceNames.Contains(item.DisplayName) || targetRenamed)
                {
                    item.DisplayName = finalTargetName;
                }
            }

            if (targetRenamed)
            {
                var targetRenamedShoppingItems = await dbContext
                    .ShoppingListItems.Where(i => i.FoodItemId == target.Id)
                    .ToListAsync(cancellationToken);
                foreach (var item in targetRenamedShoppingItems)
                {
                    if (
                        string.Equals(
                            item.DisplayName,
                            oldTargetName,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        item.DisplayName = finalTargetName;
                        if (!affectedListIds.Contains(item.ShoppingListId))
                        {
                            affectedListIds.Add(item.ShoppingListId);
                        }
                    }
                }
            }

            var consolidatedCount = 0;
            if (affectedListIds.Count > 0)
            {
                var targetShoppingItems = await dbContext
                    .ShoppingListItems.Include(i => i.Sources)
                    .Where(i =>
                        affectedListIds.Contains(i.ShoppingListId) && i.FoodItemId == target.Id
                    )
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
                            finalTargetName,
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
                                            finalTargetName,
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
                                        finalTargetName,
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
                            surviving.DisplayName = finalTargetName;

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

                    if (draft?.Ingredients is not null)
                    {
                        var changedDraft = false;
                        var updatedIngredients = draft
                            .Ingredients.Select(ing =>
                            {
                                var updatedIng = ing;
                                if (
                                    ing.MatchedFoodItemId.HasValue
                                    && (
                                        distinctSourceIds.Contains(ing.MatchedFoodItemId.Value)
                                        || (
                                            targetRenamed
                                            && ing.MatchedFoodItemId.Value == target.Id
                                        )
                                    )
                                )
                                {
                                    changedDraft = true;
                                    updatedIng = updatedIng with
                                    {
                                        MatchedFoodItemId = target.Id,
                                        MatchedFoodItemName = finalTargetName,
                                    };
                                }

                                if (ing.Replacements is { Count: > 0 })
                                {
                                    var repChanged = false;
                                    var updatedReps = ing
                                        .Replacements.Select(rep =>
                                        {
                                            if (
                                                rep.MatchedFoodItemId.HasValue
                                                && (
                                                    distinctSourceIds.Contains(
                                                        rep.MatchedFoodItemId.Value
                                                    )
                                                    || (
                                                        targetRenamed
                                                        && rep.MatchedFoodItemId.Value == target.Id
                                                    )
                                                )
                                            )
                                            {
                                                repChanged = true;
                                                return rep with
                                                {
                                                    MatchedFoodItemId = target.Id,
                                                    MatchedFoodItemName = finalTargetName,
                                                };
                                            }
                                            return rep;
                                        })
                                        .ToList();

                                    if (repChanged)
                                    {
                                        changedDraft = true;
                                        updatedIng = updatedIng with { Replacements = updatedReps };
                                    }
                                }

                                return updatedIng;
                            })
                            .ToList();

                        if (changedDraft)
                        {
                            draft = draft with { Ingredients = updatedIngredients };
                            job.ExtractedDraftJson = JsonSerializer.Serialize(draft, JsonOptions);
                        }
                    }
                }
                catch
                {
                    // Ignore parse errors on drafts
                }
            }

            // Aliases & staged unique-index-safe saves inside the transaction:
            // 1) Remove self-matching/source aliases and flush FK re-pointing + removals
            // 2) Delete source FoodItems so their NormalizedName/NormalizedAlias slots are freed
            // 3) Rename target (if requested) and insert newly promoted aliases
            var addedAliases = new List<string>();
            var aliasesToInsert = new List<(string Alias, string NormAlias)>();
            var knownNormKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                finalTargetNormName,
            };

            if (cleanTargetCanonicalName is not null)
            {
                var selfMatchingAliases = target
                    .Aliases.Where(a => a.NormalizedAlias == finalTargetNormName)
                    .ToList();
                foreach (var redundantAlias in selfMatchingAliases)
                {
                    target.Aliases.Remove(redundantAlias);
                    dbContext.FoodItemAliases.Remove(redundantAlias);
                }
            }

            foreach (var a in target.Aliases)
            {
                knownNormKeys.Add(a.NormalizedAlias);
            }

            if (request.ExplicitAliasesToKeep is not null)
            {
                foreach (var source in sources)
                {
                    foreach (var alias in source.Aliases.ToList())
                    {
                        dbContext.FoodItemAliases.Remove(alias);
                    }
                }

                foreach (var rawAlias in request.ExplicitAliasesToKeep)
                {
                    var trimmed = rawAlias?.Trim();
                    if (
                        string.IsNullOrWhiteSpace(trimmed)
                        || trimmed.Length > 150
                        || !FoodNameSanitizer.IsValidFoodName(trimmed)
                    )
                    {
                        continue;
                    }

                    var normAlias = trimmed.ToLowerInvariant();
                    if (!knownNormKeys.Add(normAlias))
                    {
                        continue;
                    }

                    var collidesExternally =
                        await dbContext.FoodItems.AnyAsync(
                            f =>
                                !excludedCollisionIds.Contains(f.Id)
                                && f.NormalizedName == normAlias,
                            cancellationToken
                        )
                        || await dbContext.FoodItemAliases.AnyAsync(
                            a =>
                                !excludedCollisionIds.Contains(a.FoodItemId)
                                && a.NormalizedAlias == normAlias,
                            cancellationToken
                        );

                    if (collidesExternally)
                    {
                        continue;
                    }

                    aliasesToInsert.Add((trimmed, normAlias));
                    addedAliases.Add(trimmed);
                }
            }
            else if (request.KeepSourceNamesAsAliases)
            {
                foreach (var source in sources)
                {
                    foreach (var alias in source.Aliases.ToList())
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
                        aliasesToInsert.Add((source.Name, source.NormalizedName));
                        addedAliases.Add(source.Name);
                    }
                }
            }
            else
            {
                foreach (var source in sources)
                {
                    foreach (var alias in source.Aliases.ToList())
                    {
                        dbContext.FoodItemAliases.Remove(alias);
                    }
                }
            }

            // Save 1: flush FK re-pointing, recipe cleanups, shopping consolidations, and alias removals/re-parenting
            await dbContext.SaveChangesAsync(cancellationToken);

            // Save 2: delete source FoodItems to free their NormalizedName / NormalizedAlias slots
            dbContext.FoodItems.RemoveRange(sources);
            await dbContext.SaveChangesAsync(cancellationToken);

            // Save 3: apply target rename and insert newly promoted aliases
            if (cleanTargetCanonicalName is not null)
            {
                target.Name = finalTargetName;
                target.NormalizedName = finalTargetNormName;
            }

            foreach (var (alias, normAlias) in aliasesToInsert)
            {
                dbContext.FoodItemAliases.Add(
                    new FoodItemAlias
                    {
                        FoodItemId = target.Id,
                        Alias = alias,
                        NormalizedAlias = normAlias,
                    }
                );
            }

            if (cleanTargetCanonicalName is not null || aliasesToInsert.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            if (tx is not null)
            {
                await tx.CommitAsync(cancellationToken);
            }

            return (
                TargetId: target.Id,
                MergedSourceCount: sources.Count,
                RepointedRecipeIngredientCount: repointedRecipeIngredientCount,
                RepointedShoppingListItemCount: repointedShoppingListItemCount,
                ConsolidatedCount: consolidatedCount,
                AddedAliases: addedAliases,
                UpdatedRecipeIngredientCount: updatedRecipeIngredientCount,
                AffectedListIds: affectedListIds
            );
        });

        queueSignal?.NotifyBackgroundWorkAvailable();

        // Broadcast realtime SignalR updates if affected
        if (
            outcome.AffectedListIds.Count > 0
            && shoppingListService is not null
            && shoppingRealtimeNotifier is not null
        )
        {
            var catalogSummary = await shoppingListService.GetShoppingListsAsync(cancellationToken);

            foreach (var listId in outcome.AffectedListIds)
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
                        nowUtc
                    );
                    var catEvt = new ShoppingListsCatalogChangedDto(
                        ShoppingRealtimeEventType.ListUpdated,
                        listId,
                        catalogSummary,
                        nowUtc
                    );
                    await shoppingRealtimeNotifier.NotifyListChangedAsync(
                        listEvt,
                        catEvt,
                        cancellationToken
                    );
                }
            }
        }

        var targetDto = (await GetFoodItemByIdAsync(outcome.TargetId, cancellationToken))!;
        return new MergeFoodItemsResultDto(
            targetDto,
            outcome.MergedSourceCount,
            outcome.RepointedRecipeIngredientCount,
            outcome.RepointedShoppingListItemCount,
            outcome.ConsolidatedCount,
            outcome.AddedAliases,
            outcome.UpdatedRecipeIngredientCount
        );
    }
}
