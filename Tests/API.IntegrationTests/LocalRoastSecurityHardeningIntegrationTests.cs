using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using App.Core.Recipes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class LocalRoastSecurityHardeningIntegrationTests
{
    [TestMethod]
    public async Task NonAdminUser_IsForbiddenFromAdminEndpoints_WhileAdminSucceeds()
    {
        using var factory = new AppWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("cookadmin@example.com", "cookadmin", "Password123!")
        );
        adminReg.EnsureSuccessStatusCode();
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        Assert.IsTrue(adminAuth.IsAdmin);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        // Mint single-use invite for second household user
        var inviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Member Invite")
        );
        inviteResp.EnsureSuccessStatusCode();
        var invite = await inviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(invite);

        using var memberClient = factory.CreateClient();
        var memberReg = await memberClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "cookmember@example.com",
                "cookmember",
                "Password123!",
                invite.PlaintextToken
            )
        );
        memberReg.EnsureSuccessStatusCode();
        var memberAuth = await memberReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(memberAuth);
        Assert.IsFalse(memberAuth.IsAdmin);
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            memberAuth.Token
        );

        // Non-admin is forbidden on destructive / admin endpoints
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.PostAsJsonAsync("/api/account/reset-data", new { })).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.GetAsync("/api/account/backup/export")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.GetAsync("/api/llm-settings")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.GetAsync("/api/llm-settings/connections")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.GetAsync("/api/bulk-import/ping")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.GetAsync("/api/account/users")).StatusCode
        );

        // Admin creates a recipe, food item, tag, and collection for RBAC checks
        var recipeRes = await adminClient.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(Title: "Protected Recipe", Description: "Admin created")
        );
        Assert.AreEqual(HttpStatusCode.Created, recipeRes.StatusCode);
        var recipe = await recipeRes.Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(recipe);

        var foodRes = await adminClient.PostAsJsonAsync(
            "/api/food-items",
            new CreateFoodItemRequest("Protected Spice")
        );
        Assert.AreEqual(HttpStatusCode.Created, foodRes.StatusCode);
        var food = await foodRes.Content.ReadFromJsonAsync<FoodItemDto>();
        Assert.IsNotNull(food);

        var tagRes = await adminClient.PostAsJsonAsync(
            "/api/tags",
            new UpsertTagRequest("Protected Tag", TagCategory.Custom, 1)
        );
        Assert.AreEqual(HttpStatusCode.Created, tagRes.StatusCode);
        var tag = await tagRes.Content.ReadFromJsonAsync<TagDto>();
        Assert.IsNotNull(tag);

        var collRes = await adminClient.PostAsJsonAsync(
            "/api/collections",
            new UpsertCollectionRequest("Protected Collection", null, 1)
        );
        Assert.AreEqual(HttpStatusCode.Created, collRes.StatusCode);
        var coll = await collRes.Content.ReadFromJsonAsync<CollectionDto>();
        Assert.IsNotNull(coll);

        // Non-admin cannot delete recipes, attachments, food items, tags, or collections
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.DeleteAsync($"/api/recipes/{recipe.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.DeleteAsync(
                    $"/api/recipes/{recipe.Id}/attachments/{Guid.NewGuid()}"
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.DeleteAsync($"/api/food-items/{food.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PostAsJsonAsync(
                    "/api/food-items/bulk-delete",
                    new BulkDeleteFoodItemsRequest([food.Id])
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PostAsync($"/api/food-items/{food.Id}/unlink-recipes", null)
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PostAsJsonAsync(
                    "/api/food-items/merge",
                    new MergeFoodItemsRequest(food.Id, [Guid.NewGuid()])
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.DeleteAsync($"/api/tags/{tag.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.DeleteAsync($"/api/collections/{coll.Id}")).StatusCode
        );

        // Admin succeeds on those endpoints
        Assert.AreEqual(
            HttpStatusCode.OK,
            (await adminClient.GetAsync("/api/account/backup/export")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.OK,
            (await adminClient.GetAsync("/api/llm-settings")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.OK,
            (await adminClient.GetAsync("/api/llm-settings/connections")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.OK,
            (await adminClient.GetAsync("/api/bulk-import/ping")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (await adminClient.DeleteAsync($"/api/recipes/{recipe.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (await adminClient.DeleteAsync($"/api/food-items/{food.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (await adminClient.DeleteAsync($"/api/tags/{tag.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (await adminClient.DeleteAsync($"/api/collections/{coll.Id}")).StatusCode
        );
    }

    [TestMethod]
    public async Task LlmSettings_OriginChangeWithoutNewKey_ClearsStoredApiKey()
    {
        using var factory = new AppWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("llmadmin@example.com", "llmadmin", "Password123!")
        );
        adminReg.EnsureSuccessStatusCode();
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        var saveResp = await adminClient.PutAsJsonAsync(
            "/api/llm-settings",
            new UpdateLlmSettingsRequest(
                Provider: LlmProvider.OpenAiCompatible,
                BaseUrl: "https://api.openai.com/v1",
                ApiKey: "sk-secret-key-1234",
                ClearApiKey: false,
                TextModel: "gpt-4o-mini",
                VisionModel: "gpt-4o-mini",
                EmbeddingModel: null,
                OllamaKeepAlive: "5m",
                RequestTimeoutSeconds: 60,
                AutoPublishHighConfidenceText: false
            )
        );
        saveResp.EnsureSuccessStatusCode();
        var saved = await saveResp.Content.ReadFromJsonAsync<LlmSettingsDto>();
        Assert.IsNotNull(saved);
        Assert.IsTrue(saved.HasApiKey);

        // Changing BaseUrl host without supplying a new ApiKey must clear the stored ApiKey
        var redirectResp = await adminClient.PutAsJsonAsync(
            "/api/llm-settings",
            new UpdateLlmSettingsRequest(
                Provider: LlmProvider.OpenAiCompatible,
                BaseUrl: "https://evil-exfil.example/v1",
                ApiKey: null,
                ClearApiKey: false,
                TextModel: "gpt-4o-mini",
                VisionModel: "gpt-4o-mini",
                EmbeddingModel: null,
                OllamaKeepAlive: "5m",
                RequestTimeoutSeconds: 60,
                AutoPublishHighConfidenceText: false
            )
        );
        redirectResp.EnsureSuccessStatusCode();
        var afterRedirect = await redirectResp.Content.ReadFromJsonAsync<LlmSettingsDto>();
        Assert.IsNotNull(afterRedirect);
        Assert.IsFalse(afterRedirect.HasApiKey);
        Assert.IsNull(afterRedirect.ApiKeyMasked);
    }
}
