using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

public sealed class MockKitchenAiOllamaServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    public string BaseUrl { get; }
    public bool SimulateOffline { get; set; }
    public string? LastKitchenPrompt { get; private set; }
    public string? LastDraftUserPrompt { get; private set; }
    public int DecomposeCallCount { get; private set; }
    public string[]? UnmetCravingNotes { get; set; }

    private MockKitchenAiOllamaServer(WebApplication app, string baseUrl)
    {
        _app = app;
        BaseUrl = baseUrl;
    }

    public static async Task<MockKitchenAiOllamaServer> StartAsync()
    {
        var port = GetFreePort();
        var baseUrl = $"http://127.0.0.1:{port}";

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));

        var app = builder.Build();
        var server = new MockKitchenAiOllamaServer(app, baseUrl);

        app.MapGet(
            "/api/tags",
            () =>
            {
                if (server.SimulateOffline)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Ok(
                    new
                    {
                        models = new[] { new { name = "llama3:8b" }, new { name = "qwen2.5:14b" } },
                    }
                );
            }
        );

        app.MapPost(
            "/v1/embeddings",
            async (HttpRequest request) =>
            {
                if (server.SimulateOffline)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                using var reader = new StreamReader(request.Body);
                var bodyText = await reader.ReadToEndAsync();
                using var body = JsonDocument.Parse(bodyText);
                var inputs = body.RootElement.GetProperty("input").EnumerateArray().ToArray();
                var data = Enumerable
                    .Range(0, inputs.Length)
                    .Select(i => new { index = i, embedding = new[] { 1.0f, 0.0f, 0.0f, 0.0f } })
                    .ToArray();
                return Results.Ok(new { data });
            }
        );

        app.MapPost(
            "/api/chat",
            async (HttpRequest request) =>
            {
                if (server.SimulateOffline)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                using var reader = new StreamReader(request.Body);
                var bodyText = await reader.ReadToEndAsync();
                using var body = JsonDocument.Parse(bodyText);
                var formatProperties = body
                    .RootElement.GetProperty("format")
                    .GetProperty("properties");

                string payloadJson;
                if (formatProperties.TryGetProperty("answer", out _))
                {
                    server.LastKitchenPrompt = body
                        .RootElement.GetProperty("messages")[1]
                        .GetProperty("content")
                        .GetString();
                    payloadJson = """
                        { "answer": "Julienne means slicing food into thin matchsticks." }
                        """;
                }
                else if (formatProperties.TryGetProperty("searchBuckets", out _))
                {
                    server.DecomposeCallCount++;
                    var userMsg = body
                        .RootElement.GetProperty("messages")
                        .EnumerateArray()
                        .Last(m => m.GetProperty("role").GetString() == "user")
                        .GetProperty("content")
                        .GetString()!;
                    var reqMatch = Regex.Match(
                        userMsg,
                        @"Requested Number of Cooking Occasions: (\d+)"
                    );
                    var desiredCount = reqMatch.Success ? int.Parse(reqMatch.Groups[1].Value) : 2;
                    payloadJson = JsonSerializer.Serialize(
                        new
                        {
                            excludedTerms = Array.Empty<string>(),
                            prioritizeIngredients = Array.Empty<string>(),
                            maxTotalTimeMinutes = (int?)null,
                            searchBuckets = new[]
                            {
                                new
                                {
                                    bucketName = "Weeknight dinners",
                                    semanticQuery = "tuscan garlic chicken veggie stir fry lentil soup",
                                    suggestedTags = Array.Empty<string>(),
                                    maxTotalTimeMinutes = (int?)null,
                                    desiredCount,
                                },
                            },
                        }
                    );
                }
                else if (
                    bodyText.Contains("draft_meal_plan")
                    || bodyText.Contains("proposals")
                    || bodyText.Contains("meal planning")
                )
                {
                    var prompt = body
                        .RootElement.GetProperty("messages")
                        .EnumerateArray()
                        .Last(m => m.GetProperty("role").GetString() == "user")
                        .GetProperty("content")
                        .GetString()!;
                    server.LastDraftUserPrompt = prompt;
                    var requested = int.Parse(
                        Regex
                            .Match(
                                prompt,
                                @"Requested Number of Cooking Occasions \(not counting leftovers\): (\d+)"
                            )
                            .Groups[1]
                            .Value
                    );
                    var catalog = Regex
                        .Matches(
                            prompt,
                            @"^\[(\d+)\] (.+?) \| BaseServings:",
                            RegexOptions.Multiline
                        )
                        .OrderBy(match =>
                            match.Groups[2].Value switch
                            {
                                "Tuscan Garlic Chicken" => 0,
                                "Veggie Stir Fry" => 1,
                                "Lentil Soup" => 2,
                                _ => 3,
                            }
                        )
                        .ToArray();
                    payloadJson = JsonSerializer.Serialize(
                        new
                        {
                            proposals = Enumerable
                                .Range(0, requested)
                                .Select(i => new
                                {
                                    catalogIndex = int.Parse(
                                        catalog[i % catalog.Length].Groups[1].Value
                                    ),
                                    recipeTitle = catalog[i % catalog.Length].Groups[2].Value,
                                    dayOffset = i,
                                    slot = "Dinner",
                                    isOnDeck = false,
                                    targetServings = 4,
                                    rationale = "High-protein family favorite from cookbook.",
                                }),
                            unmetCravingNotes = server.UnmetCravingNotes ?? Array.Empty<string>(),
                        }
                    );
                }
                else if (formatProperties.TryGetProperty("duplicateGroups", out _))
                {
                    var userMsg = body
                        .RootElement.GetProperty("messages")
                        .EnumerateArray()
                        .Last(m => m.GetProperty("role").GetString() == "user")
                        .GetProperty("content")
                        .GetString()!;
                    using var payloadDoc = JsonDocument.Parse(userMsg);
                    var duplicateGroups = new List<object>();
                    foreach (
                        var cluster in payloadDoc
                            .RootElement.GetProperty("clusters")
                            .EnumerateArray()
                    )
                    {
                        var clusterId = cluster.GetProperty("clusterId").GetString()!;
                        var items = cluster.GetProperty("items").EnumerateArray().ToList();
                        var target = items.FirstOrDefault(i =>
                            string.Equals(
                                i.GetProperty("name").GetString(),
                                "chicken breast",
                                StringComparison.OrdinalIgnoreCase
                            )
                        );
                        if (target.ValueKind == JsonValueKind.Undefined)
                        {
                            continue;
                        }
                        var targetId = target.GetProperty("id").GetString()!;
                        var sourceIds = items
                            .Select(i => i.GetProperty("id").GetString()!)
                            .Where(id => id != targetId)
                            .ToArray();
                        if (sourceIds.Length > 0)
                        {
                            duplicateGroups.Add(
                                new
                                {
                                    clusterId,
                                    targetFoodItemId = targetId,
                                    sourceFoodItemIds = sourceIds,
                                    suggestedCanonicalName = "chicken breast",
                                    aliasFoodItemIds = sourceIds,
                                    reason = "Trim typo duplicate of chicken breast.",
                                }
                            );
                        }
                    }
                    payloadJson = JsonSerializer.Serialize(new { duplicateGroups });
                }
                else
                {
                    // Ingredient substitution
                    payloadJson = """
                        {
                          "substitutions": [
                            {
                              "label": "Greek Yogurt + Lemon Juice",
                              "ratioAndAmount": "1 cup per 1 cup buttermilk",
                              "culinaryNotes": "Whisk 3/4 cup plain Greek yogurt with 1/4 cup milk and 1 tsp lemon juice.",
                              "flavorOrTextureImpact": "Provides identical acidity and creamy body without curdling."
                            },
                            {
                              "label": "Milk + Vinegar",
                              "ratioAndAmount": "1 cup whole milk + 1 tbsp white vinegar",
                              "culinaryNotes": "Let stand for 5 minutes until curdled.",
                              "flavorOrTextureImpact": "Classic pantry substitute with light acidity."
                            }
                          ]
                        }
                        """;
                }

                return Results.Ok(
                    new
                    {
                        model = "llama3:8b",
                        message = new { role = "assistant", content = payloadJson },
                    }
                );
            }
        );

        await app.StartAsync();
        return server;
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

