using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Account;
using App.Core.Authentication;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using App.Core.Maintenance;
using App.Core.Recipes;
using App.Core.Shopping;
using App.Data;
using App.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class AccountIntegrationTests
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

    [TestMethod]
    public async Task GetAccount_WhenUnauthenticated_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync("/api/account");
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task GetAccount_ForRegisteredUser_ReturnsAccountMetadata()
    {
        var auth = await RegisterAndAuthorizeAsync("alice@example.com", "alice", "Password123!");

        var response = await _client.GetAsync("/api/account");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var account = await response.Content.ReadFromJsonAsync<AccountDto>();
        Assert.IsNotNull(account);
        Assert.AreEqual(auth.Id, account.Id);
        Assert.AreEqual("alice@example.com", account.Email);
        Assert.AreEqual("alice", account.Username);
        Assert.IsTrue(account.HasPassword);
        Assert.IsNull(account.ExternalProvider);
    }

    [TestMethod]
    public async Task UpdateProfile_UsernameChangeOnly_DoesNotRequirePassword()
    {
        await RegisterAndAuthorizeAsync("bob@example.com", "bob", "Password123!");

        var response = await _client.PutAsJsonAsync(
            "/api/account/profile",
            new UpdateProfileRequest(Username: "bobby", Email: "bob@example.com")
        );

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var updatedAuth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(updatedAuth);
        Assert.AreEqual("bobby", updatedAuth.Username);
        Assert.AreEqual("bob@example.com", updatedAuth.Email);
        Assert.IsFalse(string.IsNullOrWhiteSpace(updatedAuth.Token));

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            updatedAuth.Token
        );
        var me = await _client.GetFromJsonAsync<CurrentUserDto>("/api/auth/me");
        Assert.IsNotNull(me);
        Assert.AreEqual("bobby", me.Username);
    }

    [TestMethod]
    public async Task UpdateProfile_DuplicateUsername_ReturnsConflict()
    {
        await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("taken@example.com", "takenname", "Password123!")
        );
        await RegisterAndAuthorizeAsync("second@example.com", "second", "Password123!");

        var response = await _client.PutAsJsonAsync(
            "/api/account/profile",
            new UpdateProfileRequest(Username: "TakenName", Email: "second@example.com")
        );

        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
    }

    [TestMethod]
    public async Task UpdateProfile_EmailChangeWithoutOrWrongPassword_ReturnsBadRequest()
    {
        await RegisterAndAuthorizeAsync("carol@example.com", "carol", "Password123!");

        var missingPw = await _client.PutAsJsonAsync(
            "/api/account/profile",
            new UpdateProfileRequest(Username: "carol", Email: "carol.new@example.com")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, missingPw.StatusCode);

        var wrongPw = await _client.PutAsJsonAsync(
            "/api/account/profile",
            new UpdateProfileRequest(
                Username: "carol",
                Email: "carol.new@example.com",
                CurrentPassword: "WrongPassword!"
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, wrongPw.StatusCode);

        var validChange = await _client.PutAsJsonAsync(
            "/api/account/profile",
            new UpdateProfileRequest(
                Username: "carol",
                Email: "carol.new@example.com",
                CurrentPassword: "Password123!"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, validChange.StatusCode);

        var updatedAuth = await validChange.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(updatedAuth);
        Assert.AreEqual("carol.new@example.com", updatedAuth.Email);
    }

    [TestMethod]
    public async Task ChangePassword_UpdatesCredentialsAndAllowsLoginWithNewPassword()
    {
        await RegisterAndAuthorizeAsync("dave@example.com", "dave", "OldPassword123!");

        var badAttempt = await _client.PutAsJsonAsync(
            "/api/account/password",
            new ChangePasswordRequest(
                CurrentPassword: "WrongPassword!",
                NewPassword: "NewPassword456!"
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, badAttempt.StatusCode);

        var goodAttempt = await _client.PutAsJsonAsync(
            "/api/account/password",
            new ChangePasswordRequest(
                CurrentPassword: "OldPassword123!",
                NewPassword: "NewPassword456!"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, goodAttempt.StatusCode);

        using var anonClient = _factory.CreateClient();
        var oldLogin = await anonClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("dave@example.com", "OldPassword123!")
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

        var newLogin = await anonClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("dave@example.com", "NewPassword456!")
        );
        Assert.AreEqual(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [TestMethod]
    public async Task ExternalOnlyUser_CanChangeUsernameAndSetInitialPassword_CannotChangeEmailWithoutPassword()
    {
        Guid externalUserId;
        string token;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
            var user = new User
            {
                Id = Guid.NewGuid(),
                Email = "sso@example.com",
                NormalizedEmail = "SSO@EXAMPLE.COM",
                Username = "ssouser",
                NormalizedUsername = "SSOUSER",
                PasswordHash = string.Empty,
                ExternalProvider = "oidc",
                ExternalSubjectId = "sub-12345",
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            externalUserId = user.Id;
            token = jwt.GenerateToken(new UserSummary(user.Id, user.Email, user.Username));
        }

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var account = await _client.GetFromJsonAsync<AccountDto>("/api/account");
        Assert.IsNotNull(account);
        Assert.AreEqual(externalUserId, account.Id);
        Assert.IsFalse(account.HasPassword);
        Assert.AreEqual("oidc", account.ExternalProvider);

        // Email change is blocked when no password exists
        var emailBlocked = await _client.PutAsJsonAsync(
            "/api/account/profile",
            new UpdateProfileRequest(Username: "ssouser", Email: "different@example.com")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, emailBlocked.StatusCode);
        var problem = await emailBlocked.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.IsNotNull(problem);

        // Username change succeeds without password
        var usernameChanged = await _client.PutAsJsonAsync(
            "/api/account/profile",
            new UpdateProfileRequest(Username: "sso_renamed", Email: "sso@example.com")
        );
        Assert.AreEqual(HttpStatusCode.OK, usernameChanged.StatusCode);

        // Setting initial password succeeds without CurrentPassword
        var setPassword = await _client.PutAsJsonAsync(
            "/api/account/password",
            new ChangePasswordRequest(CurrentPassword: null, NewPassword: "InitialPassword123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, setPassword.StatusCode);

        var refreshedAccount = await _client.GetFromJsonAsync<AccountDto>("/api/account");
        Assert.IsNotNull(refreshedAccount);
        Assert.IsTrue(refreshedAccount.HasPassword);
    }

    [TestMethod]
    public async Task UpdateThemeSettings_PersistsAndReturnsAcrossMeAccountAndLogin()
    {
        await RegisterAndAuthorizeAsync("theme@example.com", "themeuser", "Password123!");

        var putResponse = await _client.PutAsJsonAsync(
            "/api/account/theme",
            new
            {
                settings = new
                {
                    mode = "dark",
                    primaryPalette = "azure",
                    secondaryPalette = "rose",
                    tertiaryPalette = "spring-green",
                    fontFamily = "caveat",
                },
            }
        );
        Assert.AreEqual(HttpStatusCode.OK, putResponse.StatusCode);

        var me = await _client.GetFromJsonAsync<CurrentUserDto>("/api/auth/me");
        Assert.IsNotNull(me);
        Assert.IsNotNull(me.ThemeSettings);
        StringAssert.Contains(me.ThemeSettings, "\"mode\":\"dark\"");
        StringAssert.Contains(me.ThemeSettings, "\"primaryPalette\":\"azure\"");

        var account = await _client.GetFromJsonAsync<AccountDto>("/api/account");
        Assert.IsNotNull(account);
        Assert.AreEqual(me.ThemeSettings, account.ThemeSettings);

        using var anonClient = _factory.CreateClient();
        var loginResp = await anonClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("theme@example.com", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, loginResp.StatusCode);
        var loginAuth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(loginAuth);
        Assert.AreEqual(me.ThemeSettings, loginAuth.ThemeSettings);
    }

    [TestMethod]
    public async Task UpdateThemeSettings_NonObjectOrOversized_ReturnsBadRequest()
    {
        await RegisterAndAuthorizeAsync("theme2@example.com", "themeuser2", "Password123!");

        var nonObjectResp = await _client.PutAsJsonAsync(
            "/api/account/theme",
            new { settings = "not-an-object" }
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, nonObjectResp.StatusCode);

        var oversizedResp = await _client.PutAsJsonAsync(
            "/api/account/theme",
            new { settings = new { padding = new string('x', 4100) } }
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, oversizedResp.StatusCode);
    }

    private async Task<AuthResponse> RegisterAndAuthorizeAsync(
        string email,
        string username,
        string password
    )
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    [TestMethod]
    public async Task ResetAppData_WipesCulinaryData_WhilePreservingUserAccountAndAuth()
    {
        var auth = await RegisterAndAuthorizeAsync("nuke@example.com", "nukeuser", "Password123!");

        // 1. Seed food item
        var foodRes = await _client.PostAsJsonAsync(
            "/api/food-items",
            new CreateFoodItemRequest("Cheddar Cheese", IsPantryStaple: true)
        );
        Assert.AreEqual(HttpStatusCode.Created, foodRes.StatusCode);
        var food = await foodRes.Content.ReadFromJsonAsync<FoodItemDto>();
        Assert.IsNotNull(food);

        // 2. Seed recipe
        var recipeReq = new UpsertRecipeRequest(
            Title: "Grilled Cheese",
            Description: "Crispy sandwich",
            Ingredients:
            [
                new RecipeIngredientInput(
                    SectionName: null,
                    Quantity: 2m,
                    MaxQuantity: null,
                    Unit: MeasurementUnit.Slice,
                    CustomUnitName: null,
                    FoodItemId: food.Id,
                    LinkedRecipeId: null,
                    DisplayName: "slices cheddar cheese",
                    PreparationNote: null
                ),
            ],
            Steps: [new RecipeStepInput(null, "Grill sandwich.")]
        );
        var recipeRes = await _client.PostAsJsonAsync("/api/recipes", recipeReq);
        Assert.AreEqual(HttpStatusCode.Created, recipeRes.StatusCode);

        // 3. Seed shopping list
        var listRes = await _client.PostAsJsonAsync(
            "/api/shopping-lists",
            new CreateShoppingListRequest("Weekly Groceries", IsPinned: false)
        );
        Assert.AreEqual(HttpStatusCode.Created, listRes.StatusCode);

        // 3b. Seed a custom tag
        var customTagRes = await _client.PostAsJsonAsync(
            "/api/tags",
            new UpsertTagRequest("Special Custom Tag", TagCategory.Dietary, 99)
        );
        Assert.AreEqual(HttpStatusCode.Created, customTagRes.StatusCode);

        // 4. Call nuclear reset endpoint
        var resetRes = await _client.PostAsync("/api/account/reset-data", null);
        Assert.AreEqual(HttpStatusCode.OK, resetRes.StatusCode);

        var result = await resetRes.Content.ReadFromJsonAsync<ResetAppDataResultDto>();
        Assert.IsNotNull(result);
        Assert.IsTrue(result.DeletedRecipesCount >= 1);
        Assert.IsTrue(result.DeletedFoodItemsCount >= 1);
        Assert.IsTrue(result.DeletedShoppingListsCount >= 1);

        // 5. Verify culinary collections are empty
        var getRecipes = await _client.GetFromJsonAsync<List<RecipeSummaryDto>>("/api/recipes");
        Assert.IsNotNull(getRecipes);
        Assert.AreEqual(0, getRecipes.Count);

        var getFoods = await _client.GetFromJsonAsync<List<FoodItemDto>>("/api/food-items");
        Assert.IsNotNull(getFoods);
        Assert.AreEqual(0, getFoods.Count);

        var getLists = await _client.GetFromJsonAsync<List<ShoppingListSummaryDto>>(
            "/api/shopping-lists"
        );
        Assert.IsNotNull(getLists);
        Assert.AreEqual(1, getLists.Count);
        Assert.IsTrue(getLists[0].IsDefault);
        Assert.IsFalse(getLists.Any(l => l.Name == "Weekly Groceries"));

        // Verify built-in default tags were restored and custom tags were removed
        var getTags = await _client.GetFromJsonAsync<List<TagDto>>("/api/tags");
        Assert.IsNotNull(getTags);
        Assert.AreEqual(BuiltInTags.All.Count, getTags.Count);
        Assert.IsFalse(getTags.Any(t => t.Name == "Special Custom Tag"));
        Assert.IsTrue(getTags.All(t => t.IsSystemSeeded));
        Assert.AreEqual(BuiltInTags.All.Count, result.RestoredDefaultTagsCount);

        // 6. User account is still valid and fully functional
        var account = await _client.GetFromJsonAsync<AccountDto>("/api/account");
        Assert.IsNotNull(account);
        Assert.AreEqual("nuke@example.com", account.Email);
        Assert.AreEqual("nukeuser", account.Username);
    }

    [TestMethod]
    public async Task ResetAppData_WithKeepIngestionJobs_ResetsJobsAndPreservesReferencedCollections()
    {
        await RegisterAndAuthorizeAsync("keepjobs@example.com", "keepjobs", "Password123!");

        // 1. Seed two collections (one referenced by job, one extra)
        var bookColRes = await _client.PostAsJsonAsync(
            "/api/collections",
            new UpsertCollectionRequest("Cookbook Imports", "From EPUB", 1)
        );
        Assert.AreEqual(HttpStatusCode.Created, bookColRes.StatusCode);
        var bookCol = await bookColRes.Content.ReadFromJsonAsync<CollectionDto>();
        Assert.IsNotNull(bookCol);

        var extraColRes = await _client.PostAsJsonAsync(
            "/api/collections",
            new UpsertCollectionRequest("Weekend Brunch", "Extra", 2)
        );
        Assert.AreEqual(HttpStatusCode.Created, extraColRes.StatusCode);

        // 2. Enqueue raw text job referencing Cookbook Imports
        var jobRes = await _client.PostAsJsonAsync(
            "/api/ingestion/jobs/text",
            new EnqueueRawTextIngestionRequest(
                RawText: "Ingredients:\n- 1 cup oats\nInstructions:\nCook oats.",
                TitleHint: "Morning Oats",
                CollectionIds: [bookCol.Id]
            )
        );
        Assert.AreEqual(HttpStatusCode.Accepted, jobRes.StatusCode);
        var job = await jobRes.Content.ReadFromJsonAsync<IngestionJobSummaryDto>();
        Assert.IsNotNull(job);

        // 3. Approve the job so it transitions to Published with a linked recipe
        var approveRes = await _client.PostAsJsonAsync(
            $"/api/ingestion/jobs/{job.Id}/approve",
            new IngestionExtractedDraftDto(
                Title: "Published Recipe",
                Description: "Old",
                SuggestedCollectionIds: [bookCol.Id],
                Ingredients:
                [
                    new IngestionDraftIngredientDto(
                        Quantity: 1m,
                        Unit: MeasurementUnit.Cup,
                        IsNewFoodItem: true,
                        ProposedFoodItemName: "Rolled Oats",
                        CreateNewFoodItem: true,
                        DisplayName: "rolled oats"
                    ),
                ],
                Steps: [new IngestionDraftStepDto(Instruction: "Cook oats.")]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, approveRes.StatusCode);

        // 4. Reset app data with KeepIngestionJobs = true
        var resetRes = await _client.PostAsJsonAsync(
            "/api/account/reset-data",
            new ResetAppDataRequest(KeepIngestionJobs: true)
        );
        Assert.AreEqual(HttpStatusCode.OK, resetRes.StatusCode);

        var result = await resetRes.Content.ReadFromJsonAsync<ResetAppDataResultDto>();
        Assert.IsNotNull(result);
        Assert.IsGreaterThanOrEqualTo(1, result.DeletedRecipesCount);
        Assert.IsGreaterThanOrEqualTo(1, result.DeletedCollectionsCount);
        Assert.AreEqual(0, result.DeletedIngestionJobsCount);
        Assert.IsGreaterThanOrEqualTo(1, result.ResetIngestionJobsCount);

        // 5. Recipes deleted, referenced collection preserved, extra collection deleted
        var recipes = await _client.GetFromJsonAsync<List<RecipeSummaryDto>>("/api/recipes");
        Assert.IsNotNull(recipes);
        Assert.HasCount(0, recipes);

        var collections = await _client.GetFromJsonAsync<List<CollectionDto>>("/api/collections");
        Assert.IsNotNull(collections);
        Assert.IsTrue(collections.Any(c => c.Id == bookCol.Id));
        Assert.IsFalse(collections.Any(c => c.Name == "Weekend Brunch"));

        // 6. Ingestion job still exists in Queued state
        var jobDetail = await _client.GetFromJsonAsync<IngestionJobDetailDto>(
            $"/api/ingestion/jobs/{job.Id}"
        );
        Assert.IsNotNull(jobDetail);
        Assert.AreEqual(IngestionJobStatus.Queued, jobDetail.Status);
        Assert.AreEqual(0, jobDetail.AttemptCount);
        Assert.IsNull(jobDetail.ResultingRecipeId);
    }

    [TestMethod]
    public async Task ResetAppData_Unauthorized_Returns401()
    {
        using var anonClient = _factory.CreateClient();
        var res = await anonClient.PostAsync("/api/account/reset-data", null);
        Assert.AreEqual(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [TestMethod]
    public async Task BackupExportAndImport_ViaAccountAndPatBulkImportEndpoints_RoundTripsDataAndPreservesAuth()
    {
        await RegisterAndAuthorizeAsync("backup@example.com", "backupchef", "Password123!");

        // 1. Create a Personal Access Token so we can test PAT-authenticated import via /api/bulk-import/backup/import
        var patRes = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Backup CLI PAT")
        );
        Assert.AreEqual(HttpStatusCode.Created, patRes.StatusCode);
        var createdPat = await patRes.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(createdPat);

        // 2. Seed culinary data (collection + recipe)
        var colRes = await _client.PostAsJsonAsync(
            "/api/collections",
            new UpsertCollectionRequest("Weekend Baking", "Breads & pastries", 1)
        );
        Assert.AreEqual(HttpStatusCode.Created, colRes.StatusCode);
        var collection = await colRes.Content.ReadFromJsonAsync<CollectionDto>();
        Assert.IsNotNull(collection);

        var recipeRes = await _client.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(
                Title: "Backup Brioche",
                Description: "Rich buttery bread",
                BaseServings: 8m,
                YieldDisplay: "1 loaf",
                PrepTimeMinutes: 30,
                CookTimeMinutes: 35,
                Difficulty: RecipeDifficulty.Medium,
                Ingredients:
                [
                    new RecipeIngredientInput(
                        SectionName: null,
                        Quantity: 500m,
                        MaxQuantity: null,
                        Unit: MeasurementUnit.G,
                        CustomUnitName: null,
                        FoodItemId: null,
                        LinkedRecipeId: null,
                        DisplayName: "bread flour",
                        PreparationNote: null
                    ),
                ],
                Steps: [new RecipeStepInput(null, "Knead dough and bake until golden.")],
                CollectionIds: [collection.Id],
                TagIds: []
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, recipeRes.StatusCode);

        // 3. Export backup ZIP via /api/account/backup/export
        var exportRes = await _client.GetAsync("/api/account/backup/export?includeMedia=true");
        Assert.AreEqual(HttpStatusCode.OK, exportRes.StatusCode);
        Assert.AreEqual("application/zip", exportRes.Content.Headers.ContentType?.MediaType);
        var backupBytes = await exportRes.Content.ReadAsByteArrayAsync();
        Assert.IsGreaterThan(0, backupBytes.Length);

        using (var verifyZip = new ZipArchive(new MemoryStream(backupBytes), ZipArchiveMode.Read))
        {
            Assert.IsNotNull(verifyZip.GetEntry("manifest.json"));
            Assert.IsNotNull(verifyZip.GetEntry("data/snapshot.json"));
        }

        // 4. Wipe all app data and confirm empty state
        var resetRes = await _client.PostAsJsonAsync(
            "/api/account/reset-data",
            new ResetAppDataRequest(KeepIngestionJobs: false)
        );
        Assert.AreEqual(HttpStatusCode.OK, resetRes.StatusCode);

        var recipesAfterReset = await _client.GetFromJsonAsync<List<RecipeSummaryDto>>(
            "/api/recipes"
        );
        Assert.IsNotNull(recipesAfterReset);
        Assert.IsEmpty(recipesAfterReset);

        // 5. Restore backup ZIP via PAT-authenticated /api/bulk-import/backup/import
        using var patClient = _factory.CreateClient();
        patClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            createdPat.PlaintextToken
        );

        using var multipart = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(backupBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        multipart.Add(fileContent, "file", "localroast-backup.zip");

        var importRes = await patClient.PostAsync("/api/bulk-import/backup/import", multipart);
        Assert.AreEqual(HttpStatusCode.OK, importRes.StatusCode);

        var importResult =
            await importRes.Content.ReadFromJsonAsync<ImportAppDataBackupResultDto>();
        Assert.IsNotNull(importResult);
        Assert.AreEqual(1, importResult.ImportedRecipesCount);
        Assert.AreEqual(1, importResult.ImportedCollectionsCount);

        // 6. Verify data restored and both JWT + PAT auth still work
        var restoredRecipes = await _client.GetFromJsonAsync<List<RecipeSummaryDto>>(
            "/api/recipes"
        );
        Assert.IsNotNull(restoredRecipes);
        Assert.HasCount(1, restoredRecipes);
        Assert.AreEqual("Backup Brioche", restoredRecipes[0].Title);

        var restoredCollections = await _client.GetFromJsonAsync<List<CollectionDto>>(
            "/api/collections"
        );
        Assert.IsNotNull(restoredCollections);
        Assert.IsTrue(restoredCollections.Any(c => c.Name == "Weekend Baking"));

        var pingRes = await patClient.GetAsync("/api/bulk-import/ping");
        Assert.AreEqual(HttpStatusCode.OK, pingRes.StatusCode);
    }

    [TestMethod]
    public async Task BackupEndpoints_Unauthorized_Return401()
    {
        using var anonClient = _factory.CreateClient();

        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await anonClient.GetAsync("/api/account/backup/export")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await anonClient.PostAsync("/api/account/backup/import", null)).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await anonClient.GetAsync("/api/bulk-import/backup/export")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await anonClient.PostAsync("/api/bulk-import/backup/import", null)).StatusCode
        );
    }
}
