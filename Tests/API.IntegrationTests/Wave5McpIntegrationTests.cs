using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.FoodCatalog;
using App.Core.Recipes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class Wave5McpIntegrationTests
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

    private async Task<(
        AuthResponse Auth,
        CreatedPersonalAccessTokenDto Pat
    )> SetupAuthenticatedPatAsync(string email, string username)
    {
        var reg = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, reg.StatusCode);
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );

        var patResp = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Wave 5 MCP Test", null)
        );
        Assert.AreEqual(HttpStatusCode.Created, patResp.StatusCode);
        var pat = (await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>())!;
        return (auth, pat);
    }

    private McpClient CreateMcpClientAsync(string patToken)
    {
        var testClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(testClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {patToken}",
                },
            },
            httpClient: testClient,
            ownsHttpClient: false
        );
        return McpClient.CreateAsync(transport).GetAwaiter().GetResult();
    }

    [TestMethod]
    public async Task McpResources_Prompts_AndAll7NewTools_WorkEndToEnd()
    {
        var (_, pat) = await SetupAuthenticatedPatAsync("w5_mcp@example.com", "w5mcp");

        // Seed a recipe, food items (duplicate pair + pantry staple)
        var recipeResp = await _client.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(
                Title: "Garlic Lemon Chicken",
                BaseServings: 4m,
                Ingredients:
                [
                    new RecipeIngredientInput(
                        DisplayName: "Chicken Thighs",
                        Quantity: 2m,
                        Unit: MeasurementUnit.Lb
                    ),
                    new RecipeIngredientInput(
                        DisplayName: "Garlic",
                        Quantity: 4m,
                        Unit: MeasurementUnit.Clove
                    ),
                ],
                Steps: [new RecipeStepInput(Instruction: "Roast chicken with garlic and lemon.")]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, recipeResp.StatusCode);
        var recipe = (await recipeResp.Content.ReadFromJsonAsync<RecipeDetailDto>())!;

        await _client.PostAsJsonAsync(
            "/api/food-items",
            new CreateFoodItemRequest("Olive Oil", IsPantryStaple: true)
        );
        await _client.PostAsJsonAsync(
            "/api/food-items",
            new CreateFoodItemRequest("Green Onion", IsPantryStaple: false)
        );
        await _client.PostAsJsonAsync(
            "/api/food-items",
            new CreateFoodItemRequest("Green Onions", IsPantryStaple: false)
        );

        await using var mcpClient = CreateMcpClientAsync(pat.PlaintextToken);

        // 1. Resources (4 static + 1 template)
        var resources = await mcpClient.ListResourcesAsync();
        var uris = resources.Select(r => r.Uri).ToHashSet(StringComparer.Ordinal);
        CollectionAssert.IsSubsetOf(
            new[]
            {
                "localroast://meal-plan/current-week",
                "localroast://shopping-lists/active",
                "localroast://cookbook/taxonomy",
                "localroast://catalog/pantry-staples",
            },
            uris.ToList()
        );

        var templates = await mcpClient.ListResourceTemplatesAsync();
        Assert.IsTrue(templates.Any(t => t.UriTemplate == "localroast://recipes/{slug}"));

        foreach (
            var uri in new[]
            {
                "localroast://meal-plan/current-week",
                "localroast://shopping-lists/active",
                "localroast://cookbook/taxonomy",
                "localroast://catalog/pantry-staples",
                $"localroast://recipes/{recipe.Slug}",
            }
        )
        {
            var read = await mcpClient.ReadResourceAsync(uri);
            Assert.IsNotNull(read.Contents);
            Assert.IsTrue(read.Contents.Count >= 1);
            var text = (read.Contents[0] as TextResourceContents)?.Text;
            Assert.IsFalse(string.IsNullOrWhiteSpace(text), $"Empty resource for {uri}");
        }

        // 2. Prompts (3 prompts)
        var prompts = await mcpClient.ListPromptsAsync();
        var promptNames = prompts.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.IsTrue(promptNames.Contains("plan-week"));
        Assert.IsTrue(promptNames.Contains("dinner-prep-timeline"));
        Assert.IsTrue(promptNames.Contains("audit-food-catalog"));

        var planPrompt = await mcpClient.GetPromptAsync(
            "plan-week",
            new Dictionary<string, object?> { ["focus"] = "quick weeknights", ["days"] = 4 }
        );
        Assert.IsTrue(planPrompt.Messages.Count >= 1);

        var timelinePrompt = await mcpClient.GetPromptAsync(
            "dinner-prep-timeline",
            new Dictionary<string, object?> { ["recipe"] = recipe.Slug, ["serveTime"] = "19:00" }
        );
        Assert.IsTrue(timelinePrompt.Messages.Count >= 1);

        var auditPrompt = await mcpClient.GetPromptAsync(
            "audit-food-catalog",
            new Dictionary<string, object?> { ["limit"] = 10 }
        );
        Assert.IsTrue(auditPrompt.Messages.Count >= 1);

        // 3. Call all 7 new MCP tools
        var logRes = await mcpClient.CallToolAsync(
            "log_recipe_cook",
            new Dictionary<string, object?>
            {
                ["slug"] = recipe.Slug,
                ["rating"] = 5,
                ["servingsMade"] = 4,
                ["notes"] = "Crispy skin and bright lemon finish!",
            }
        );
        Assert.AreNotEqual(true, logRes.IsError);

        var recentLogsRes = await mcpClient.CallToolAsync(
            "list_recent_cook_logs",
            new Dictionary<string, object?> { ["withNotesOnly"] = true, ["minRating"] = 4 }
        );
        Assert.AreNotEqual(true, recentLogsRes.IsError);
        var logsText = (recentLogsRes.Content[0] as TextContentBlock)?.Text ?? string.Empty;
        StringAssert.Contains(logsText, "Crispy skin");

        var similarRes = await mcpClient.CallToolAsync(
            "find_similar_recipes",
            new Dictionary<string, object?> { ["recipeId"] = recipe.Id.ToString(), ["limit"] = 5 }
        );
        Assert.AreNotEqual(true, similarRes.IsError);

        var orgRes = await mcpClient.CallToolAsync(
            "update_recipe_organization",
            new Dictionary<string, object?>
            {
                ["recipeId"] = recipe.Id.ToString(),
                ["tagNames"] = new[] { "Dinner" },
            }
        );
        Assert.AreNotEqual(true, orgRes.IsError);

        var shareRes = await mcpClient.CallToolAsync(
            "create_recipe_share_link",
            new Dictionary<string, object?>
            {
                ["slug"] = recipe.Slug,
                ["label"] = "Family Share",
                ["expiresInDays"] = 7,
            }
        );
        Assert.AreNotEqual(true, shareRes.IsError);
        var shareText = (shareRes.Content[0] as TextContentBlock)?.Text ?? string.Empty;
        using (var shareDoc = JsonDocument.Parse(shareText))
        {
            Assert.IsFalse(
                string.IsNullOrWhiteSpace(shareDoc.RootElement.GetProperty("token").GetString())
            );
        }

        var addShopRes = await mcpClient.CallToolAsync(
            "add_recipe_to_shopping_list",
            new Dictionary<string, object?>
            {
                ["recipeId"] = recipe.Id.ToString(),
                ["targetServings"] = 6,
            }
        );
        Assert.AreNotEqual(true, addShopRes.IsError);

        var dupFoodsRes = await mcpClient.CallToolAsync(
            "find_duplicate_food_items",
            new Dictionary<string, object?> { ["limit"] = 20 }
        );
        Assert.AreNotEqual(true, dupFoodsRes.IsError);
    }
}
