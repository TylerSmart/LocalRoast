using System.Text.RegularExpressions;
using App.Core.Media;
using App.Core.Recipes;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed partial class ExternalRecipeImportService(
    AppDbContext dbContext,
    IRecipeService recipeService,
    IMediaStorageService mediaStorageService
) : IExternalRecipeImportService
{
    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex SlugNonAlnumRegex();

    public async Task<ExternalRecipeImportResultDto> ImportAsync(
        Stream fileStream,
        string fileName,
        ExternalRecipeImportFormat format = ExternalRecipeImportFormat.Auto,
        CancellationToken cancellationToken = default
    )
    {
        var (detectedFormat, parsedRecipes, parserWarnings) = ExternalRecipeImportParsers.Parse(
            fileStream,
            fileName,
            format
        );

        var warnings = new List<string>(parserWarnings);
        var importedIds = new List<Guid>();
        var skippedCount = 0;

        // Preload existing normalized titles + source URLs for cheap dedupe
        var existingPairs = (
            await dbContext
                .Recipes.AsNoTracking()
                .Select(r => new { r.Title, r.SourceUrl })
                .ToListAsync(cancellationToken)
        )
            .Select(r => BuildDedupeKey(r.Title, r.SourceUrl))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Preload food items by normalized name & alias
        var foodItems = await dbContext
            .FoodItems.AsNoTracking()
            .Include(f => f.Aliases)
            .ToListAsync(cancellationToken);
        var foodIdByKey = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var fi in foodItems)
        {
            foodIdByKey.TryAdd(fi.NormalizedName, fi.Id);
            foreach (var alias in fi.Aliases)
            {
                foodIdByKey.TryAdd(alias.NormalizedAlias, fi.Id);
            }
        }

        // Preload tags by normalized name
        var tags = await dbContext.Tags.ToListAsync(cancellationToken);
        var tagIdByKey = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tags)
        {
            tagIdByKey.TryAdd(t.Name.Trim().ToLowerInvariant(), t.Id);
        }

        foreach (var parsed in parsedRecipes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var dedupeKey = BuildDedupeKey(parsed.Title, parsed.SourceUrl);
            if (existingPairs.Contains(dedupeKey))
            {
                skippedCount++;
                continue;
            }

            var tagIds = new List<Guid>();
            if (parsed.TagNames is { Count: > 0 })
            {
                foreach (var rawTag in parsed.TagNames.Take(20))
                {
                    var trimmed = rawTag?.Trim();
                    if (string.IsNullOrWhiteSpace(trimmed))
                    {
                        continue;
                    }
                    var key = trimmed.ToLowerInvariant();
                    if (!tagIdByKey.TryGetValue(key, out var tagId))
                    {
                        var tagName = trimmed.Length <= 80 ? trimmed : trimmed[..80];
                        var slug = BuildSlug(tagName);
                        if (string.IsNullOrWhiteSpace(slug))
                        {
                            continue;
                        }
                        var newTag = new Tag
                        {
                            Name = tagName,
                            Slug = await EnsureUniqueTagSlugAsync(slug, cancellationToken),
                            Category = TagCategory.Custom,
                            IsSystemSeeded = false,
                        };
                        dbContext.Tags.Add(newTag);
                        await dbContext.SaveChangesAsync(cancellationToken);
                        tagId = newTag.Id;
                        tagIdByKey[key] = tagId;
                    }
                    if (!tagIds.Contains(tagId))
                    {
                        tagIds.Add(tagId);
                    }
                }
            }

            var ingredients = new List<RecipeIngredientInput>();
            foreach (var ing in parsed.Ingredients ?? [])
            {
                var normName = ing.DisplayName.Trim().ToLowerInvariant();
                Guid? matchedFoodId = null;
                if (foodIdByKey.TryGetValue(normName, out var existingFoodId))
                {
                    matchedFoodId = existingFoodId;
                }
                else if (normName.Length is > 0 and <= 150)
                {
                    var newFood = new FoodItem
                    {
                        Name =
                            ing.DisplayName.Trim().Length <= 150
                                ? ing.DisplayName.Trim()
                                : ing.DisplayName.Trim()[..150],
                        NormalizedName = normName,
                        IsPantryStaple = false,
                    };
                    dbContext.FoodItems.Add(newFood);
                    await dbContext.SaveChangesAsync(cancellationToken);
                    matchedFoodId = newFood.Id;
                    foodIdByKey[normName] = newFood.Id;
                }

                ingredients.Add(
                    new RecipeIngredientInput(
                        SectionName: ing.SectionName,
                        Quantity: ing.Quantity,
                        MaxQuantity: ing.MaxQuantity,
                        Unit: ing.Unit,
                        CustomUnitName: ing.CustomUnitName,
                        FoodItemId: matchedFoodId,
                        DisplayName: ing.DisplayName,
                        PreparationNote: ing.PreparationNote,
                        OriginalRawText: ing.OriginalRawText
                    )
                );
            }

            var steps = (parsed.Steps ?? [])
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => new RecipeStepInput(Instruction: s.Trim()))
                .ToList();

            string? coverPath = null;
            string? thumbPath = null;
            if (parsed.PhotoBytes is { Length: > 0 })
            {
                try
                {
                    await using var photoStream = new MemoryStream(parsed.PhotoBytes);
                    var uploaded = await mediaStorageService.SaveRecipeCoverAsync(
                        photoStream,
                        parsed.PhotoFileName ?? "cover.jpg",
                        parsed.PhotoBytes.Length,
                        cancellationToken
                    );
                    coverPath = uploaded.CoverImagePath;
                    thumbPath = uploaded.ThumbnailImagePath;
                }
                catch
                {
                    warnings.Add($"Skipped invalid cover photo on '{parsed.Title}'.");
                }
            }

            var upsert = new UpsertRecipeRequest(
                Title: parsed.Title,
                Description: parsed.Description,
                Status: RecipeStatus.Published,
                BaseServings: parsed.BaseServings is >= 0.25m and <= 999m
                    ? parsed.BaseServings
                    : 4m,
                YieldDisplay: parsed.YieldDisplay,
                PrepTimeMinutes: parsed.PrepTimeMinutes,
                CookTimeMinutes: parsed.CookTimeMinutes,
                TotalTimeMinutes: parsed.TotalTimeMinutes,
                Difficulty: null,
                SourceUrl: parsed.SourceUrl,
                SourceName: parsed.SourceName ?? detectedFormat.ToString(),
                SourceAuthor: parsed.SourceAuthor,
                Ingredients: ingredients,
                Steps: steps,
                CoverImagePath: coverPath,
                ThumbnailImagePath: thumbPath,
                TagIds: tagIds,
                ActiveTimeMinutes: parsed.ActiveTimeMinutes,
                PassiveTimeMinutes: parsed.PassiveTimeMinutes,
                StorageReheatNotes: parsed.StorageReheatNotes
            );

            var created = await recipeService.CreateRecipeAsync(upsert, cancellationToken);
            importedIds.Add(created.Id);
            existingPairs.Add(dedupeKey);
        }

        return new ExternalRecipeImportResultDto(
            DetectedFormat: detectedFormat.ToString(),
            ImportedCount: importedIds.Count,
            SkippedCount: skippedCount,
            ImportedRecipeIds: importedIds,
            Warnings: warnings
        );
    }

    private static string BuildDedupeKey(string title, string? sourceUrl)
    {
        return $"{title.Trim().ToLowerInvariant()}|{(sourceUrl ?? string.Empty).Trim().ToLowerInvariant()}";
    }

    private static string BuildSlug(string value)
    {
        var raw = SlugNonAlnumRegex().Replace(value.Trim().ToLowerInvariant(), "-").Trim('-');
        return raw.Length <= 100 ? raw : raw[..100].Trim('-');
    }

    private async Task<string> EnsureUniqueTagSlugAsync(
        string baseSlug,
        CancellationToken cancellationToken
    )
    {
        var candidate = baseSlug;
        var suffix = 2;
        while (
            await dbContext
                .Tags.AsNoTracking()
                .AnyAsync(t => t.Slug == candidate, cancellationToken)
        )
        {
            candidate = $"{baseSlug}-{suffix}";
            suffix++;
        }
        return candidate;
    }
}
