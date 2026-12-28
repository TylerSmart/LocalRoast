using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using App.Core.Authentication;
using App.Core.FoodCatalog;
using App.Core.Maintenance;
using App.Core.Mcp;
using App.Core.Recipes;
using App.Core.Shopping;
using App.Data;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class Wave2ImprovementsIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static async Task<AuthResponse> RegisterAndAuthenticateAsync(
        HttpClient client,
        string email,
        string username
    )
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    [TestMethod]
    public async Task RecipeTimesAndStorageNotes_CrudAndBackfillPreserveModifiedAt()
    {
        await RegisterAndAuthenticateAsync(_client, "w2_times@example.com", "w2times");

        // 1. Create a recipe WITH explicit active/passive/storage notes
        var explicitResp = await _client.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(
                Title: "Explicitly Timed Soup",
                BaseServings: 4m,
                ActiveTimeMinutes: 15,
                PassiveTimeMinutes: 45,
                StorageReheatNotes: "Keeps 4 days in fridge; reheat gently.",
                Steps: [new RecipeStepInput(Instruction: "Simmer broth 45 minutes.")]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, explicitResp.StatusCode);
        var explicitRecipe = await explicitResp.Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(explicitRecipe);
        Assert.AreEqual(15, explicitRecipe.ActiveTimeMinutes);
        Assert.AreEqual(45, explicitRecipe.PassiveTimeMinutes);
        Assert.AreEqual(60, explicitRecipe.TotalTimeMinutes);
        Assert.AreEqual(
            "Keeps 4 days in fridge; reheat gently.",
            explicitRecipe.StorageReheatNotes
        );

        // 2. Create a recipe MISSING times, but with step timers (mirroring the 1,588 imported recipes)
        var untimedResp = await _client.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(
                Title: "Untimed Braised Short Ribs",
                BaseServings: 4m,
                Ingredients:
                [
                    new RecipeIngredientInput(DisplayName: "Beef Short Ribs"),
                    new RecipeIngredientInput(DisplayName: "Beef Broth"),
                    new RecipeIngredientInput(DisplayName: "Carrots"),
                    new RecipeIngredientInput(DisplayName: "Onion"),
                ],
                Steps:
                [
                    new RecipeStepInput(
                        Instruction: "Sear ribs until browned.",
                        Timers: [new RecipeStepTimerInput(300, "Sear ribs")]
                    ),
                    new RecipeStepInput(
                        Instruction: "Braise low and slow.",
                        Timers: [new RecipeStepTimerInput(7200, "Braise ribs")]
                    ),
                ]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, untimedResp.StatusCode);
        var untimedRecipe = await untimedResp.Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(untimedRecipe);
        Assert.IsNull(untimedRecipe.TotalTimeMinutes);

        var sentinelModifiedAt = new DateTimeOffset(2025, 1, 15, 12, 0, 0, TimeSpan.Zero);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Recipes.FirstAsync(r => r.Id == untimedRecipe.Id);
            entity.ModifiedAt = sentinelModifiedAt;
            await db.SaveChangesAsync();
            // Explicitly force sentinel ModifiedAt bypassing SaveChanges interceptor override
            using var restoreScope =
                App.Data.Auditing.AuditSaveChangesInterceptor.BeginRestoreScope();
            entity.ModifiedAt = sentinelModifiedAt;
            await db.SaveChangesAsync();
        }

        // 3. Backfill via admin endpoint -> updates missing times WITHOUT altering ModifiedAt
        var backfillResp = await _client.PostAsync("/api/account/backfill-recipe-times", null);
        Assert.AreEqual(HttpStatusCode.OK, backfillResp.StatusCode);
        var backfillResult =
            await backfillResp.Content.ReadFromJsonAsync<BackfillRecipeTimesResultDto>();
        Assert.IsNotNull(backfillResult);
        Assert.AreEqual(1, backfillResult.UpdatedCount);
        Assert.AreEqual(1, backfillResult.SkippedAlreadyTimedCount);

        var afterBackfill = await _client.GetFromJsonAsync<RecipeDetailDto>(
            $"/api/recipes/{untimedRecipe.Id}"
        );
        Assert.IsNotNull(afterBackfill);
        Assert.IsNotNull(afterBackfill.ActiveTimeMinutes);
        Assert.IsNotNull(afterBackfill.PassiveTimeMinutes);
        Assert.IsTrue(afterBackfill.TotalTimeMinutes > 120);
        Assert.AreEqual(sentinelModifiedAt, afterBackfill.ModifiedAt);
    }

    [TestMethod]
    public async Task CookbookSearchSortingPinnedSimilarRandomizerAndBulkOrg_AllWorkEndToEnd()
    {
        await RegisterAndAuthenticateAsync(_client, "w2_search@example.com", "w2search");

        // Create collections (one pinned) & tags
        var familyResp = await _client.PostAsJsonAsync(
            "/api/collections",
            new UpsertCollectionRequest("Davis Family Favorites", IsPinned: true)
        );
        Assert.AreEqual(HttpStatusCode.Created, familyResp.StatusCode);
        var familyColl = await familyResp.Content.ReadFromJsonAsync<CollectionDto>();
        Assert.IsNotNull(familyColl);
        Assert.IsTrue(familyColl.IsPinned);

        var regularResp = await _client.PostAsJsonAsync(
            "/api/collections",
            new UpsertCollectionRequest("Test Cookbook", SortOrder: -10, IsPinned: false)
        );
        Assert.AreEqual(HttpStatusCode.Created, regularResp.StatusCode);
        var regularColl = await regularResp.Content.ReadFromJsonAsync<CollectionDto>();
        Assert.IsNotNull(regularColl);

        // Pinned collection sorts ahead of non-pinned even with higher SortOrder
        var colls = await _client.GetFromJsonAsync<List<CollectionDto>>("/api/collections");
        Assert.IsNotNull(colls);
        Assert.AreEqual(familyColl.Id, colls[0].Id);

        var garlic = await (
            await _client.PostAsJsonAsync("/api/food-items", new CreateFoodItemRequest("Garlic"))
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        var ginger = await (
            await _client.PostAsJsonAsync("/api/food-items", new CreateFoodItemRequest("Ginger"))
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        Assert.IsNotNull(garlic);
        Assert.IsNotNull(ginger);

        var dinnerTag = await (
            await _client.PostAsJsonAsync(
                "/api/tags",
                new UpsertTagRequest("Dinner", TagCategory.Course)
            )
        ).Content.ReadFromJsonAsync<TagDto>();
        Assert.IsNotNull(dinnerTag);

        var r1 = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Zesty Garlic Stir Fry",
                    ActiveTimeMinutes: 15,
                    TotalTimeMinutes: 20,
                    SourceBookTitle: "Weeknight Magic",
                    Ingredients:
                    [
                        new RecipeIngredientInput(FoodItemId: garlic.Id, DisplayName: "Garlic"),
                        new RecipeIngredientInput(FoodItemId: ginger.Id, DisplayName: "Ginger"),
                    ],
                    Steps:
                    [
                        new RecipeStepInput(
                            Instruction: "Sear rapidly in a blazing wok with sesame oil."
                        ),
                    ],
                    CollectionIds: [regularColl.Id],
                    TagIds: [dinnerTag.Id]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();

        var r2 = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Family Roast Chicken",
                    ActiveTimeMinutes: 20,
                    TotalTimeMinutes: 75,
                    SourceBookTitle: "Family Binder",
                    Ingredients:
                    [
                        new RecipeIngredientInput(FoodItemId: garlic.Id, DisplayName: "Garlic"),
                        new RecipeIngredientInput(FoodItemId: ginger.Id, DisplayName: "Ginger"),
                    ],
                    Steps: [new RecipeStepInput(Instruction: "Roast slowly in oven.")],
                    CollectionIds: [familyColl.Id],
                    TagIds: [dinnerTag.Id]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(r1);
        Assert.IsNotNull(r2);

        // Make r1 look newer cleanly? Actually r2 is created second and in pinned collection; let's check both search & sort:
        // Multi-word AND matching across Title + Step Instruction ("zesty wok")
        var stepSearch = await _client.GetFromJsonAsync<RecipePagedResultDto>(
            "/api/recipes?search=zesty+wok&page=1&pageSize=10"
        );
        Assert.IsNotNull(stepSearch);
        Assert.HasCount(1, stepSearch.Items);
        Assert.AreEqual(r1.Id, stepSearch.Items[0].Id);

        // MCP Search parity (step instruction token "blazing wok")
        using (var scope = _factory.Services.CreateScope())
        {
            var mcpCookbook = scope.ServiceProvider.GetRequiredService<IMcpCookbookService>();
            var mcpResults = await mcpCookbook.SearchRecipesAsync(
                new McpRecipeSearchRequest(Query: "blazing garlic")
            );
            Assert.HasCount(1, mcpResults);
            Assert.AreEqual(r1.Id, mcpResults[0].Id);
        }

        // SourceBooks endpoint
        var books = await _client.GetFromJsonAsync<List<SourceBookOptionDto>>(
            "/api/recipes/source-books"
        );
        Assert.IsNotNull(books);
        Assert.AreEqual(2, books.Count);

        // Sort by Title Asc & TotalTime Asc
        var sortedByTitle = await _client.GetFromJsonAsync<RecipePagedResultDto>(
            "/api/recipes?sortBy=Title&sortDirection=Asc&page=1&pageSize=10"
        );
        Assert.IsNotNull(sortedByTitle);
        Assert.AreEqual("Family Roast Chicken", sortedByTitle.Items[0].Title);

        // SourceBookTitle + MaxActiveTimeMinutes filter
        var quickWok = await _client.GetFromJsonAsync<RecipePagedResultDto>(
            "/api/recipes?maxActiveTimeMinutes=15&sourceBookTitle=Weeknight+Magic&page=1&pageSize=10"
        );
        Assert.IsNotNull(quickWok);
        Assert.HasCount(1, quickWok.Items);
        Assert.AreEqual(r1.Id, quickWok.Items[0].Id);

        // Similar recipes (0-LLM Jaccard fallback)
        var similarFallback = await _client.GetFromJsonAsync<List<SimilarRecipeDto>>(
            $"/api/recipes/{r1.Id}/similar"
        );
        Assert.IsNotNull(similarFallback);
        Assert.AreEqual(1, similarFallback.Count);
        Assert.AreEqual(r2.Id, similarFallback[0].Recipe.Id);

        // Similar recipes (vector cosine path when embeddings are present)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            float[] v1 = [1f, 0f, 0f, 0f];
            float[] v2 = [0.95f, 0.31f, 0f, 0f];
            db.RecipeEmbeddings.AddRange(
                new RecipeEmbedding
                {
                    RecipeId = r1.Id,
                    ModelTag = "test-embed",
                    ContentHash = "h1",
                    EmbeddingText = "r1",
                    Dimensions = 4,
                    VectorBytes = MemoryMarshal.AsBytes(v1.AsSpan()).ToArray(),
                },
                new RecipeEmbedding
                {
                    RecipeId = r2.Id,
                    ModelTag = "test-embed",
                    ContentHash = "h2",
                    EmbeddingText = "r2",
                    Dimensions = 4,
                    VectorBytes = MemoryMarshal.AsBytes(v2.AsSpan()).ToArray(),
                }
            );
            await db.SaveChangesAsync();
        }

        var similarVector = await _client.GetFromJsonAsync<List<SimilarRecipeDto>>(
            $"/api/recipes/{r1.Id}/similar"
        );
        Assert.IsNotNull(similarVector);
        Assert.AreEqual(1, similarVector.Count);
        Assert.AreEqual("Semantic & flavor profile match", similarVector[0].MatchReason);

        // Randomizer with CollectionId filter
        var randomFiltered = await _client.GetFromJsonAsync<List<RecipeDetailDto>>(
            $"/api/recipes/random?collectionId={familyColl.Id}&neverCookedOnly=true"
        );
        Assert.IsNotNull(randomFiltered);
        Assert.AreEqual(1, randomFiltered.Count);
        Assert.AreEqual(r2.Id, randomFiltered[0].Id);

        // Bulk organization
        var bulkOrgResp = await _client.PostAsJsonAsync(
            "/api/recipes/bulk-organization",
            new BulkRecipeOrganizationRequest(
                RecipeIds: [r1.Id, r2.Id],
                RemoveCollectionIds: [regularColl.Id],
                AddCollectionIds: [familyColl.Id]
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, bulkOrgResp.StatusCode);
        var bulkOrgRes =
            await bulkOrgResp.Content.ReadFromJsonAsync<BulkRecipeOrganizationResultDto>();
        Assert.IsNotNull(bulkOrgRes);
        Assert.AreEqual(1, bulkOrgRes.UpdatedCount); // r1 gained familyColl and lost regularColl; r2 already had familyColl
    }

    [TestMethod]
    public async Task FoodCatalogFamilies_CleanupDuplicates_BulkUpdate_AndShoppingMatcherRollup()
    {
        await RegisterAndAuthenticateAsync(_client, "w2_foods@example.com", "w2foods");

        // Create parent Egg & child Egg Yolk
        var egg = await (
            await _client.PostAsJsonAsync("/api/food-items", new CreateFoodItemRequest("Egg"))
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        Assert.IsNotNull(egg);

        var eggYolk = await (
            await _client.PostAsJsonAsync(
                "/api/food-items",
                new CreateFoodItemRequest("Egg Yolk", ParentFoodItemId: egg.Id)
            )
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        Assert.IsNotNull(eggYolk);
        Assert.AreEqual(egg.Id, eggYolk.ParentFoodItemId);
        Assert.AreEqual("Egg", eggYolk.ParentFoodItemName);

        // Cycle prevention: attempting to make Egg a child of Egg Yolk returns 400 BadRequest
        var cycleResp = await _client.PutAsJsonAsync(
            $"/api/food-items/{egg.Id}",
            new UpdateFoodItemRequest("Egg", ParentFoodItemId: eggYolk.Id)
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, cycleResp.StatusCode);

        // Create recipe using Egg Yolk
        var custard = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Classic Pastry Cream",
                    BaseServings: 4m,
                    Ingredients:
                    [
                        new RecipeIngredientInput(
                            Quantity: 4m,
                            Unit: MeasurementUnit.Whole,
                            FoodItemId: eggYolk.Id,
                            DisplayName: "Egg Yolk"
                        ),
                    ],
                    Steps: [new RecipeStepInput(Instruction: "Whisk egg yolks.")]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(custard);

        // Fridge matcher on-hand Egg matches recipe requiring Egg Yolk
        var matchResp = await _client.PostAsJsonAsync(
            "/api/recipes/match-ingredients",
            new IngredientMatchRequest([egg.Id])
        );
        Assert.AreEqual(HttpStatusCode.OK, matchResp.StatusCode);
        var matchResults = await matchResp.Content.ReadFromJsonAsync<
            List<IngredientMatchResultDto>
        >();
        Assert.IsNotNull(matchResults);
        Assert.AreEqual(1, matchResults.Count);
        Assert.AreEqual(custard.Id, matchResults[0].Recipe.Id);

        // Cookbook foodItemId filter on Egg includes Egg Yolk recipes
        var filteredByParentFood = await _client.GetFromJsonAsync<RecipePagedResultDto>(
            $"/api/recipes?foodItemId={egg.Id}&page=1&pageSize=10"
        );
        Assert.IsNotNull(filteredByParentFood);
        Assert.AreEqual(1, filteredByParentFood.Items.Count);

        // Shopping list adds Pastry Cream -> consolidates under Egg with "Egg Yolk" note
        var lists = await _client.GetFromJsonAsync<List<ShoppingListSummaryDto>>(
            "/api/shopping-lists"
        );
        Assert.IsNotNull(lists);
        var addResp = await _client.PostAsJsonAsync(
            $"/api/shopping-lists/{lists[0].Id}/generate/recipe",
            new AddRecipeToShoppingListRequest(custard.Id)
        );
        Assert.AreEqual(HttpStatusCode.OK, addResp.StatusCode);
        var genResult = await addResp.Content.ReadFromJsonAsync<ShoppingListGenerationResultDto>();
        Assert.IsNotNull(genResult);
        Assert.AreEqual(egg.Id, genResult.ShoppingList.ActiveItems[0].FoodItemId);
        Assert.AreEqual("Egg", genResult.ShoppingList.ActiveItems[0].DisplayName);
        Assert.IsTrue(genResult.ShoppingList.ActiveItems[0].Notes?.Contains("Egg Yolk") ?? false);

        // Create staple-split duplicates + unused orphan for hygiene summary & cleanup
        var butter = await (
            await _client.PostAsJsonAsync(
                "/api/food-items",
                new CreateFoodItemRequest("Butter", IsPantryStaple: true)
            )
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        var unsaltedButter = await (
            await _client.PostAsJsonAsync(
                "/api/food-items",
                new CreateFoodItemRequest("Unsalted Butter", IsPantryStaple: false)
            )
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        var orphan = await (
            await _client.PostAsJsonAsync(
                "/api/food-items",
                new CreateFoodItemRequest("Orphan Truffle Powder")
            )
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        Assert.IsNotNull(butter);
        Assert.IsNotNull(unsaltedButter);
        Assert.IsNotNull(orphan);

        var dupes = await _client.GetFromJsonAsync<List<FoodCatalogDuplicateCandidateDto>>(
            "/api/food-items/duplicates"
        );
        Assert.IsNotNull(dupes);
        Assert.IsTrue(dupes.Any(d => d.IsStapleSplit));

        var hygiene = await _client.GetFromJsonAsync<FoodCatalogHygieneSummaryDto>(
            "/api/food-items/hygiene-summary"
        );
        Assert.IsNotNull(hygiene);
        Assert.IsTrue(hygiene.StapleSplitCount >= 1);
        Assert.IsTrue(hygiene.UnusedOrphanCount >= 1);

        // Bulk update category & staple
        var bulkUpdateResp = await _client.PostAsJsonAsync(
            "/api/food-items/bulk-update",
            new BulkUpdateFoodItemsRequest(
                FoodItemIds: [butter.Id, unsaltedButter.Id],
                Category: FoodCategory.DairyAndEggs,
                IsPantryStaple: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, bulkUpdateResp.StatusCode);

        // Purge unused orphans
        var purgeResp = await _client.PostAsync("/api/food-items/purge-unused", null);
        Assert.AreEqual(HttpStatusCode.OK, purgeResp.StatusCode);
        var purgeResult = await purgeResp.Content.ReadFromJsonAsync<BulkDeleteFoodItemsResultDto>();
        Assert.IsNotNull(purgeResult);
        Assert.IsTrue(purgeResult.DeletedCount >= 1);
    }
}
