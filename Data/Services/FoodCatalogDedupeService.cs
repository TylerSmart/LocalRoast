using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using App.Core.Exceptions;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

/// <summary>
/// Scans the household <c>FoodItems</c> catalog for candidate duplicate clusters (via canonical
/// extraction, fuzzy/subset token matching, and cached embeddings), evaluates them sequentially
/// (`concurrency = 1`) through the configured LLM, and computes safe per-recipe cleanup previews.
/// </summary>
public sealed partial class FoodCatalogDedupeService(
    AppDbContext dbContext,
    ILlmSettingsService llmSettingsService,
    ILlmExtractionClient llmClient,
    IIngestionQueueSignal? queueSignal = null,
    IIngestionLiveTracker? liveTracker = null,
    ILogger<FoodCatalogDedupeService>? logger = null
) : IFoodCatalogDedupeService
{
    private const int ClusterBatchSize = 5;
    private const int MaxClusterMembers = 8;

    private sealed record LlmFoodCatalogDedupePayload(
        IReadOnlyList<LlmDuplicateGroupItem>? DuplicateGroups
    );

    private sealed record LlmDuplicateGroupItem(
        string? ClusterId,
        string? TargetFoodItemId,
        IReadOnlyList<string>? SourceFoodItemIds,
        string? SuggestedCanonicalName,
        IReadOnlyList<string>? AliasFoodItemIds,
        string? Reason
    );

    private sealed class CatalogItemDescriptor
    {
        public required Guid Id { get; init; }
        public required string Name { get; init; }
        public required string NormalizedName { get; init; }
        public required FoodCategory Category { get; init; }
        public required bool IsPantryStaple { get; init; }
        public required int ReferencedRecipeCount { get; init; }
        public required int ReferencedShoppingListItemCount { get; init; }
        public required IReadOnlyList<string> Aliases { get; init; }
        public required IReadOnlyList<string> SampleDisplayNames { get; init; }
        public required string CanonicalLower { get; init; }
        public required List<string> SingularTokens { get; init; }
        public required HashSet<string> TokenSet { get; init; }
        public required string HeadNoun { get; init; }
        public required string EggPart { get; init; }
        public required string CitrusPart { get; init; }
        public required string CitrusFruit { get; init; }
        public required bool IsDried { get; init; }
        public required bool IsFrozen { get; init; }
        public required bool IsPreservedTomato { get; init; }
        public required string SaltVariant { get; init; }
        public required string ButterSaltVariant { get; init; }
        public required string CreamVariant { get; init; }
        public required string FlourVariant { get; init; }
        public required string SugarVariant { get; init; }
        public required string PaprikaVariant { get; init; }
        public required string MeatCutVariant { get; init; }
        public required string ChileVariant { get; init; }
        public required string ColorCultivarVariant { get; init; }
        public required bool IsPeppercorn { get; init; }
    }

    private sealed record CandidateCluster(
        string ClusterId,
        List<CatalogItemDescriptor> Members,
        bool HasExactCanonicalCollision,
        int TotalRecipeCount
    );

    private static readonly JsonNode DedupeJsonSchema = new JsonObject
    {
        ["type"] = "object",
        ["required"] = new JsonArray("duplicateGroups"),
        ["properties"] = new JsonObject
        {
            ["duplicateGroups"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["required"] = new JsonArray(
                        "clusterId",
                        "targetFoodItemId",
                        "sourceFoodItemIds",
                        "suggestedCanonicalName",
                        "aliasFoodItemIds",
                        "reason"
                    ),
                    ["properties"] = new JsonObject
                    {
                        ["clusterId"] = new JsonObject { ["type"] = "string" },
                        ["targetFoodItemId"] = new JsonObject { ["type"] = "string" },
                        ["sourceFoodItemIds"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "string" },
                        },
                        ["suggestedCanonicalName"] = new JsonObject { ["type"] = "string" },
                        ["aliasFoodItemIds"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "string" },
                        },
                        ["reason"] = new JsonObject { ["type"] = "string" },
                    },
                },
            },
        },
    };

    public async Task<SuggestDuplicateFoodItemsResponseDto> SuggestDuplicatesAsync(
        SuggestDuplicateFoodItemsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var maxGroups = Math.Clamp(request.MaxGroups, 1, 30);
        if (request.Search is not null && request.Search.Trim().Length > 150)
        {
            throw new DomainValidationException("Search query cannot exceed 150 characters.");
        }

        var config = await llmSettingsService.GetEffectiveConfigAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(config.TextModel))
        {
            throw new LlmHostUnavailableException(
                "No Text LLM model is configured in LLM Settings."
            );
        }

        var rawItems = await dbContext
            .FoodItems.AsNoTracking()
            .Select(f => new
            {
                f.Id,
                f.Name,
                f.NormalizedName,
                Category = f.Category ?? FoodCategory.Other,
                f.IsPantryStaple,
                Aliases = f.Aliases.Select(a => a.Alias).ToList(),
                ReferencedRecipeCount = f
                    .RecipeIngredients.Select(ri => ri.RecipeId)
                    .Distinct()
                    .Count(),
                ReferencedShoppingListItemCount = f.ShoppingListItems.Count(),
            })
            .ToListAsync(cancellationToken);

        if (rawItems.Count < 2)
        {
            return new SuggestDuplicateFoodItemsResponseDto(
                config.TextModel.Trim(),
                rawItems.Count,
                0,
                []
            );
        }

        var sampleDisplaysRaw = await dbContext
            .RecipeIngredients.AsNoTracking()
            .Where(ri => ri.FoodItemId.HasValue)
            .Select(ri => new { FoodItemId = ri.FoodItemId!.Value, ri.DisplayName })
            .ToListAsync(cancellationToken);

        var sampleDisplaysByFoodId = sampleDisplaysRaw
            .GroupBy(x => x.FoodItemId)
            .ToDictionary(
                g => g.Key,
                g =>
                    (IReadOnlyList<string>)
                        g.Select(x => x.DisplayName)
                            .Where(d => !string.IsNullOrWhiteSpace(d))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .Take(3)
                            .ToList()
            );

        var descriptors = rawItems
            .Select(item =>
            {
                sampleDisplaysByFoodId.TryGetValue(item.Id, out var samples);
                return BuildDescriptor(
                    item.Id,
                    item.Name,
                    item.NormalizedName,
                    item.Category,
                    item.IsPantryStaple,
                    item.ReferencedRecipeCount,
                    item.ReferencedShoppingListItemCount,
                    item.Aliases,
                    samples ?? []
                );
            })
            .ToList();

        var vectorsByNormText = await LoadCachedCatalogVectorsAsync(cancellationToken);

        var clusters = BuildCandidateClusters(
            descriptors,
            vectorsByNormText,
            request.Category,
            request.Search,
            maxClusters: Math.Clamp(maxGroups * 2, 4, 30)
        );

        if (clusters.Count == 0)
        {
            return new SuggestDuplicateFoodItemsResponseDto(
                config.TextModel.Trim(),
                descriptors.Count,
                0,
                []
            );
        }

        queueSignal?.PreemptBackgroundWork();

        using var workload = liveTracker?.BeginWorkload(
            kind: LlmWorkloadKind.KitchenHelper,
            title: "Scan Food Catalog Duplicates",
            segments:
            [
                new LlmWorkflowSegmentDto(
                    "dedupe_catalog",
                    "Identify Duplicate Foods",
                    LlmWorkflowSegmentState.Active,
                    SubStatus: $"{clusters.Count} cluster{(clusters.Count == 1 ? "" : "s")}"
                ),
            ],
            subtitle: $"{descriptors.Count} catalog items",
            activeModel: config.TextModel.Trim(),
            statusDetail: $"Analyzing {clusters.Count} duplicate candidate cluster(s)..."
        );

        var llmGroups = new List<LlmDuplicateGroupItem>();
        try
        {
            var dedupePrompt = IngestionPromptLoader.LoadPrompt(
                IngestionPromptLoader.Stage7DedupeFoodCatalog
            );

            var batches = clusters.Chunk(ClusterBatchSize).ToList();
            for (var batchIdx = 0; batchIdx < batches.Count; batchIdx++)
            {
                var batch = batches[batchIdx];
                if (batches.Count > 1)
                {
                    liveTracker?.CurrentWorkload?.UpdateSegmentSubStatus(
                        "dedupe_catalog",
                        $"Batch {batchIdx + 1}/{batches.Count}"
                    );
                }

                await EvaluateClusterBatchSequentiallyAsync(
                    config,
                    dedupePrompt,
                    batch,
                    llmGroups,
                    cancellationToken
                );
            }

            workload?.CompleteSegment("dedupe_catalog");
            workload?.CompleteWorkload("Duplicate scan completed.");
        }
        catch (OperationCanceledException)
        {
            workload?.CancelWorkload("Duplicate scan canceled.");
            throw;
        }
        catch (Exception ex)
        {
            workload?.FailWorkload(ex.Message);
            throw;
        }

        var descriptorById = descriptors.ToDictionary(d => d.Id);
        var clusterById = clusters.ToDictionary(c => c.ClusterId, StringComparer.OrdinalIgnoreCase);
        var allNormNamesToIds = descriptors
            .GroupBy(d => d.NormalizedName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

        var claimedIds = new HashSet<Guid>();
        var provisionalGroups =
            new List<(
                string GroupId,
                CatalogItemDescriptor Target,
                string SuggestedCanonicalName,
                FoodCategory SuggestedCategory,
                string Reason,
                List<(CatalogItemDescriptor Source, bool KeepAsAlias)> Sources
            )>();

        foreach (var rawGroup in llmGroups)
        {
            if (provisionalGroups.Count >= maxGroups)
            {
                break;
            }

            if (
                string.IsNullOrWhiteSpace(rawGroup.TargetFoodItemId)
                || !Guid.TryParse(rawGroup.TargetFoodItemId, out var targetId)
                || !descriptorById.TryGetValue(targetId, out var targetDesc)
                || claimedIds.Contains(targetId)
            )
            {
                continue;
            }

            HashSet<Guid>? allowedClusterMemberIds = null;
            if (
                !string.IsNullOrWhiteSpace(rawGroup.ClusterId)
                && clusterById.TryGetValue(rawGroup.ClusterId.Trim(), out var matchedCluster)
            )
            {
                allowedClusterMemberIds = matchedCluster.Members.Select(m => m.Id).ToHashSet();
                if (!allowedClusterMemberIds.Contains(targetId))
                {
                    continue;
                }
            }

            var validSources = new List<CatalogItemDescriptor>();
            var seenInGroup = new HashSet<Guid> { targetId };

            foreach (var rawSourceId in rawGroup.SourceFoodItemIds ?? [])
            {
                if (!Guid.TryParse(rawSourceId, out var sourceId))
                {
                    continue;
                }
                if (
                    !seenInGroup.Add(sourceId)
                    || claimedIds.Contains(sourceId)
                    || !descriptorById.TryGetValue(sourceId, out var sourceDesc)
                )
                {
                    continue;
                }
                if (
                    allowedClusterMemberIds is not null
                    && !allowedClusterMemberIds.Contains(sourceId)
                )
                {
                    continue;
                }
                if (IsCrossSkuBlocked(targetDesc, sourceDesc))
                {
                    logger?.LogDebug(
                        "Skipping LLM merge suggestion between cross-SKU items '{Target}' and '{Source}'.",
                        targetDesc.Name,
                        sourceDesc.Name
                    );
                    continue;
                }

                validSources.Add(sourceDesc);
            }

            if (validSources.Count == 0)
            {
                continue;
            }

            var groupMemberIds = validSources.Select(s => s.Id).Append(targetId).ToHashSet();

            var rawSuggestedName = string.IsNullOrWhiteSpace(rawGroup.SuggestedCanonicalName)
                ? targetDesc.Name
                : rawGroup.SuggestedCanonicalName.Trim();
            var extractedSuggested = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers(
                rawSuggestedName
            );
            var suggestedCanonical = !string.IsNullOrWhiteSpace(
                extractedSuggested.CanonicalFoodName
            )
                ? extractedSuggested.CanonicalFoodName
                : rawSuggestedName;

            if (
                !FoodNameSanitizer.IsValidFoodName(suggestedCanonical)
                || suggestedCanonical.Length > 150
            )
            {
                suggestedCanonical = targetDesc.Name;
            }

            var suggestedNorm = suggestedCanonical.Trim().ToLowerInvariant();
            if (
                allNormNamesToIds.TryGetValue(suggestedNorm, out var ownerId)
                && !groupMemberIds.Contains(ownerId)
            )
            {
                suggestedCanonical = targetDesc.Name;
            }

            HashSet<Guid>? llmAliasIds = null;
            if (rawGroup.AliasFoodItemIds is not null)
            {
                llmAliasIds = [];
                foreach (var rawAliasId in rawGroup.AliasFoodItemIds)
                {
                    if (Guid.TryParse(rawAliasId, out var aid))
                    {
                        llmAliasIds.Add(aid);
                    }
                }
            }

            var sourceEntries = new List<(CatalogItemDescriptor Source, bool KeepAsAlias)>(
                validSources.Count
            );
            foreach (var src in validSources)
            {
                var isTrueSynonym = FoodNameSanitizer.IsTrueSynonymCandidate(
                    src.Name,
                    suggestedCanonical
                );
                var keepAlias =
                    isTrueSynonym && (llmAliasIds is null || llmAliasIds.Contains(src.Id));
                sourceEntries.Add((src, keepAlias));
            }

            foreach (var id in groupMemberIds)
            {
                claimedIds.Add(id);
            }

            var suggestedCategory =
                targetDesc.Category != FoodCategory.Other
                    ? targetDesc.Category
                    : (
                        validSources
                            .Select(s => s.Category)
                            .FirstOrDefault(c => c != FoodCategory.Other)
                            is var nonOther
                        && nonOther != default
                            ? nonOther
                            : FoodCategoryClassifier.Classify(suggestedCanonical)
                    );

            var reason = string.IsNullOrWhiteSpace(rawGroup.Reason)
                ? $"Duplicate variants of '{suggestedCanonical}'."
                : rawGroup.Reason.Trim();

            provisionalGroups.Add(
                (
                    GroupId: !string.IsNullOrWhiteSpace(rawGroup.ClusterId)
                        ? rawGroup.ClusterId.Trim()
                        : $"group-{provisionalGroups.Count + 1}",
                    Target: targetDesc,
                    SuggestedCanonicalName: suggestedCanonical,
                    SuggestedCategory: suggestedCategory,
                    Reason: reason,
                    Sources: sourceEntries
                )
            );
        }

        var allInvolvedFoodIds = provisionalGroups
            .SelectMany(g => g.Sources.Select(s => s.Source.Id).Append(g.Target.Id))
            .Distinct()
            .ToList();

        var recipeRowsByFoodId =
            new Dictionary<
                Guid,
                List<(
                    Guid RecipeId,
                    string RecipeTitle,
                    string RecipeSlug,
                    Guid RecipeIngredientId,
                    Guid FoodItemId,
                    string DisplayName,
                    string? PreparationNote,
                    string? OriginalRawText,
                    int SortOrder
                )>
            >();

        if (allInvolvedFoodIds.Count > 0)
        {
            var rows = await dbContext
                .RecipeIngredients.AsNoTracking()
                .Where(ri =>
                    ri.FoodItemId.HasValue && allInvolvedFoodIds.Contains(ri.FoodItemId.Value)
                )
                .Select(ri => new
                {
                    ri.RecipeId,
                    RecipeTitle = ri.Recipe.Title,
                    RecipeSlug = ri.Recipe.Slug,
                    RecipeIngredientId = ri.Id,
                    FoodItemId = ri.FoodItemId!.Value,
                    ri.DisplayName,
                    ri.PreparationNote,
                    ri.OriginalRawText,
                    ri.SortOrder,
                })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                if (!recipeRowsByFoodId.TryGetValue(row.FoodItemId, out var list))
                {
                    list = [];
                    recipeRowsByFoodId[row.FoodItemId] = list;
                }
                list.Add(
                    (
                        row.RecipeId,
                        row.RecipeTitle,
                        row.RecipeSlug,
                        row.RecipeIngredientId,
                        row.FoodItemId,
                        row.DisplayName,
                        row.PreparationNote,
                        row.OriginalRawText,
                        row.SortOrder
                    )
                );
            }
        }

        var finalGroups = new List<DuplicateFoodItemGroupSuggestionDto>(provisionalGroups.Count);
        foreach (var group in provisionalGroups)
        {
            var duplicateSourcesDto = group
                .Sources.Select(s => new DuplicateFoodItemMemberDto(
                    FoodItemId: s.Source.Id,
                    Name: s.Source.Name,
                    Category: s.Source.Category,
                    IsPantryStaple: s.Source.IsPantryStaple,
                    ReferencedRecipeCount: s.Source.ReferencedRecipeCount,
                    ReferencedShoppingListItemCount: s.Source.ReferencedShoppingListItemCount,
                    Aliases: s.Source.Aliases,
                    SuggestedKeepAsAlias: s.KeepAsAlias
                ))
                .ToList();

            var sourceIds = group.Sources.Select(s => s.Source.Id).ToHashSet();
            var memberRows = group
                .Sources.Select(s => s.Source.Id)
                .Append(group.Target.Id)
                .Where(id => recipeRowsByFoodId.ContainsKey(id))
                .SelectMany(id => recipeRowsByFoodId[id])
                .OrderBy(r => r.RecipeTitle, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.SortOrder)
                .ToList();

            var affectedIngredients = new List<DuplicateRecipeIngredientEditPreviewDto>();
            foreach (var row in memberRows)
            {
                var foodName = descriptorById.TryGetValue(row.FoodItemId, out var fd)
                    ? fd.Name
                    : group.Target.Name;
                var isSourceMember = sourceIds.Contains(row.FoodItemId);

                var (proposedDisplay, proposedPrep, hasChanges) =
                    FoodNameSanitizer.PlanIngredientCleanupForMerge(
                        row.DisplayName,
                        row.PreparationNote,
                        row.OriginalRawText,
                        isSourceMember ? foodName : null,
                        group.SuggestedCanonicalName
                    );

                if (!isSourceMember && !hasChanges)
                {
                    continue;
                }

                affectedIngredients.Add(
                    new DuplicateRecipeIngredientEditPreviewDto(
                        RecipeId: row.RecipeId,
                        RecipeTitle: row.RecipeTitle,
                        RecipeSlug: row.RecipeSlug,
                        RecipeIngredientId: row.RecipeIngredientId,
                        CurrentFoodItemId: row.FoodItemId,
                        CurrentFoodItemName: foodName,
                        CurrentDisplayName: row.DisplayName,
                        CurrentPreparationNote: row.PreparationNote,
                        OriginalRawText: row.OriginalRawText,
                        ProposedDisplayName: proposedDisplay,
                        ProposedPreparationNote: proposedPrep,
                        HasChanges: hasChanges
                    )
                );
            }

            finalGroups.Add(
                new DuplicateFoodItemGroupSuggestionDto(
                    GroupId: group.GroupId,
                    TargetFoodItemId: group.Target.Id,
                    TargetCurrentName: group.Target.Name,
                    SuggestedCanonicalName: group.SuggestedCanonicalName,
                    SuggestedCategory: group.SuggestedCategory,
                    Reason: group.Reason,
                    DuplicateSources: duplicateSourcesDto,
                    AffectedRecipeIngredients: affectedIngredients
                )
            );
        }

        return new SuggestDuplicateFoodItemsResponseDto(
            ModelUsed: config.TextModel.Trim(),
            TotalCatalogItemsScanned: descriptors.Count,
            CandidateClustersEvaluated: clusters.Count,
            Groups: finalGroups
        );
    }

    private async Task<Dictionary<string, float[]>> LoadCachedCatalogVectorsAsync(
        CancellationToken cancellationToken
    )
    {
        var vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var latestModelTag = await dbContext
            .CatalogEmbeddings.AsNoTracking()
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => e.ModelTag)
            .FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(latestModelTag))
        {
            return vectors;
        }

        var rows = await dbContext
            .CatalogEmbeddings.AsNoTracking()
            .Where(e => e.ModelTag == latestModelTag)
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            if (row.Dimensions > 0 && row.VectorBytes.Length == row.Dimensions * sizeof(float))
            {
                vectors[row.NormalizedText] = MemoryMarshal
                    .Cast<byte, float>(row.VectorBytes.AsSpan())
                    .ToArray();
            }
        }

        return vectors;
    }

    private static List<CandidateCluster> BuildCandidateClusters(
        List<CatalogItemDescriptor> items,
        Dictionary<string, float[]> vectorsByNormText,
        FoodCategory? categoryFilter,
        string? searchFilter,
        int maxClusters
    )
    {
        var n = items.Count;
        var parent = Enumerable.Range(0, n).ToArray();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }

        var exactCanonicalCollisions = new HashSet<(int, int)>();

        // 1. Exact canonical signature groups (O(N))
        var byCanonical = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < n; i++)
        {
            var key = items[i].CanonicalLower;
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }
            if (!byCanonical.TryGetValue(key, out var list))
            {
                list = [];
                byCanonical[key] = list;
            }
            list.Add(i);
        }

        foreach (var group in byCanonical.Values)
        {
            if (group.Count < 2)
            {
                continue;
            }
            for (var k = 1; k < group.Count; k++)
            {
                var aIdx = group[0];
                var bIdx = group[k];
                if (!IsCrossSkuBlocked(items[aIdx], items[bIdx]))
                {
                    Union(aIdx, bIdx);
                    exactCanonicalCollisions.Add((Math.Min(aIdx, bIdx), Math.Max(aIdx, bIdx)));
                }
            }
        }

        // 2. Pairwise heuristic + vector clustering within non-blocked items
        for (var i = 0; i < n; i++)
        {
            var a = items[i];
            vectorsByNormText.TryGetValue(a.NormalizedName, out var vecA);

            for (var j = i + 1; j < n; j++)
            {
                if (Find(i) == Find(j))
                {
                    continue;
                }

                var b = items[j];
                if (IsCrossSkuBlocked(a, b))
                {
                    continue;
                }

                var connected = false;

                if (
                    FoodNameSanitizer.IsCompatibleFoodItemMatch(a.Name, null, null, b.Name)
                    || FoodNameSanitizer.IsCompatibleFoodItemMatch(b.Name, null, null, a.Name)
                )
                {
                    connected = true;
                    exactCanonicalCollisions.Add((i, j));
                }
                else if (
                    !string.IsNullOrEmpty(a.HeadNoun)
                    && string.Equals(a.HeadNoun, b.HeadNoun, StringComparison.Ordinal)
                    && a.HeadNoun.Length >= 3
                )
                {
                    if (
                        a.TokenSet.Count > 0
                        && b.TokenSet.Count > 0
                        && (a.TokenSet.IsSubsetOf(b.TokenSet) || b.TokenSet.IsSubsetOf(a.TokenSet))
                    )
                    {
                        connected = true;
                    }
                    else if (
                        a.SingularTokens.Count == b.SingularTokens.Count
                        && LevenshteinDistance(
                            string.Join(' ', a.SingularTokens),
                            string.Join(' ', b.SingularTokens)
                        ) <= 2
                    )
                    {
                        connected = true;
                    }
                }
                else if (
                    Math.Min(a.NormalizedName.Length, b.NormalizedName.Length) >= 6
                    && Math.Abs(a.NormalizedName.Length - b.NormalizedName.Length) <= 2
                    && LevenshteinDistance(a.NormalizedName, b.NormalizedName) <= 2
                )
                {
                    connected = true;
                }
                else if (
                    vecA is not null
                    && vectorsByNormText.TryGetValue(b.NormalizedName, out var vecB)
                    && DotProduct(vecA, vecB) >= 0.88
                )
                {
                    connected = true;
                }

                if (connected)
                {
                    Union(i, j);
                }
            }
        }

        var components = new Dictionary<int, List<int>>();
        for (var i = 0; i < n; i++)
        {
            var root = Find(i);
            if (!components.TryGetValue(root, out var list))
            {
                list = [];
                components[root] = list;
            }
            list.Add(i);
        }

        var normalizedSearch = string.IsNullOrWhiteSpace(searchFilter)
            ? null
            : searchFilter.Trim().ToLowerInvariant();

        var scoredClusters = new List<(CandidateCluster Cluster, int Score)>();
        var clusterSeq = 0;

        foreach (var memberIndices in components.Values)
        {
            if (memberIndices.Count < 2)
            {
                continue;
            }

            if (
                categoryFilter.HasValue
                && !memberIndices.Any(idx => items[idx].Category == categoryFilter.Value)
            )
            {
                continue;
            }

            if (
                normalizedSearch is not null
                && !memberIndices.Any(idx =>
                    items[idx].NormalizedName.Contains(normalizedSearch, StringComparison.Ordinal)
                    || items[idx]
                        .Aliases.Any(al =>
                            al.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase)
                        )
                )
            )
            {
                continue;
            }

            var orderedMembers = memberIndices
                .Select(idx => (Idx: idx, Item: items[idx]))
                .OrderByDescending(x => x.Item.ReferencedRecipeCount)
                .ThenBy(x => x.Item.Name.Length)
                .ThenBy(x => x.Item.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxClusterMembers)
                .ToList();

            var hasExact = false;
            for (var x = 0; x < orderedMembers.Count && !hasExact; x++)
            {
                for (var y = x + 1; y < orderedMembers.Count; y++)
                {
                    var pMin = Math.Min(orderedMembers[x].Idx, orderedMembers[y].Idx);
                    var pMax = Math.Max(orderedMembers[x].Idx, orderedMembers[y].Idx);
                    if (exactCanonicalCollisions.Contains((pMin, pMax)))
                    {
                        hasExact = true;
                        break;
                    }
                }
            }

            var members = orderedMembers.Select(x => x.Item).ToList();
            var totalRecipes = members.Sum(m => m.ReferencedRecipeCount);
            var score = (hasExact ? 10_000 : 0) + (totalRecipes * 10) + members.Count;

            scoredClusters.Add(
                (
                    new CandidateCluster(
                        ClusterId: $"cluster-{++clusterSeq}",
                        Members: members,
                        HasExactCanonicalCollision: hasExact,
                        TotalRecipeCount: totalRecipes
                    ),
                    score
                )
            );
        }

        return scoredClusters
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Cluster.Members[0].Name, StringComparer.OrdinalIgnoreCase)
            .Take(maxClusters)
            .Select(x => x.Cluster)
            .ToList();
    }

    private static CatalogItemDescriptor BuildDescriptor(
        Guid id,
        string name,
        string normalizedName,
        FoodCategory category,
        bool isPantryStaple,
        int referencedRecipeCount,
        int referencedShoppingListItemCount,
        IReadOnlyList<string> aliases,
        IReadOnlyList<string> sampleDisplayNames
    )
    {
        var extracted = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers(name);
        var canonicalLower = !string.IsNullOrWhiteSpace(extracted.CanonicalFoodName)
            ? extracted.CanonicalFoodName.Trim().ToLowerInvariant()
            : normalizedName;

        var rawTokens = NormalizeAsciiTokens(name);
        var singularTokens = rawTokens
            .Select(App.Core.Recipes.RecipeUnitAndSectionHelpers.Singularize)
            .ToList();
        var canonicalTokens = NormalizeAsciiTokens(canonicalLower)
            .Select(App.Core.Recipes.RecipeUnitAndSectionHelpers.Singularize)
            .ToList();
        var headNoun = canonicalTokens.Count > 0 ? canonicalTokens[^1] : string.Empty;

        var tokenSet = singularTokens.ToHashSet(StringComparer.Ordinal);
        var hasTomato = tokenSet.Contains("tomato");
        var isPreservedTomato =
            hasTomato
            && (
                tokenSet.Overlaps([
                    "diced",
                    "crushed",
                    "canned",
                    "stewed",
                    "paste",
                    "sauce",
                    "puree",
                ])
                || (tokenSet.Contains("sun") && tokenSet.Contains("dried"))
                || (tokenSet.Contains("fire") && tokenSet.Contains("roasted"))
                || (tokenSet.Contains("whole") && tokenSet.Contains("peeled"))
            );

        var eggPart = string.Empty;
        if (tokenSet.Contains("egg"))
        {
            if (tokenSet.Contains("yolk"))
                eggPart = "yolk";
            else if (tokenSet.Contains("white"))
                eggPart = "white";
            else
                eggPart = "whole";
        }

        var citrusFruit =
            tokenSet.FirstOrDefault(t => t is "lemon" or "lime" or "orange" or "grapefruit")
            ?? string.Empty;
        var citrusPart = string.Empty;
        if (!string.IsNullOrEmpty(citrusFruit))
        {
            if (tokenSet.Contains("zest"))
                citrusPart = "zest";
            else if (tokenSet.Contains("juice"))
                citrusPart = "juice";
            else
                citrusPart = "whole";
        }

        var saltVariant = string.Empty;
        if (tokenSet.Contains("salt"))
        {
            if (tokenSet.Contains("kosher"))
                saltVariant = "kosher";
            else if (tokenSet.Contains("sea"))
                saltVariant = "sea";
            else if (tokenSet.Contains("garlic"))
                saltVariant = "garlic";
            else if (tokenSet.Contains("celery"))
                saltVariant = "celery";
            else
                saltVariant = "table";
        }

        var butterSaltVariant = string.Empty;
        if (
            tokenSet.Contains("butter")
            && !tokenSet.Overlaps(["peanut", "almond", "cashew", "cocoa", "apple", "shea"])
        )
        {
            if (tokenSet.Contains("unsalted"))
                butterSaltVariant = "unsalted";
            else if (tokenSet.Contains("salted"))
                butterSaltVariant = "salted";
            else if (tokenSet.Contains("brown"))
                butterSaltVariant = "brown";
        }

        var creamVariant = string.Empty;
        if (tokenSet.Contains("cream"))
        {
            if (tokenSet.Contains("sour"))
                creamVariant = "sour";
            else if (tokenSet.Contains("heavy") || tokenSet.Contains("whipping"))
                creamVariant = "heavy";
            else if (tokenSet.Contains("coconut"))
                creamVariant = "coconut";
            else if (tokenSet.Contains("ice"))
                creamVariant = "ice";
        }

        var flourVariant = string.Empty;
        if (tokenSet.Contains("flour"))
        {
            if (tokenSet.Contains("bread"))
                flourVariant = "bread";
            else if (tokenSet.Contains("cake"))
                flourVariant = "cake";
            else if (tokenSet.Contains("pastry"))
                flourVariant = "pastry";
            else if (tokenSet.Contains("whole") || tokenSet.Contains("wheat"))
                flourVariant = "whole-wheat";
            else if (tokenSet.Contains("almond"))
                flourVariant = "almond";
            else if (tokenSet.Contains("all") && tokenSet.Contains("purpose"))
                flourVariant = "all-purpose";
        }

        var sugarVariant = string.Empty;
        if (tokenSet.Contains("sugar"))
        {
            if (tokenSet.Contains("brown"))
                sugarVariant = "brown";
            else if (
                tokenSet.Contains("powdered")
                || tokenSet.Contains("confectioners")
                || tokenSet.Contains("confectioner")
                || tokenSet.Contains("icing")
            )
                sugarVariant = "powdered";
            else if (tokenSet.Contains("turbinado") || tokenSet.Contains("demerara"))
                sugarVariant = "raw";
            else if (tokenSet.Contains("granulated") || tokenSet.Contains("white"))
                sugarVariant = "granulated";
        }

        var meatCutVariant =
            tokenSet.FirstOrDefault(t =>
                t
                    is "breast"
                        or "thigh"
                        or "wing"
                        or "drumstick"
                        or "tenderloin"
                        or "chop"
                        or "shoulder"
                        or "sirloin"
                        or "ribeye"
                        or "flank"
                        or "brisket"
            ) ?? string.Empty;

        var chileVariant =
            tokenSet.FirstOrDefault(t =>
                t
                    is "jalapeno"
                        or "serrano"
                        or "poblano"
                        or "habanero"
                        or "anaheim"
                        or "fresno"
                        or "thai"
                        or "chipotle"
                        or "ancho"
            ) ?? string.Empty;

        var colorCultivarVariant = string.Empty;
        if (
            tokenSet.Overlaps(["onion", "potato", "pepper", "cabbage", "bean", "lentil", "vinegar"])
        )
        {
            colorCultivarVariant =
                tokenSet.FirstOrDefault(t =>
                    t
                        is "red"
                            or "yellow"
                            or "white"
                            or "green"
                            or "black"
                            or "yukon"
                            or "russet"
                            or "sweet"
                            or "plum"
                            or "cherry"
                            or "roma"
                            or "balsamic"
                            or "cider"
                            or "rice"
                ) ?? string.Empty;
        }

        return new CatalogItemDescriptor
        {
            Id = id,
            Name = name,
            NormalizedName = normalizedName,
            Category = category,
            IsPantryStaple = isPantryStaple,
            ReferencedRecipeCount = referencedRecipeCount,
            ReferencedShoppingListItemCount = referencedShoppingListItemCount,
            Aliases = aliases,
            SampleDisplayNames = sampleDisplayNames,
            CanonicalLower = canonicalLower,
            SingularTokens = singularTokens,
            TokenSet = tokenSet,
            HeadNoun = headNoun,
            EggPart = eggPart,
            CitrusPart = citrusPart,
            CitrusFruit = citrusFruit,
            IsDried =
                tokenSet.Contains("dried")
                && !tokenSet.Contains("sun")
                && !tokenSet.Contains("freeze"),
            IsFrozen = tokenSet.Contains("frozen"),
            IsPreservedTomato = isPreservedTomato,
            SaltVariant = saltVariant,
            ButterSaltVariant = butterSaltVariant,
            CreamVariant = creamVariant,
            FlourVariant = flourVariant,
            SugarVariant = sugarVariant,
            PaprikaVariant = tokenSet.Contains("paprika")
                ? (tokenSet.Contains("smoked") ? "smoked" : "plain")
                : string.Empty,
            MeatCutVariant = meatCutVariant,
            ChileVariant = chileVariant,
            ColorCultivarVariant = colorCultivarVariant,
            IsPeppercorn = tokenSet.Contains("peppercorn"),
        };
    }

    private static bool IsCrossSkuBlocked(CatalogItemDescriptor a, CatalogItemDescriptor b)
    {
        if (
            !string.IsNullOrEmpty(a.EggPart)
            && !string.IsNullOrEmpty(b.EggPart)
            && a.EggPart != b.EggPart
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.CitrusFruit)
            && a.CitrusFruit == b.CitrusFruit
            && a.CitrusPart != b.CitrusPart
        )
        {
            return true;
        }

        if (
            a.IsDried != b.IsDried
            || a.IsFrozen != b.IsFrozen
            || a.IsPreservedTomato != b.IsPreservedTomato
        )
        {
            return true;
        }

        if (a.IsPeppercorn != b.IsPeppercorn)
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.SaltVariant)
            && !string.IsNullOrEmpty(b.SaltVariant)
            && a.SaltVariant != b.SaltVariant
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.ButterSaltVariant)
            && !string.IsNullOrEmpty(b.ButterSaltVariant)
            && a.ButterSaltVariant != b.ButterSaltVariant
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.CreamVariant)
            && !string.IsNullOrEmpty(b.CreamVariant)
            && a.CreamVariant != b.CreamVariant
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.FlourVariant)
            && !string.IsNullOrEmpty(b.FlourVariant)
            && a.FlourVariant != b.FlourVariant
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.SugarVariant)
            && !string.IsNullOrEmpty(b.SugarVariant)
            && a.SugarVariant != b.SugarVariant
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.PaprikaVariant)
            && !string.IsNullOrEmpty(b.PaprikaVariant)
            && a.PaprikaVariant != b.PaprikaVariant
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.MeatCutVariant)
            && !string.IsNullOrEmpty(b.MeatCutVariant)
            && a.MeatCutVariant != b.MeatCutVariant
        )
        {
            return true;
        }

        if (
            !string.IsNullOrEmpty(a.ChileVariant)
            && !string.IsNullOrEmpty(b.ChileVariant)
            && a.ChileVariant != b.ChileVariant
        )
        {
            return true;
        }

        if (a.ColorCultivarVariant != b.ColorCultivarVariant && a.HeadNoun == b.HeadNoun)
        {
            return true;
        }

        return false;
    }

    private async Task EvaluateClusterBatchSequentiallyAsync(
        EffectiveLlmConnectionConfig config,
        string dedupePrompt,
        CandidateCluster[] batch,
        List<LlmDuplicateGroupItem> llmGroups,
        CancellationToken cancellationToken
    )
    {
        if (batch.Length == 0)
        {
            return;
        }

        var payloadJson = JsonSerializer.Serialize(
            new
            {
                clusters = batch.Select(c => new
                {
                    clusterId = c.ClusterId,
                    items = c.Members.Select(m => new
                    {
                        id = m.Id.ToString(),
                        name = m.Name,
                        category = m.Category.ToString(),
                        isPantryStaple = m.IsPantryStaple,
                        recipeCount = m.ReferencedRecipeCount,
                        shoppingCount = m.ReferencedShoppingListItemCount,
                        aliases = m.Aliases,
                        sampleRecipeIngredients = m.SampleDisplayNames,
                    }),
                }),
            }
        );

        // Strictly sequential (concurrency = 1) per hardware constraints.
        var stageRes = await llmClient.ExecuteStructuredStageAsync<LlmFoodCatalogDedupePayload>(
            config,
            stageName: "stage7_dedupe_food_catalog",
            messages: [new("system", dedupePrompt), new("user", payloadJson)],
            jsonSchema: DedupeJsonSchema,
            overrideThinking: false,
            maxTokens: 8192,
            cancellationToken: cancellationToken
        );

        if (stageRes.Parsed?.DuplicateGroups is { Count: > 0 } batchGroups)
        {
            llmGroups.AddRange(batchGroups);
            return;
        }

        if (stageRes.Parsed is null && batch.Length > 1)
        {
            var mid = batch.Length / 2;
            logger?.LogWarning(
                "Duplicate scan batch of {Count} clusters failed to parse (doneReason={DoneReason}); splitting sequentially into {First} + {Second}.",
                batch.Length,
                stageRes.DoneReason ?? "none",
                mid,
                batch.Length - mid
            );
            await EvaluateClusterBatchSequentiallyAsync(
                config,
                dedupePrompt,
                batch[..mid],
                llmGroups,
                cancellationToken
            );
            await EvaluateClusterBatchSequentiallyAsync(
                config,
                dedupePrompt,
                batch[mid..],
                llmGroups,
                cancellationToken
            );
        }
    }

    private static List<string> NormalizeAsciiTokens(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        var decomposed = input.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }

        var ascii = sb.ToString().Normalize(NormalizationForm.FormC);
        var cleaned = NonAlnumRegex().Replace(ascii, " ").Trim();
        return cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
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

    private static int LevenshteinDistance(string s, string t)
    {
        if (s.Length == 0)
            return t.Length;
        if (t.Length == 0)
            return s.Length;

        var prev = new int[t.Length + 1];
        var curr = new int[t.Length + 1];
        for (var j = 0; j <= t.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= s.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= t.Length; j++)
            {
                var cost = s[i - 1] == t[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }

        return prev[t.Length];
    }

    [GeneratedRegex(@"[^a-z0-9\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonAlnumRegex();
}