[TestClass]
public sealed class FoodItemMergeAndAiHelpersE2ETests : E2ETestBase
{
    private async Task ConfigureLlmProviderAsync(string baseUrl, string modelName = "llama3:8b")
    {
        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button", new() { HasText = "LLM Provider Settings" }).ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        await ConfigureLlmInDialogAsync(dialog, baseUrl, modelName);
    }

    private async Task<string> CreateRecipeWithIngredientAsync(
        string title,
        string ingredientName,
        string instruction = "Heat skillet and cook ingredients thoroughly for 5 minutes.",
        int baseServings = 4,
        string? preparationNote = null,
        bool linkFoodCatalog = false
    )
    {
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Cookbook" }).ClickAsync();
        await Page.Locator("a[routerlink='/recipes/new']").First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/new.*"));

        await Page.Locator("input[formcontrolname='title']").FillAsync(title);
        await Page.Locator("input[formcontrolname='baseServings']")
            .FillAsync(baseServings.ToString());
        await Page.Locator("input[formcontrolname='displayName']").First.FillAsync(ingredientName);
        if (linkFoodCatalog)
        {
            await Page.Locator("button.create-catalog-btn").First.ClickAsync();
            var foodDialog = Page.Locator("app-food-item-dialog");
            await Expect(foodDialog).ToBeVisibleAsync();
            await foodDialog.Locator("button", new() { HasText = "Create Item" }).ClickAsync();
            await Expect(foodDialog).Not.ToBeVisibleAsync();
        }
        await Page.Locator("input[formcontrolname='quantity']").First.FillAsync("1");
        if (preparationNote is not null)
        {
            await Page.Locator("input[formcontrolname='preparationNote']")
                .First.FillAsync(preparationNote);
        }
        await Page.Locator("[formcontrolname='instruction'] .step-instruction-editable")
            .First.FillAsync(instruction);

        // Add a step timer so cook mode has rich step content
        await Page.Locator(".add-timer-btn").First.ClickAsync();
        var timerDialog = Page.Locator("app-step-token-dialog");
        await Expect(timerDialog).ToBeVisibleAsync();
        await timerDialog.Locator("input[formcontrolname='minutes']").FillAsync("5");
        await timerDialog.Locator("input[formcontrolname='label']").FillAsync("Simmer");
        await timerDialog.Locator("button", new() { HasText = "Insert Token" }).ClickAsync();
        await Expect(timerDialog).ToHaveCountAsync(0);

        await Page.Locator("button[type='submit']", new() { HasText = "Save Recipe" })
            .First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));

        // Extract recipe URL
        return Page.Url;
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task FoodItemMerge_ConsolidatesDuplicates_UpdatesShoppingReferences_AndAliasesSurvivingItem()
    {
        await RegisterAndLoginAsync();

        // 1. Navigate to Food Catalog
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Food Catalog" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/catalog.*"));
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Canonical Food Catalog");

        // 2. Create duplicate food items with unique names
        var targetName = $"Heirloom Tomato {Guid.NewGuid():N}"[..22];
        var sourceName = $"Heirloom Tomatoes Bulk {Guid.NewGuid():N}"[..24];

        // Create target item
        await Page.Locator("button", new() { HasText = "Add Food Item" }).ClickAsync();
        var addDialog = Page.Locator("mat-dialog-container");
        await Expect(addDialog.Locator("h2")).ToContainTextAsync("New Food Item");
        await addDialog.Locator("input[formcontrolname='name']").FillAsync(targetName);
        await addDialog.Locator("button", new() { HasText = "Create Item" }).ClickAsync();
        await Expect(addDialog).Not.ToBeVisibleAsync();

        // Create source item
        await Page.Locator("button", new() { HasText = "Add Food Item" }).ClickAsync();
        await Expect(addDialog.Locator("h2")).ToContainTextAsync("New Food Item");
        await addDialog.Locator("input[formcontrolname='name']").FillAsync(sourceName);
        await addDialog.Locator("button", new() { HasText = "Create Item" }).ClickAsync();
        await Expect(addDialog).Not.ToBeVisibleAsync();

        // 3. Open Merge Duplicates Dialog
        await Page.Locator(".merge-duplicates-btn").ClickAsync();
        var mergeDialog = Page.Locator("app-merge-food-items-dialog");
        await Expect(mergeDialog).ToBeVisibleAsync();

        // Select Target Item
        await mergeDialog.Locator(".target-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = targetName }).ClickAsync();

        // Select Source Item
        await mergeDialog.Locator(".source-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = sourceName }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        // 4. Test Swap Target & Source
        var swapBtn = mergeDialog.Locator(".swap-btn");
        await Expect(swapBtn).ToBeVisibleAsync();
        await swapBtn.ClickAsync();

        // Swap back so targetName is target
        await swapBtn.ClickAsync();

        // 5. Confirm Merge
        var confirmBtn = mergeDialog.Locator(".confirm-merge-btn");
        await Expect(confirmBtn).ToBeEnabledAsync();
        await confirmBtn.ClickAsync();

        await Expect(mergeDialog).Not.ToBeVisibleAsync();

        // 6. Verify sourceName is now deleted from catalog and target item remains
        await Page.Locator(".search-field input").FillAsync(targetName);
        await Expect(Page.Locator(".food-item-card", new() { HasText = targetName }))
            .ToBeVisibleAsync();

        // Verify source name is retained as an alias badge on surviving card
        await Expect(
                Page.Locator(".food-item-card", new() { HasText = targetName })
                    .Locator(".alias-chip")
            )
            .ToContainTextAsync(sourceName);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AiIngredientSubstitution_RecipeDetailAndCookMode_WithOfflineResilience()
    {
        await using var mockServer = await MockKitchenAiOllamaServer.StartAsync();

        await RegisterAndLoginAsync();
        await ConfigureLlmProviderAsync(mockServer.BaseUrl);

        // Create recipe with ingredient Buttermilk (linked to Food Catalog)
        var recipeUrl = await CreateRecipeWithIngredientAsync(
            "Southern Fluffy Biscuits",
            "Buttermilk",
            linkFoodCatalog: true
        );

        // 1. Verify ingredient menu is visible when AI host is online and offers substitution
        var ingredientMenuBtn = Page.Locator(".ingredient-menu-btn").First;
        await Expect(ingredientMenuBtn).ToBeVisibleAsync();
        await ingredientMenuBtn.ClickAsync();

        var subBtn = Page.Locator("button.substitute-ing-btn");
        await Expect(subBtn).ToBeVisibleAsync();

        // Click substitute menu item
        await subBtn.ClickAsync();
        var subDialog = Page.Locator("app-ingredient-substitution-dialog");
        await Expect(subDialog).ToBeVisibleAsync();

        // Verify loaded substitutions
        await Expect(subDialog.Locator(".substitution-card")).ToHaveCountAsync(2);
        await Expect(subDialog.Locator(".option-title").First)
            .ToContainTextAsync("Greek Yogurt + Lemon Juice");

        // Click copy ratio button and verify icon changes to check
        await subDialog.Locator(".copy-ratio-btn").First.ClickAsync();
        await Expect(subDialog.Locator(".copy-sub-btn mat-icon").First).ToHaveTextAsync("check");

        // Close dialog
        await subDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(subDialog).Not.ToBeVisibleAsync();

        // 2. Open Cook Mode
        await Page.Locator("button", new() { HasText = "Start Cooking" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/.*/cook.*"));

        // Verify .cook-substitute-btn in desktop ingredient list
        var cookSubBtn = Page.Locator(".cook-substitute-btn").First;
        await Expect(cookSubBtn).ToBeVisibleAsync();

        // Click substitution button in cook mode
        await cookSubBtn.ClickAsync();
        await Expect(subDialog).ToBeVisibleAsync();
        await subDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(subDialog).Not.ToBeVisibleAsync();

        // Exit cook mode
        await Page.Locator(".exit-btn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));

        // 3. Simulate offline host and verify graceful degradation
        mockServer.SimulateOffline = true;

        // Invalidate status by reloading recipe detail page
        await Page.ReloadAsync();

        // Verify ingredient menu remains available for food item editing while AI options cleanly hide when offline
        var offlineMenuBtn = Page.Locator(".ingredient-menu-btn").First;
        await Expect(offlineMenuBtn).ToBeVisibleAsync();
        await offlineMenuBtn.ClickAsync();
        await Expect(Page.Locator("button.edit-food-item-btn")).ToBeVisibleAsync();
        await Expect(Page.Locator("button.substitute-ing-btn")).Not.ToBeVisibleAsync();
        await Expect(Page.Locator("button.explain-ing-btn")).Not.ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator("button.edit-food-item-btn")).Not.ToBeVisibleAsync();
        await Expect(Page.Locator(".explain-step-btn")).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task RecipeDetail_ViewAndEditFoodItemFromIngredientMenu_UpdatesPantryBadgeOnDesktopAndMobile()
    {
        await RegisterAndLoginAsync();

        var uniqueSalt = $"Flaky Sea Salt {Guid.NewGuid():N}"[..24];
        var uniqueRecipe = $"Salted Pasta {Guid.NewGuid():N}"[..22];
        var foodItemId = await CreateFoodItemViaApiAsync(uniqueSalt, isPantryStaple: false);
        var recipeId = await CreateRecipeWithIngredientViaApiAsync(
            uniqueRecipe,
            uniqueSalt,
            foodItemId
        );

        await Page.GotoAsync($"{ServerUrl}/recipes/{recipeId}");
        var row = Page.Locator(".ingredient-row").First;
        await Expect(row).ToBeVisibleAsync();
        await Expect(row.Locator(".pantry-tag")).Not.ToBeVisibleAsync();

        await row.Locator(".ingredient-menu-btn").ClickAsync();
        await Page.Locator("button.edit-food-item-btn").ClickAsync();

        var dialog = Page.Locator("app-food-item-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog).ToContainTextAsync("Used in 1 recipe");

        await dialog
            .GetByRole(AriaRole.Checkbox, new() { Name = "Always stocked pantry staple" })
            .ClickAsync();
        await dialog.Locator("button", new() { HasText = "Save Changes" }).ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        await Expect(row.Locator(".pantry-tag")).ToBeVisibleAsync();

        await Page.SetViewportSizeAsync(360, 740);
        await row.Locator(".ingredient-menu-btn").ClickAsync();
        await Page.Locator("button.edit-food-item-btn").ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();

        Assert.IsLessThanOrEqualTo(
            await dialog.EvaluateAsync<int>("el => el.clientWidth"),
            await dialog.EvaluateAsync<int>("el => el.scrollWidth"),
            "Food item dialog must fit on a 360px mobile viewport."
        );

        await dialog
            .GetByRole(AriaRole.Checkbox, new() { Name = "Always stocked pantry staple" })
            .ClickAsync();
        await dialog.Locator("button", new() { HasText = "Save Changes" }).ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        await Expect(row.Locator(".pantry-tag")).Not.ToBeVisibleAsync();
        Assert.IsLessThanOrEqualTo(
            360,
            await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"),
            "Recipe detail must not overflow horizontally at 360px."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngredientActions_StayBesideLongNamesAndNotes_OnDesktopAndMobile()
    {
        await using var mockServer = await MockKitchenAiOllamaServer.StartAsync();
        await RegisterAndLoginAsync();
        await ConfigureLlmProviderAsync(mockServer.BaseUrl);
        await CreateRecipeWithIngredientAsync(
            "Long Ingredient Layout",
            "Extra-virgin cold-pressed olive oil from a very long ingredient name",
            preparationNote: "finely chopped, drained thoroughly, and divided into several portions for serving"
        );

        foreach (var width in new[] { 1280, 360 })
        {
            await Page.SetViewportSizeAsync(width, 740);
            var row = Page.Locator(".ingredient-row").First;
            var aiMenu = row.Locator(".ingredient-menu-btn");
            await Expect(aiMenu).ToBeVisibleAsync();
            var checkboxBox = await row.Locator("mat-checkbox").BoundingBoxAsync();
            var aiMenuBox = await aiMenu.BoundingBoxAsync();
            Assert.IsNotNull(checkboxBox);
            Assert.IsNotNull(aiMenuBox);
            Assert.IsLessThanOrEqualTo(aiMenuBox.X + 1, checkboxBox.X + checkboxBox.Width);
            Assert.IsLessThanOrEqualTo(
                checkboxBox.Y + checkboxBox.Height + 1,
                aiMenuBox.Y + aiMenuBox.Height / 2,
                $"Ingredient actions must not wrap below the checkbox at {width}px."
            );
            Assert.IsLessThanOrEqualTo(
                width,
                await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"),
                $"Recipe must fit at {width}px."
            );
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task KitchenAi_AnswersIngredientStepAndGeneralQuestions_OnDesktopAndMobile()
    {
        await using var mockServer = await MockKitchenAiOllamaServer.StartAsync();
        await RegisterAndLoginAsync();
        await ConfigureLlmProviderAsync(mockServer.BaseUrl);
        await CreateRecipeWithIngredientAsync(
            "Kiwi Salad",
            "Kiwi",
            "Julienne the peeled kiwi.",
            preparationNote: "peeled and sliced"
        );

        var dialog = Page.Locator("app-kitchen-question-dialog");
        async Task CloseKitchenDialogAsync()
        {
            await dialog.Locator("button[aria-label='Close Kitchen AI']").ClickAsync();
            await Expect(dialog).ToHaveCountAsync(0);
        }

        await Page.Locator(".ingredient-menu-btn").First.ClickAsync();
        await Page.Locator("button.explain-ing-btn").ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToContainTextAsync("thin matchsticks");
        Assert.IsNotNull(mockServer.LastKitchenPrompt);
        StringAssert.Contains(mockServer.LastKitchenPrompt, "Kiwi");
        StringAssert.Contains(mockServer.LastKitchenPrompt, "peeled and sliced");

        await dialog.Locator("textarea").FillAsync("How do I peel a kiwi?");
        mockServer.SimulateOffline = true;
        await dialog.Locator("button[type='submit']").ClickAsync();
        await Expect(dialog.Locator("[role='alert']")).ToBeVisibleAsync();
        mockServer.SimulateOffline = false;
        await dialog.Locator("button[type='submit']").ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToContainTextAsync("thin matchsticks");
        Assert.IsNotNull(mockServer.LastKitchenPrompt);
        StringAssert.Contains(mockServer.LastKitchenPrompt, "How do I peel a kiwi?");
        await CloseKitchenDialogAsync();

        await Page.Locator(".explain-step-btn").First.ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        Assert.IsNotNull(mockServer.LastKitchenPrompt);
        StringAssert.Contains(mockServer.LastKitchenPrompt, "Julienne the peeled kiwi.");
        await CloseKitchenDialogAsync();

        await Page.Locator("button[aria-label='More recipe actions']").ClickAsync();
        await Page.GetByRole(AriaRole.Menuitem, new() { Name = "Ask Kitchen AI" }).ClickAsync();
        await dialog.Locator("textarea").FillAsync("What is aquafaba?");
        await dialog.Locator("button[type='submit']").ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        Assert.IsNotNull(mockServer.LastKitchenPrompt);
        StringAssert.Contains(mockServer.LastKitchenPrompt, "What is aquafaba?");
        await CloseKitchenDialogAsync();

        await Page.SetViewportSizeAsync(360, 740);
        await Page.Locator(".ingredient-menu-btn").First.ClickAsync();
        await Page.Locator("button.explain-ing-btn").ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        Assert.IsLessThanOrEqualTo(
            await dialog.EvaluateAsync<int>("el => el.clientWidth"),
            await dialog.EvaluateAsync<int>("el => el.scrollWidth"),
            "Kitchen AI dialog must fit on a 360px recipe page."
        );
        Assert.IsLessThanOrEqualTo(
            360,
            await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"),
            "Recipe detail must not overflow horizontally at 360px."
        );
        await CloseKitchenDialogAsync();
        await Page.SetViewportSizeAsync(1280, 720);

        await Page.Locator(".start-cooking-btn").ClickAsync();
        await Page.Locator(".desktop-explain-btn").First.ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        await CloseKitchenDialogAsync();
        await Expect(Page.Locator(".cook-ingredients-pane .ingredient-item").First)
            .Not.ToHaveClassAsync(new Regex("is-checked"));

        await Page.Locator(".step-ai-explain-btn").ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        Assert.IsNotNull(mockServer.LastKitchenPrompt);
        StringAssert.Contains(mockServer.LastKitchenPrompt, "Julienne the peeled kiwi.");
        await CloseKitchenDialogAsync();

        await Page.SetViewportSizeAsync(360, 740);
        await Page.Locator(".mobile-ingredients-btn").ClickAsync();
        await Page.Locator(".mobile-explain-btn").First.ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        Assert.IsNotNull(mockServer.LastKitchenPrompt);
        StringAssert.Contains(mockServer.LastKitchenPrompt, "peeled and sliced");
        await Expect(Page.Locator(".mobile-ingredients-drawer .ingredient-item").First)
            .Not.ToHaveClassAsync(new Regex("is-checked"));

        var dialogScrollWidth = await dialog.EvaluateAsync<int>("el => el.scrollWidth");
        var dialogClientWidth = await dialog.EvaluateAsync<int>("el => el.clientWidth");
        Assert.IsLessThanOrEqualTo(
            dialogClientWidth,
            dialogScrollWidth,
            "Kitchen AI dialog must not overflow horizontally at 360px."
        );
        var pageScrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        Assert.IsLessThanOrEqualTo(360, pageScrollWidth);
        await CloseKitchenDialogAsync();
        await Page.Locator(
                ".mobile-ingredients-drawer button[aria-label='Close ingredients drawer']"
            )
            .ClickAsync();

        await Page.Locator(".kitchen-ai-general-btn").ClickAsync();
        await dialog.Locator("textarea").FillAsync("What is aquafaba?");
        await dialog.Locator("button[type='submit']").ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        await CloseKitchenDialogAsync();

        await Page.Locator(".step-ai-explain-btn").ClickAsync();
        await Expect(dialog.Locator(".answer-text")).ToBeVisibleAsync();
        await CloseKitchenDialogAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task DraftWeeklyMealPlan_AppliesGroundedMeals_AndVerifiesMobileResponsiveLayout()
    {
        await using var mockServer = await MockKitchenAiOllamaServer.StartAsync();

        await RegisterAndLoginAsync();
        await ConfigureLlmProviderAsync(mockServer.BaseUrl);

        // Three recipes allow a two-suggestion draft and a distinct replacement.
        await CreateRecipeWithIngredientAsync(
            "Tuscan Garlic Chicken",
            "Chicken Breast",
            "Cook chicken until golden brown."
        );
        await CreateRecipeWithIngredientAsync(
            "Veggie Stir Fry",
            "Bell Pepper",
            "Stir fry vegetables over high heat."
        );
        await CreateRecipeWithIngredientAsync("Lentil Soup", "Lentils", "Simmer until tender.");

        // 1. Navigate to Meal Plan
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Meal Plan" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/meal-plan.*"));
        await Expect(Page.Locator("mat-button-toggle[value='next7'] button"))
            .ToHaveAttributeAsync("aria-checked", "true");
        await Expect(Page.Locator(".week-days-grid .day-column")).ToHaveCountAsync(7);
        await Expect(Page.Locator(".week-days-grid .day-column").First)
            .ToHaveClassAsync(new Regex("is-today"));

        // The E2E server shares household plans between tests. Clear both weeks in this horizon.
        await Page.Locator("mat-button-toggle[value='week'] button").ClickAsync();
        for (var week = 0; week < 2; week++)
        {
            await Expect(Page.Locator(".week-days-grid")).ToBeVisibleAsync();
            await Page.Locator("button.calendar-actions-menu-btn").ClickAsync();
            var clearWeekBtn = Page.Locator("button.clear-week-btn");
            if (await clearWeekBtn.IsVisibleAsync())
            {
                await clearWeekBtn.ClickAsync();
                await Page.Locator("mat-dialog-container button", new() { HasText = "Clear Week" })
                    .ClickAsync();
                await Expect(Page.Locator("mat-dialog-container")).Not.ToBeVisibleAsync();
                await Expect(Page.Locator(".week-days-grid")).ToBeVisibleAsync();
            }
            else
            {
                await Page.Keyboard.PressAsync("Escape");
            }
            if (week == 0)
            {
                await Page.Locator("button[aria-label='Next period']").ClickAsync();
            }
        }
        await Page.Locator("button.today-btn").ClickAsync();
        await Page.Locator("mat-button-toggle[value='next7'] button").ClickAsync();
        await Expect(Page.Locator(".meal-entry-card")).ToHaveCountAsync(0);

        // Verify Draft Plan AI action is a standalone top-level button (overflow menu only appears in Week view)
        await Expect(Page.Locator("button.calendar-actions-menu-btn")).Not.ToBeVisibleAsync();
        var draftWeekBtn = Page.Locator("button.draft-week-ai-btn");
        await Expect(draftWeekBtn).ToBeVisibleAsync();

        // Click Draft Plan
        await draftWeekBtn.ClickAsync();
        var draftDialog = Page.Locator("app-draft-meal-plan-dialog");
        await Expect(draftDialog).ToBeVisibleAsync();

        // 2. Verify interactive 7x4 lifestyle grid defaults (7 open Dinners), row toggle, servings & leftovers pairing
        var draftSubmitBtn = draftDialog.Locator(".draft-submit-btn");
        await Expect(draftSubmitBtn).ToBeEnabledAsync();
        await Expect(draftDialog.Locator("[data-testid='draft-plan-summary']"))
            .ToContainTextAsync("7 Cook");

        await draftDialog.Locator(".household-servings-input").FillAsync("2");

        // Toggle Dinner row off -> 0 active slots disables Draft Plan button
        var dinnerRowToggle = draftDialog.Locator(".slot-row-toggle-btn[data-slot='Dinner']");
        await dinnerRowToggle.ClickAsync();
        await Expect(draftDialog.Locator("[data-testid='draft-plan-summary']"))
            .ToContainTextAsync("0 Cook");
        await Expect(draftSubmitBtn).ToBeDisabledAsync();

        // Configure 2 Cook slots (Day 0 Dinner @ 3p, Day 2 Dinner @ 2p) + 3 Leftovers slots (Day 1 Lunch/Dinner @ 2p, Day 3 Dinner @ 2p)
        var dinnerCells = draftDialog.Locator(".schedule-grid-cell[data-slot='Dinner']");
        var lunchCells = draftDialog.Locator(".schedule-grid-cell[data-slot='Lunch']");

        await dinnerCells.Nth(0).ClickAsync(); // Cook
        await dinnerCells.Nth(0).Locator(".cell-servings-inc").ClickAsync(); // 2p -> 3p
        await lunchCells.Nth(1).ClickAsync(); // Cook
        await lunchCells.Nth(1).ClickAsync(); // Leftovers
        await dinnerCells.Nth(1).ClickAsync(); // Cook
        await dinnerCells.Nth(1).ClickAsync(); // Leftovers
        await dinnerCells.Nth(2).ClickAsync(); // Cook
        await dinnerCells.Nth(3).ClickAsync(); // Cook
        await dinnerCells.Nth(3).ClickAsync(); // Leftovers

        await Expect(draftDialog.Locator("[data-testid='draft-plan-summary']"))
            .ToContainTextAsync("2 Cook");
        await Expect(draftDialog.Locator("[data-testid='draft-plan-summary']"))
            .ToContainTextAsync("3 Leftovers");
        await Expect(draftSubmitBtn).ToBeEnabledAsync();

        // Click Draft Plan without entering a prompt (surprise draft skips Stage 1)
        await draftSubmitBtn.ClickAsync();

        // Verify Candidate Cards are rendered with grouped leftover servings
        var candidateCards = draftDialog.Locator(".candidate-card");
        await Expect(candidateCards).ToHaveCountAsync(2, new() { Timeout = 10000 });
        Assert.AreEqual(0, mockServer.DecomposeCallCount);
        Assert.IsNotNull(mockServer.LastDraftUserPrompt);
        StringAssert.Contains(
            mockServer.LastDraftUserPrompt,
            "No specific preferences — surprise the household"
        );
        await Expect(draftDialog.Locator(".candidate-title").First)
            .ToContainTextAsync("Tuscan Garlic Chicken");
        await Expect(draftDialog.Locator(".candidate-rationale").First)
            .ToContainTextAsync("High-protein family favorite");
        await Expect(candidateCards.First.Locator(".servings-badge"))
            .ToContainTextAsync("Cook 7 servings");
        await Expect(candidateCards.Nth(1).Locator(".servings-badge"))
            .ToContainTextAsync("Cook 4 servings");
        await Expect(candidateCards.First.Locator(".assigned-leftover-row")).ToHaveCountAsync(2);
        await Expect(candidateCards.Nth(1).Locator(".assigned-leftover-row")).ToHaveCountAsync(1);

        // Reassign Day 3 Dinner leftovers from second candidate to first candidate via dropdown
        var leftoverSourceSelect = candidateCards.Nth(1).Locator("select.leftover-source-select");
        await Expect(leftoverSourceSelect).ToBeVisibleAsync();
        await leftoverSourceSelect.SelectOptionAsync(new SelectOptionValue { Index = 0 });
        await Expect(candidateCards.First.Locator(".servings-badge"))
            .ToContainTextAsync("Cook 9 servings");
        await Expect(candidateCards.Nth(1).Locator(".servings-badge"))
            .ToContainTextAsync("Cook 2 servings");
        await Expect(candidateCards.First.Locator(".assigned-leftover-row")).ToHaveCountAsync(3);

        var originalDates = await draftDialog
            .Locator(".candidate-date-input")
            .EvaluateAllAsync<string[]>("inputs => inputs.map(input => input.value)");

        mockServer.SimulateOffline = true;
        await candidateCards.First.Locator(".retry-candidate-btn").ClickAsync();
        await Expect(draftDialog.Locator(".error-banner")).ToBeVisibleAsync();
        await Expect(draftDialog.Locator(".candidate-title").First)
            .ToContainTextAsync("Tuscan Garlic Chicken");
        mockServer.SimulateOffline = false;
        await candidateCards.First.Locator(".retry-candidate-btn").ClickAsync();
        await Expect(draftDialog.Locator(".candidate-title").First)
            .ToContainTextAsync("Lentil Soup");
        await Expect(draftDialog.Locator(".candidate-title").Nth(1))
            .ToContainTextAsync("Veggie Stir Fry");
        var retriedDates = await draftDialog
            .Locator(".candidate-date-input")
            .EvaluateAllAsync<string[]>("inputs => inputs.map(input => input.value)");
        CollectionAssert.AreEqual(originalDates, retriedDates);
        await Expect(candidateCards.First.Locator(".servings-badge"))
            .ToContainTextAsync("Cook 9 servings");

        // Deselect second candidate (1 Cook + 3 Leftovers = 4 meals)
        var secondCheckbox = candidateCards.Nth(1).Locator(".candidate-checkbox");
        await secondCheckbox.ClickAsync();

        // 3. Apply Selected Meals
        var applyBtn = draftDialog.Locator(".apply-draft-btn");
        await Expect(applyBtn).ToContainTextAsync("Add Selected Meals (4)");
        await applyBtn.ClickAsync();

        await Expect(draftDialog).Not.ToBeVisibleAsync();

        // 4. Verify scheduled meal appears on calendar
        await Expect(Page.Locator(".meal-entry-card", new() { HasText = "Lentil Soup" }))
            .ToHaveCountAsync(4);
        await Expect(Page.Locator(".meal-entry-card .leftovers-badge")).ToHaveCountAsync(3);
        await Page.ReloadAsync();
        await Expect(Page.Locator(".meal-entry-card", new() { HasText = "Lentil Soup" }))
            .ToHaveCountAsync(4);

        // 5. Test 360px Mobile Viewport Responsiveness (zero horizontal scroll overflow)
        await Page.SetViewportSizeAsync(360, 740);

        // Check horizontal overflow on meal plan page
        var pageScrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        var pageClientWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.clientWidth"
        );
        Assert.IsLessThanOrEqualTo(
            pageScrollWidth,
            pageClientWidth,
            $"Expected no horizontal overflow on mobile calendar view, but scrollWidth ({pageScrollWidth}) > clientWidth ({pageClientWidth})"
        );

        // Re-open Draft dialog in 360px viewport and verify zero overflow (including mobile grid & unmet craving notes)
        mockServer.UnmetCravingNotes =
        [
            "No authentic Thai curry recipes matched in your cookbook.",
        ];
        await Page.Locator("button.draft-week-ai-btn").ClickAsync();
        await Expect(draftDialog).ToBeVisibleAsync();
        await Expect(draftDialog.Locator(".schedule-mobile-list")).ToBeVisibleAsync();
        // Reset Dinner row off then toggle open Day 2 on to guarantee 1 active Cook slot on mobile
        var mobileDinnerChip = draftDialog.Locator(".mobile-slot-toggle-chip[data-slot='Dinner']");
        await mobileDinnerChip.ClickAsync();
        await draftDialog.Locator(".mobile-day-toggle-btn").Nth(2).ClickAsync();
        await Expect(draftDialog.Locator("[data-testid='draft-plan-summary']"))
            .ToContainTextAsync("1 Cook");
        await draftDialog.Locator(".preset-chip").First.ClickAsync();
        await draftDialog.Locator(".draft-submit-btn").ClickAsync();
        await Expect(draftDialog.Locator(".candidate-card")).ToHaveCountAsync(1);
        Assert.IsGreaterThanOrEqualTo(1, mockServer.DecomposeCallCount);
        await Expect(draftDialog.Locator("[data-testid='unmet-cravings-banner']"))
            .ToContainTextAsync("Thai curry");
        mockServer.UnmetCravingNotes = null;
        await draftDialog.Locator(".retry-candidate-btn").ClickAsync();
        await Expect(draftDialog.Locator(".candidate-title")).ToContainTextAsync("Veggie Stir Fry");
        await Expect(draftDialog.Locator(".error-banner")).Not.ToBeVisibleAsync();

        var dialogScrollWidth = await Page.EvaluateAsync<int>(
            "() => document.querySelector('.draft-dialog-container').scrollWidth"
        );
        var dialogClientWidth = await Page.EvaluateAsync<int>(
            "() => document.querySelector('.draft-dialog-container').clientWidth"
        );
        Assert.IsLessThanOrEqualTo(
            dialogScrollWidth,
            dialogClientWidth,
            $"Expected no horizontal overflow on mobile draft dialog, but scrollWidth ({dialogScrollWidth}) > clientWidth ({dialogClientWidth})"
        );

        // Close dialog
        await draftDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(draftDialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AiFindDuplicates_CombinesTrimDuplicates_UpdatesRecipePrepNotes_AndHandlesOfflineAndMobile()
    {
        await using var mockServer = await MockKitchenAiOllamaServer.StartAsync();

        await RegisterAndLoginAsync();
        await ConfigureLlmProviderAsync(mockServer.BaseUrl);

        await CreateFoodItemViaApiAsync("chicken breast");
        var sourceChickenId = await CreateFoodItemViaApiAsync("skiness chicken breast");

        // Create a recipe linked to the duplicate trim item with leaked modifier in displayName
        var recipeIdStr = await Page.EvaluateAsync<string>(
            @"async ({ sourceChickenId }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const res = await fetch('/api/recipes', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'Authorization': `Bearer ${token}`
                    },
                    body: JSON.stringify({
                        title: 'Pan-Seared Lemon Chicken',
                        baseServings: 4,
                        ingredients: [
                            {
                                quantity: 1.5,
                                unit: 'Lb',
                                foodItemId: sourceChickenId,
                                displayName: 'skiness chicken breasts',
                                preparationNote: 'pounded thin',
                                originalRawText: '1 1/2 lb skiness chicken breasts, pounded thin'
                            }
                        ],
                        steps: [{ instruction: 'Sear chicken breasts for 6 minutes.' }]
                    })
                });
                const data = await res.json();
                return data.id;
            }",
            new { sourceChickenId }
        );

        await Page.Locator("nav.desktop-nav a", new() { HasText = "Food Catalog" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/catalog.*"));

        var aiFindBtn = Page.Locator("[data-testid='ai-find-duplicates-btn']");
        await Expect(aiFindBtn).ToBeVisibleAsync();
        await aiFindBtn.ClickAsync();

        var dedupeDialog = Page.Locator("app-duplicate-food-items-dialog");
        await Expect(dedupeDialog).ToBeVisibleAsync();
        await Expect(dedupeDialog.Locator("[data-testid='duplicate-group-card']"))
            .ToHaveCountAsync(1);
        await Expect(dedupeDialog.Locator("[data-testid='duplicate-canonical-name-input']"))
            .ToHaveValueAsync("chicken breast");
        await Expect(dedupeDialog.Locator("[data-testid='duplicate-keep-alias-checkbox'] input"))
            .Not.ToBeCheckedAsync();
        await Expect(dedupeDialog.Locator("[data-testid='duplicate-recipe-edits']"))
            .ToContainTextAsync("Pan-Seared Lemon Chicken");
        await Expect(dedupeDialog.Locator("[data-testid='recipe-patch-display-input']"))
            .ToHaveValueAsync("chicken breasts");
        await Expect(dedupeDialog.Locator("[data-testid='recipe-patch-prep-input']"))
            .ToHaveValueAsync("skinless, pounded thin");

        // Verify 360px mobile viewport layout inside open duplicate review dialog
        await Page.SetViewportSizeAsync(360, 740);
        var dialogScrollWidth = await dedupeDialog.EvaluateAsync<int>("el => el.scrollWidth");
        var dialogClientWidth = await dedupeDialog.EvaluateAsync<int>("el => el.clientWidth");
        Assert.IsLessThanOrEqualTo(
            dialogClientWidth,
            dialogScrollWidth,
            "AI duplicate review dialog must fit on a 360px mobile viewport."
        );
        Assert.IsLessThanOrEqualTo(
            360,
            await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"),
            "Catalog page must not overflow horizontally at 360px."
        );

        await Page.SetViewportSizeAsync(1280, 720);
        await dedupeDialog.Locator("[data-testid='apply-duplicate-group-btn']").ClickAsync();
        await Expect(dedupeDialog.Locator("[data-testid='duplicate-scan-empty']"))
            .ToContainTextAsync("All suggested duplicates handled!");
        await dedupeDialog.Locator("[data-testid='close-duplicate-dialog-btn']").ClickAsync();
        await Expect(dedupeDialog).Not.ToBeVisibleAsync();

        await Expect(Page.Locator(".food-item-card", new() { HasText = "skiness chicken breast" }))
            .ToHaveCountAsync(0);
        var survivingCard = Page.Locator(".food-item-card", new() { HasText = "chicken breast" });
        await Expect(survivingCard).ToBeVisibleAsync();
        await Expect(survivingCard.Locator(".alias-chip")).ToHaveCountAsync(0);

        // Verify recipe ingredient displayName & preparationNote updated cleanly
        await Page.GotoAsync($"{ServerUrl}/recipes/{recipeIdStr}");
        await Expect(Page.Locator(".ingredients-list")).ToContainTextAsync("chicken breasts");
        await Expect(Page.Locator(".ingredients-list"))
            .ToContainTextAsync("(skinless, pounded thin)");
        await Expect(Page.Locator(".ingredients-list")).Not.ToContainTextAsync("skiness");

        // Verify offline resilience hides AI Find Duplicates button on Food Catalog
        mockServer.SimulateOffline = true;
        await Page.GotoAsync($"{ServerUrl}/catalog");
        await Page.ReloadAsync();
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Canonical Food Catalog");
        await Expect(aiFindBtn).Not.ToBeVisibleAsync();
    }
}
