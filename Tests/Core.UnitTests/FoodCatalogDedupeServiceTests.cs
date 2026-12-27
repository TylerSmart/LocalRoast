using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using App.Core.Recipes;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class FoodCatalogDedupeServiceTests
{
    private AppDbContext _dbContext = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new AppDbContext(options);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _dbContext.Dispose();
    }

    private sealed class StubLlmSettingsService(EffectiveLlmConnectionConfig config)
        : ILlmSettingsService
    {
        public Task<LlmSettingsDto> GetSettingsAsync(
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<EffectiveLlmConnectionConfig> GetEffectiveConfigAsync(
            CancellationToken cancellationToken = default
        ) => Task.FromResult(config);

        public Task<LlmSettingsDto> UpdateSettingsAsync(
            UpdateLlmSettingsRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmSettingsDto> UpdateWorkflowsAsync(
            UpdateLlmWorkflowsRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmConnectionTestResultDto> TestConnectionAsync(
            TestLlmConnectionRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<IReadOnlyList<LlmModelProfileDto>> GetModelProfilesAsync(
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmModelProfileDto> CreateModelProfileAsync(
            UpsertLlmModelProfileRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmModelProfileDto> UpdateModelProfileAsync(
            Guid id,
            UpsertLlmModelProfileRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task DeleteModelProfileAsync(
            Guid id,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmSettingsDto> SetIngestionEnabledAsync(
            bool enabled,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmSettingsDto> SetIngestionEnabledAsync(
            bool enabled,
            DateTimeOffset? autoResumeAt,
            string? pauseReason,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();
    }

    private sealed class StubDedupeLlmClient(Func<string, string>? responseBuilder = null)
        : ILlmExtractionClient
    {
        public int StructuredCallCount { get; private set; }
        public int MaxConcurrentCalls { get; private set; }
        private int _activeCalls;
        public string? LastUserPayload { get; private set; }

        public Task<LlmConnectionTestResultDto> ProbeAndListModelsAsync(
            EffectiveLlmConnectionConfig config,
            int timeoutSeconds = 15,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public async Task<LlmStructuredStageResult<T>> ExecuteStructuredStageAsync<T>(
            EffectiveLlmConnectionConfig config,
            string stageName,
            IReadOnlyList<LlmStageChatMessage> messages,
            JsonNode? jsonSchema,
            bool? overrideThinking = null,
            int maxTokens = 16384,
            CancellationToken cancellationToken = default
        )
        {
            var concurrent = Interlocked.Increment(ref _activeCalls);
            MaxConcurrentCalls = Math.Max(MaxConcurrentCalls, concurrent);
            StructuredCallCount++;
            LastUserPayload = messages[^1].Content;

            await Task.Delay(10, cancellationToken);
            Interlocked.Decrement(ref _activeCalls);

            var json = responseBuilder?.Invoke(LastUserPayload) ?? """{"duplicateGroups": []}""";
            if (string.IsNullOrWhiteSpace(json))
            {
                return new LlmStructuredStageResult<T>(
                    default,
                    json,
                    config.TextModel ?? "test",
                    10,
                    Error: "Empty response",
                    DoneReason: "length"
                );
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<T>(
                    json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
                );
                return new LlmStructuredStageResult<T>(
                    parsed,
                    json,
                    config.TextModel ?? "test",
                    10
                );
            }
            catch (JsonException ex)
            {
                return new LlmStructuredStageResult<T>(
                    default,
                    json,
                    config.TextModel ?? "test",
                    10,
                    Error: ex.Message,
                    DoneReason: "length"
                );
            }
        }

        public Task<float[][]> GenerateEmbeddingsAsync(
            EffectiveLlmConnectionConfig config,
            IReadOnlyList<string> inputs,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<string?> TranscribeRecipeImagesAsync(
            EffectiveLlmConnectionConfig config,
            LlmVisionExtractionContext context,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmSubstitutionPayload> SuggestIngredientSubstitutionsAsync(
            EffectiveLlmConnectionConfig config,
            LlmSubstitutionContext context,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<string> AnswerKitchenQuestionAsync(
            EffectiveLlmConnectionConfig config,
            LlmKitchenQuestionContext context,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<LlmDraftMealPlanPayload> DraftWeeklyMealPlanAsync(
            EffectiveLlmConnectionConfig config,
            LlmDraftMealPlanContext context,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();
    }

    private static EffectiveLlmConnectionConfig ConfiguredLlm() =>
        new(
            Provider: LlmProvider.Ollama,
            BaseUrl: "http://localhost:11434",
            ApiKey: null,
            TextModel: "gemma4:e4b",
            VisionModel: null,
            OllamaKeepAlive: "5m",
            RequestTimeoutSeconds: 120,
            AutoPublishHighConfidenceText: false
        );

    [TestMethod]
    public async Task SuggestDuplicatesAsync_WithoutConfiguredTextModel_ThrowsLlmHostUnavailableException()
    {
        var unconfigured = new EffectiveLlmConnectionConfig(
            Provider: LlmProvider.Ollama,
            BaseUrl: "http://localhost:11434",
            ApiKey: null,
            TextModel: null,
            VisionModel: null,
            OllamaKeepAlive: "5m",
            RequestTimeoutSeconds: 120,
            AutoPublishHighConfidenceText: false
        );

        var service = new FoodCatalogDedupeService(
            _dbContext,
            new StubLlmSettingsService(unconfigured),
            new StubDedupeLlmClient()
        );

        await Assert.ThrowsAsync<LlmHostUnavailableException>(() =>
            service.SuggestDuplicatesAsync(new SuggestDuplicateFoodItemsRequest())
        );
    }

    [TestMethod]
    public async Task SuggestDuplicatesAsync_BlocksCrossSkuClusters_AndSkipsLlmWhenClean()
    {
        _dbContext.FoodItems.AddRange(
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "chicken breast",
                NormalizedName = "chicken breast",
                Category = FoodCategory.MeatAndSeafood,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "chicken thigh",
                NormalizedName = "chicken thigh",
                Category = FoodCategory.MeatAndSeafood,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "red onion",
                NormalizedName = "red onion",
                Category = FoodCategory.Produce,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "onion",
                NormalizedName = "onion",
                Category = FoodCategory.Produce,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "dried rosemary",
                NormalizedName = "dried rosemary",
                Category = FoodCategory.SpicesAndSeasonings,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "rosemary",
                NormalizedName = "rosemary",
                Category = FoodCategory.Produce,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "kosher salt",
                NormalizedName = "kosher salt",
                Category = FoodCategory.SpicesAndSeasonings,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "table salt",
                NormalizedName = "table salt",
                Category = FoodCategory.SpicesAndSeasonings,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "diced tomato",
                NormalizedName = "diced tomato",
                Category = FoodCategory.CannedAndJarred,
            },
            new FoodItem
            {
                Id = Guid.NewGuid(),
                Name = "tomato",
                NormalizedName = "tomato",
                Category = FoodCategory.Produce,
            }
        );
        await _dbContext.SaveChangesAsync();

        var llm = new StubDedupeLlmClient();
        var service = new FoodCatalogDedupeService(
            _dbContext,
            new StubLlmSettingsService(ConfiguredLlm()),
            llm
        );

        var result = await service.SuggestDuplicatesAsync(new SuggestDuplicateFoodItemsRequest());

        Assert.AreEqual(0, result.CandidateClustersEvaluated);
        Assert.IsEmpty(result.Groups);
        Assert.AreEqual(0, llm.StructuredCallCount);
    }

    [TestMethod]
    public async Task SuggestDuplicatesAsync_EvaluatesClustersSequentially_EnforcesAliasGuardrails_AndBuildsRecipePreviews()
    {
        var targetChicken = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "chicken breast",
            NormalizedName = "chicken breast",
            Category = FoodCategory.MeatAndSeafood,
        };
        var sourceChickenTypo = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "skiness chicken breast",
            NormalizedName = "skiness chicken breast",
            Category = FoodCategory.Other,
        };
        var targetGreenOnion = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "green onion",
            NormalizedName = "green onion",
            Category = FoodCategory.Produce,
        };
        var sourceScallion = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "scallion",
            NormalizedName = "scallion",
            Category = FoodCategory.Produce,
        };
        _dbContext.FoodItems.AddRange(
            targetChicken,
            sourceChickenTypo,
            targetGreenOnion,
            sourceScallion
        );

        // Cached embedding pair test
        var vec = new[] { 1.0f, 0.0f };
        var vecBytes = MemoryMarshal.AsBytes(vec.AsSpan()).ToArray();
        _dbContext.CatalogEmbeddings.AddRange(
            new CatalogEmbedding
            {
                ModelTag = "embeddinggemma",
                NormalizedText = "green onion",
                Dimensions = 2,
                VectorBytes = vecBytes,
            },
            new CatalogEmbedding
            {
                ModelTag = "embeddinggemma",
                NormalizedText = "scallion",
                Dimensions = 2,
                VectorBytes = vecBytes,
            }
        );

        var recipeId = Guid.NewGuid();
        _dbContext.Recipes.Add(
            new Recipe
            {
                Id = recipeId,
                Title = "Pan-Seared Chicken",
                Slug = "pan-seared-chicken",
                Ingredients =
                [
                    new RecipeIngredient
                    {
                        Id = Guid.NewGuid(),
                        RecipeId = recipeId,
                        FoodItemId = sourceChickenTypo.Id,
                        DisplayName = "skiness chicken breasts",
                        PreparationNote = "pounded thin",
                        OriginalRawText = "1 1/2 lb skiness chicken breasts, pounded thin",
                        Quantity = 1.5m,
                        Unit = MeasurementUnit.Lb,
                    },
                ],
                Steps =
                [
                    new RecipeStep
                    {
                        Id = Guid.NewGuid(),
                        RecipeId = recipeId,
                        StepNumber = 1,
                        Instruction = "Sear.",
                    },
                ],
            }
        );
        await _dbContext.SaveChangesAsync();

        var llm = new StubDedupeLlmClient(payload =>
        {
            using var doc = JsonDocument.Parse(payload);
            var clusters = doc.RootElement.GetProperty("clusters").EnumerateArray().ToList();
            var groups = new List<object>();
            foreach (var c in clusters)
            {
                var cid = c.GetProperty("clusterId").GetString();
                var members = c.GetProperty("items").EnumerateArray().ToList();
                var names = members.Select(m => m.GetProperty("name").GetString()).ToList();
                if (names.Contains("chicken breast"))
                {
                    groups.Add(
                        new
                        {
                            clusterId = cid,
                            targetFoodItemId = targetChicken.Id.ToString(),
                            sourceFoodItemIds = new[] { sourceChickenTypo.Id.ToString() },
                            suggestedCanonicalName = "chicken breast",
                            // Intentionally include noisy typo ID in aliasFoodItemIds to test C# guardrail!
                            aliasFoodItemIds = new[] { sourceChickenTypo.Id.ToString() },
                            reason = "Trim typo variant of chicken breast.",
                        }
                    );
                }
                else if (names.Contains("green onion"))
                {
                    groups.Add(
                        new
                        {
                            clusterId = cid,
                            targetFoodItemId = targetGreenOnion.Id.ToString(),
                            sourceFoodItemIds = new[] { sourceScallion.Id.ToString() },
                            suggestedCanonicalName = "green onion",
                            aliasFoodItemIds = new[] { sourceScallion.Id.ToString() },
                            reason = "Scallion is a true synonym for green onion.",
                        }
                    );
                }
            }
            return JsonSerializer.Serialize(new { duplicateGroups = groups });
        });

        var service = new FoodCatalogDedupeService(
            _dbContext,
            new StubLlmSettingsService(ConfiguredLlm()),
            llm
        );

        var result = await service.SuggestDuplicatesAsync(new SuggestDuplicateFoodItemsRequest());

        Assert.AreEqual("gemma4:e4b", result.ModelUsed);
        Assert.AreEqual(4, result.TotalCatalogItemsScanned);
        Assert.AreEqual(2, result.CandidateClustersEvaluated);
        Assert.AreEqual(1, llm.MaxConcurrentCalls);
        Assert.HasCount(2, result.Groups);

        var chickenGroup = result.Groups.Single(g => g.TargetFoodItemId == targetChicken.Id);
        Assert.AreEqual("chicken breast", chickenGroup.SuggestedCanonicalName);
        Assert.HasCount(1, chickenGroup.DuplicateSources);
        Assert.IsFalse(chickenGroup.DuplicateSources[0].SuggestedKeepAsAlias);
        Assert.HasCount(1, chickenGroup.AffectedRecipeIngredients);
        Assert.AreEqual(
            "chicken breasts",
            chickenGroup.AffectedRecipeIngredients[0].ProposedDisplayName
        );
        Assert.AreEqual(
            "skinless, pounded thin",
            chickenGroup.AffectedRecipeIngredients[0].ProposedPreparationNote
        );
        Assert.IsTrue(chickenGroup.AffectedRecipeIngredients[0].HasChanges);

        var onionGroup = result.Groups.Single(g => g.TargetFoodItemId == targetGreenOnion.Id);
        Assert.IsTrue(onionGroup.DuplicateSources[0].SuggestedKeepAsAlias);
    }

    [TestMethod]
    public async Task SuggestDuplicatesAsync_SplitsTruncatedBatchSequentially_AndRecoversGroups()
    {
        var chicken = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "chicken breast",
            NormalizedName = "chicken breast",
            Category = FoodCategory.MeatAndSeafood,
        };
        var chickenTypo = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "skiness chicken breast",
            NormalizedName = "skiness chicken breast",
            Category = FoodCategory.MeatAndSeafood,
        };
        var pork = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "pork tenderloin",
            NormalizedName = "pork tenderloin",
            Category = FoodCategory.MeatAndSeafood,
        };
        var porkPlural = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "pork tenderloins",
            NormalizedName = "pork tenderloins",
            Category = FoodCategory.MeatAndSeafood,
        };
        _dbContext.FoodItems.AddRange(chicken, chickenTypo, pork, porkPlural);
        await _dbContext.SaveChangesAsync();

        var llm = new StubDedupeLlmClient(payload =>
        {
            using var doc = JsonDocument.Parse(payload);
            var clusters = doc.RootElement.GetProperty("clusters").EnumerateArray().ToList();
            if (clusters.Count > 1)
            {
                // Simulate done_reason: length truncation when the batch has multiple clusters.
                return "{truncated";
            }

            var c = clusters[0];
            var cid = c.GetProperty("clusterId").GetString();
            var names = c.GetProperty("items")
                .EnumerateArray()
                .Select(m => m.GetProperty("name").GetString())
                .ToList();

            if (names.Contains("chicken breast"))
            {
                return JsonSerializer.Serialize(
                    new
                    {
                        duplicateGroups = new[]
                        {
                            new
                            {
                                clusterId = cid,
                                targetFoodItemId = chicken.Id.ToString(),
                                sourceFoodItemIds = new[] { chickenTypo.Id.ToString() },
                                suggestedCanonicalName = "chicken breast",
                                aliasFoodItemIds = Array.Empty<string>(),
                                reason = "Trim typo duplicate.",
                            },
                        },
                    }
                );
            }

            return JsonSerializer.Serialize(
                new
                {
                    duplicateGroups = new[]
                    {
                        new
                        {
                            clusterId = cid,
                            targetFoodItemId = pork.Id.ToString(),
                            sourceFoodItemIds = new[] { porkPlural.Id.ToString() },
                            suggestedCanonicalName = "pork tenderloin",
                            aliasFoodItemIds = Array.Empty<string>(),
                            reason = "Plural duplicate.",
                        },
                    },
                }
            );
        });

        var service = new FoodCatalogDedupeService(
            _dbContext,
            new StubLlmSettingsService(ConfiguredLlm()),
            llm
        );

        var result = await service.SuggestDuplicatesAsync(new SuggestDuplicateFoodItemsRequest());

        Assert.AreEqual(2, result.CandidateClustersEvaluated);
        Assert.AreEqual(3, llm.StructuredCallCount);
        Assert.AreEqual(1, llm.MaxConcurrentCalls);
        Assert.HasCount(2, result.Groups);
    }
}
