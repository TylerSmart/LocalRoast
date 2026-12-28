using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.FoodCatalog;
using App.Core.Maintenance;
using App.Core.MealPlans;
using App.Core.Media;
using App.Core.Notifications;
using App.Core.Recipes;
using App.Core.Shopping;
using App.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class Wave3ImprovementsIntegrationTests
{
    private static readonly byte[] MinimalPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="
    );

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

    private static DateOnly NormalizeToSunday(DateOnly date)
    {
        var diff = (int)date.DayOfWeek;
        return date.AddDays(-diff);
    }

    [TestMethod]
    public async Task MealPlanCarryoverRollover_CompletionLinking_AndPrepCuesAndReminders()
    {
        var auth = await RegisterAndAuthenticateAsync(
            _client,
            "w3_mealplan@example.com",
            "w3mealplan"
        );

        var overnightRecipe = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Overnight Pork Shoulder",
                    BaseServings: 6m,
                    Steps:
                    [
                        new RecipeStepInput(
                            Instruction: "Rub pork with spices and brine overnight in the refrigerator."
                        ),
                    ]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(overnightRecipe);

        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.Date);
        var thisSunday = NormalizeToSunday(today);
        var lastSunday = thisSunday.AddDays(-7);
        var tomorrow = today.AddDays(1);

        // 1. Add prior-week On-Deck entry (should surface as carryover)
        var oldOnDeck = await (
            await _client.PostAsJsonAsync(
                "/api/meal-plans/entries",
                new CreateMealPlanEntryRequest(
                    EntryType: MealPlanEntryType.Recipe,
                    IsOnDeck: true,
                    WeekStartDate: lastSunday,
                    RecipeId: overnightRecipe.Id,
                    TargetServings: 6m
                )
            )
        ).Content.ReadFromJsonAsync<MealPlanEntryDto>();
        Assert.IsNotNull(oldOnDeck);

        var weekResp = await _client.GetFromJsonAsync<MealPlanWeekDto>(
            $"/api/meal-plans/week?weekStart={thisSunday:yyyy-MM-dd}"
        );
        Assert.IsNotNull(weekResp);
        Assert.IsNotNull(weekResp.CarryoverOnDeckEntries);
        Assert.IsTrue(weekResp.CarryoverOnDeckEntries.Any(e => e.Id == oldOnDeck.Id));

        // 2. Rollover On-Deck to this week
        var rolloverResp = await _client.PostAsJsonAsync(
            "/api/meal-plans/rollover-on-deck",
            new RolloverOnDeckRequest(thisSunday)
        );
        Assert.AreEqual(HttpStatusCode.OK, rolloverResp.StatusCode);
        var rolloverRes = await rolloverResp.Content.ReadFromJsonAsync<RolloverOnDeckResultDto>();
        Assert.IsNotNull(rolloverRes);
        Assert.AreEqual(1, rolloverRes.MovedCount);

        var weekAfterRollover = await _client.GetFromJsonAsync<MealPlanWeekDto>(
            $"/api/meal-plans/week?weekStart={thisSunday:yyyy-MM-dd}"
        );
        Assert.IsNotNull(weekAfterRollover);
        Assert.IsEmpty(weekAfterRollover.CarryoverOnDeckEntries ?? []);
        Assert.IsTrue(weekAfterRollover.OnDeckEntries.Any(e => e.Id == oldOnDeck.Id));

        // 3. Schedule entry for tomorrow + verify GET prep-cues
        var scheduledTomorrow = await (
            await _client.PostAsJsonAsync(
                "/api/meal-plans/entries",
                new CreateMealPlanEntryRequest(
                    EntryType: MealPlanEntryType.Recipe,
                    IsOnDeck: false,
                    ScheduledDate: tomorrow,
                    Slot: MealSlot.Dinner,
                    RecipeId: overnightRecipe.Id,
                    TargetServings: 6m
                )
            )
        ).Content.ReadFromJsonAsync<MealPlanEntryDto>();
        Assert.IsNotNull(scheduledTomorrow);

        var prepCues = await _client.GetFromJsonAsync<UpcomingPrepCuesDto>(
            $"/api/meal-plans/prep-cues?targetDate={tomorrow:yyyy-MM-dd}"
        );
        Assert.IsNotNull(prepCues);
        Assert.AreEqual(tomorrow, prepCues.TargetDate);
        Assert.HasCount(1, prepCues.Items);
        StringAssert.Contains(prepCues.Items[0].Cues[0], "Brine");

        // 4. Toggle manual completion on & off
        var completeResp = await _client.PatchAsJsonAsync(
            $"/api/meal-plans/entries/{scheduledTomorrow.Id}/completion",
            new SetMealPlanEntryCompletionRequest(true)
        );
        Assert.AreEqual(HttpStatusCode.OK, completeResp.StatusCode);
        var completedEntry = await completeResp.Content.ReadFromJsonAsync<MealPlanEntryDto>();
        Assert.IsNotNull(completedEntry?.CompletedAt);

        var reopenResp = await _client.PatchAsJsonAsync(
            $"/api/meal-plans/entries/{scheduledTomorrow.Id}/completion",
            new SetMealPlanEntryCompletionRequest(false)
        );
        Assert.AreEqual(HttpStatusCode.OK, reopenResp.StatusCode);
        var reopenedEntry = await reopenResp.Content.ReadFromJsonAsync<MealPlanEntryDto>();
        Assert.IsNull(reopenedEntry?.CompletedAt);

        // 5. Log cook with MealPlanEntryId -> auto-completes meal & links CookLogId; deleting cook log clears CookLogId
        var cookLogResp = await _client.PostAsJsonAsync(
            $"/api/recipes/{overnightRecipe.Id}/cook-logs",
            new UpsertCookLogRequest(
                Rating: 5,
                Notes: "Tender and juicy!",
                MealPlanEntryId: scheduledTomorrow.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, cookLogResp.StatusCode);
        var cookLogRes = await cookLogResp.Content.ReadFromJsonAsync<CookLogMutationResultDto>();
        Assert.IsNotNull(cookLogRes);

        var linkedEntry = await _client.GetFromJsonAsync<MealPlanEntryDto>(
            $"/api/meal-plans/entries/{scheduledTomorrow.Id}"
        );
        Assert.IsNotNull(linkedEntry?.CompletedAt);
        Assert.AreEqual(cookLogRes.CookLog.Id, linkedEntry.CookLogId);

        var delLogResp = await _client.DeleteAsync(
            $"/api/recipes/{overnightRecipe.Id}/cook-logs/{cookLogRes.CookLog.Id}"
        );
        Assert.AreEqual(HttpStatusCode.NoContent, delLogResp.StatusCode);

        var unlinkedEntry = await _client.GetFromJsonAsync<MealPlanEntryDto>(
            $"/api/meal-plans/entries/{scheduledTomorrow.Id}"
        );
        Assert.IsNull(unlinkedEntry?.CookLogId);

        // Re-open so PrepReminder finds tomorrow's uncompleted meal
        await _client.PatchAsJsonAsync(
            $"/api/meal-plans/entries/{scheduledTomorrow.Id}/completion",
            new SetMealPlanEntryCompletionRequest(false)
        );

        // 6. Opt in to PrepReminder for current UTC hour -> ProcessDuePrepRemindersAsync dispatches once & deduplicates
        var currentUtcHour = DateTimeOffset.UtcNow.Hour;
        var prefResp = await _client.PutAsJsonAsync(
            "/api/notifications/preferences",
            new UpdateNotificationPreferencesRequest(
                NotifyOnPrepReminder: true,
                PrepReminderLocalHour: currentUtcHour,
                TimeZoneId: "UTC"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prefResp.StatusCode);
        var updatedPrefs =
            await prefResp.Content.ReadFromJsonAsync<UserNotificationPreferenceDto>();
        Assert.IsTrue(updatedPrefs?.NotifyOnPrepReminder ?? false);
        Assert.AreEqual(currentUtcHour, updatedPrefs?.PrepReminderLocalHour);

        using var scope = _factory.Services.CreateScope();
        var mpService = scope.ServiceProvider.GetRequiredService<IMealPlanService>();
        var firstDispatch = await mpService.ProcessDuePrepRemindersAsync();
        var secondDispatch = await mpService.ProcessDuePrepRemindersAsync();
        Assert.AreEqual(1, firstDispatch);
        Assert.AreEqual(0, secondDispatch);

        var feed = await _client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications");
        Assert.IsNotNull(feed);
        Assert.IsTrue(feed.Items.Any(n => n.Type == NotificationType.PrepReminder));
    }

    [TestMethod]
    public async Task RecipeForking_PromoteCoverWithDeleteGuard_CookJournal_AndBackupRestore()
    {
        var auth = await RegisterAndAuthenticateAsync(_client, "w3_fork@example.com", "w3fork");

        var patRes = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Wave 3 Backup PAT")
        );
        Assert.AreEqual(HttpStatusCode.Created, patRes.StatusCode);
        var createdPat = await patRes.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(createdPat);

        var parentRecipe = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Classic Banana Bread",
                    BaseServings: 8m,
                    Ingredients:
                    [
                        new RecipeIngredientInput(
                            DisplayName: "Ripe Bananas",
                            Quantity: 3m,
                            Unit: MeasurementUnit.Whole
                        ),
                    ],
                    Steps: [new RecipeStepInput(Instruction: "Bake in 9x5 loaf pan.")]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(parentRecipe);

        // 1. Fork variation
        var forkResp = await _client.PostAsJsonAsync(
            $"/api/recipes/{parentRecipe.Id}/fork",
            new ForkRecipeRequest(
                Title: "Chocolate Chunk Banana Bread",
                VariationNote: "Folded in 1 cup dark chocolate chunks."
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, forkResp.StatusCode);
        var childFork = await forkResp.Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(childFork);
        Assert.AreEqual(parentRecipe.Id, childFork.ParentRecipeId);
        Assert.AreEqual(parentRecipe.Title, childFork.ParentRecipe?.Title);

        var parentReloaded = await _client.GetFromJsonAsync<RecipeDetailDto>(
            $"/api/recipes/{parentRecipe.Id}"
        );
        Assert.IsNotNull(parentReloaded);
        Assert.IsTrue(parentReloaded.Variations.Any(v => v.Id == childFork.Id));

        // 2. Upload cook log photo & create cook log -> promote to cover -> delete log preserves cover media
        using var photoForm = new MultipartFormDataContent();
        using var pngContent = new ByteArrayContent(MinimalPngBytes);
        pngContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        photoForm.Add(pngContent, "file", "dish.png");
        var uploadResp = await _client.PostAsync("/api/media/cook-log-photo", photoForm);
        Assert.AreEqual(HttpStatusCode.OK, uploadResp.StatusCode);
        var uploaded = await uploadResp.Content.ReadFromJsonAsync<UploadedCookLogPhotoDto>();
        Assert.IsNotNull(uploaded);

        var log1Resp = await _client.PostAsJsonAsync(
            $"/api/recipes/{childFork.Id}/cook-logs",
            new UpsertCookLogRequest(
                Rating: 5,
                Notes: "Best loaf yet with espresso pinch.",
                ServingsMade: 8m,
                PhotoImagePath: uploaded.PhotoImagePath,
                PhotoThumbnailPath: uploaded.PhotoThumbnailPath
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, log1Resp.StatusCode);
        var log1 = (await log1Resp.Content.ReadFromJsonAsync<CookLogMutationResultDto>())!.CookLog;

        var promoteResp = await _client.PostAsync(
            $"/api/recipes/{childFork.Id}/cook-logs/{log1.Id}/promote-cover",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, promoteResp.StatusCode);
        var promo = await promoteResp.Content.ReadFromJsonAsync<CookLogCoverPromotionResultDto>();
        Assert.IsNotNull(promo);
        Assert.AreEqual(uploaded.PhotoImagePath, promo.CoverImagePath);

        // Journal filtering before delete
        var journalWithPhoto = await _client.GetFromJsonAsync<CookJournalPagedResultDto>(
            "/api/cook-logs/recent?minRating=5&withNotesOnly=true&withPhotosOnly=true&search=espresso"
        );
        Assert.IsNotNull(journalWithPhoto);
        Assert.AreEqual(1, journalWithPhoto.TotalCount);
        Assert.AreEqual(childFork.Id, journalWithPhoto.Items[0].RecipeId);

        // Create a completed meal plan entry linked to a second log for backup round-trip check
        var mpEntry = await (
            await _client.PostAsJsonAsync(
                "/api/meal-plans/entries",
                new CreateMealPlanEntryRequest(
                    EntryType: MealPlanEntryType.Recipe,
                    ScheduledDate: DateOnly.FromDateTime(DateTimeOffset.UtcNow.Date),
                    Slot: MealSlot.Breakfast,
                    RecipeId: childFork.Id
                )
            )
        ).Content.ReadFromJsonAsync<MealPlanEntryDto>();
        Assert.IsNotNull(mpEntry);

        var log2Resp = await _client.PostAsJsonAsync(
            $"/api/recipes/{childFork.Id}/cook-logs",
            new UpsertCookLogRequest(
                Rating: 4,
                Notes: "Linked breakfast cook",
                MealPlanEntryId: mpEntry.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, log2Resp.StatusCode);
        var log2 = (await log2Resp.Content.ReadFromJsonAsync<CookLogMutationResultDto>())!.CookLog;

        // Export backup -> Reset -> Restore via PAT -> verify ParentRecipeId + CompletedAt + CookLogId preserved
        var exportResp = await _client.GetAsync("/api/account/backup/export?includeMedia=false");
        Assert.AreEqual(HttpStatusCode.OK, exportResp.StatusCode);
        var zipBytes = await exportResp.Content.ReadAsByteArrayAsync();

        var resetResp = await _client.PostAsJsonAsync(
            "/api/account/reset-data",
            new ResetAppDataRequest(KeepIngestionJobs: false)
        );
        Assert.AreEqual(HttpStatusCode.OK, resetResp.StatusCode);

        using var patClient = _factory.CreateClient();
        patClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            createdPat.PlaintextToken
        );
        using var restoreForm = new MultipartFormDataContent();
        using var zipContent = new ByteArrayContent(zipBytes);
        zipContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        restoreForm.Add(zipContent, "file", "backup.zip");
        var importResp = await patClient.PostAsync("/api/bulk-import/backup/import", restoreForm);
        Assert.AreEqual(HttpStatusCode.OK, importResp.StatusCode);

        var restoredFork = await _client.GetFromJsonAsync<RecipeDetailDto>(
            $"/api/recipes/{childFork.Id}"
        );
        Assert.IsNotNull(restoredFork);
        Assert.AreEqual(parentRecipe.Id, restoredFork.ParentRecipeId);
        Assert.AreEqual(uploaded.PhotoImagePath, restoredFork.CoverImagePath);

        var restoredEntry = await _client.GetFromJsonAsync<MealPlanEntryDto>(
            $"/api/meal-plans/entries/{mpEntry.Id}"
        );
        Assert.IsNotNull(restoredEntry?.CompletedAt);
        Assert.AreEqual(log2.Id, restoredEntry.CookLogId);

        // Deleting log1 preserves childFork.CoverImagePath since it was promoted
        var delLog1Resp = await _client.DeleteAsync(
            $"/api/recipes/{childFork.Id}/cook-logs/{log1.Id}"
        );
        Assert.AreEqual(HttpStatusCode.NoContent, delLog1Resp.StatusCode);

        var afterDelLog1 = await _client.GetFromJsonAsync<RecipeDetailDto>(
            $"/api/recipes/{childFork.Id}"
        );
        Assert.AreEqual(uploaded.PhotoImagePath, afterDelLog1?.CoverImagePath);

        // Deleting parent clears child ParentRecipeId without deleting child
        var delParentResp = await _client.DeleteAsync($"/api/recipes/{parentRecipe.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, delParentResp.StatusCode);

        var childAfterParentDel = await _client.GetFromJsonAsync<RecipeDetailDto>(
            $"/api/recipes/{childFork.Id}"
        );
        Assert.IsNotNull(childAfterParentDel);
        Assert.IsNull(childAfterParentDel.ParentRecipeId);
    }

    [TestMethod]
    public async Task Matcher2_NestedSubRecipes_Filters_SortByReadiness_AndRecentPurchasedFoods()
    {
        await RegisterAndAuthenticateAsync(_client, "w3_matcher@example.com", "w3matcher");

        var tomato = await (
            await _client.PostAsJsonAsync(
                "/api/food-items",
                new CreateFoodItemRequest("Heirloom Tomato")
            )
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        var basil = await (
            await _client.PostAsJsonAsync(
                "/api/food-items",
                new CreateFoodItemRequest("Fresh Basil")
            )
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        var mozzarella = await (
            await _client.PostAsJsonAsync(
                "/api/food-items",
                new CreateFoodItemRequest("Fresh Mozzarella")
            )
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        var peanut = await (
            await _client.PostAsJsonAsync("/api/food-items", new CreateFoodItemRequest("Peanuts"))
        ).Content.ReadFromJsonAsync<FoodItemDto>();
        Assert.IsNotNull(tomato);
        Assert.IsNotNull(basil);
        Assert.IsNotNull(mozzarella);
        Assert.IsNotNull(peanut);

        var col = await (
            await _client.PostAsJsonAsync("/api/collections", new UpsertCollectionRequest("Summer"))
        ).Content.ReadFromJsonAsync<CollectionDto>();
        Assert.IsNotNull(col);

        // Create checked shopping list item -> shows up in recent-purchased
        var lists = await _client.GetFromJsonAsync<List<ShoppingListSummaryDto>>(
            "/api/shopping-lists"
        );
        Assert.IsNotNull(lists);
        var addedItem = await (
            await _client.PostAsJsonAsync(
                $"/api/shopping-lists/{lists[0].Id}/items",
                new CreateShoppingListItemRequest("Heirloom Tomato", FoodItemId: tomato.Id)
            )
        ).Content.ReadFromJsonAsync<ShoppingListItemDto>();
        Assert.IsNotNull(addedItem);

        var checkResp = await _client.PatchAsJsonAsync(
            $"/api/shopping-lists/{lists[0].Id}/items/{addedItem.Id}/checked",
            new SetShoppingListItemCheckedRequest(true)
        );
        Assert.AreEqual(HttpStatusCode.OK, checkResp.StatusCode);

        var recentPurchased = await _client.GetFromJsonAsync<List<RecentPurchasedFoodDto>>(
            "/api/shopping-lists/recent-purchased?limit=10"
        );
        Assert.IsNotNull(recentPurchased);
        Assert.IsTrue(recentPurchased.Any(r => r.FoodItemId == tomato.Id));

        // Sub-recipe: Tomato Sauce using Tomato
        var subSauce = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Quick Marinara Sub",
                    BaseServings: 4m,
                    PrepTimeMinutes: 5,
                    CookTimeMinutes: 10,
                    TotalTimeMinutes: 15,
                    Ingredients:
                    [
                        new RecipeIngredientInput(
                            DisplayName: "Heirloom Tomato",
                            FoodItemId: tomato.Id,
                            Quantity: 3m,
                            Unit: MeasurementUnit.Whole
                        ),
                    ],
                    Steps: [new RecipeStepInput(Instruction: "Simmer tomatoes.")]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(subSauce);

        // Parent recipe linking Quick Marinara Sub + needing Fresh Basil & Fresh Mozzarella
        var capresePasta = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Caprese Sub Pasta",
                    BaseServings: 4m,
                    PrepTimeMinutes: 10,
                    CookTimeMinutes: 10,
                    TotalTimeMinutes: 20,
                    CollectionIds: [col.Id],
                    Ingredients:
                    [
                        new RecipeIngredientInput(
                            DisplayName: "Quick Marinara Sub",
                            LinkedRecipeId: subSauce.Id,
                            Quantity: 1m,
                            Unit: MeasurementUnit.Whole
                        ),
                        new RecipeIngredientInput(
                            DisplayName: "Fresh Basil",
                            FoodItemId: basil.Id,
                            Quantity: 1m,
                            Unit: MeasurementUnit.Bunch
                        ),
                    ],
                    Steps: [new RecipeStepInput(Instruction: "Toss with sauce and basil.")]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(capresePasta);

        // Second recipe matching Tomato + Basil (higher MatchedCount) but needing Peanuts + Mozzarella + Slow time
        var slowPeanutBowl = await (
            await _client.PostAsJsonAsync(
                "/api/recipes",
                new UpsertRecipeRequest(
                    Title: "Slow Peanut Tomato Bowl",
                    BaseServings: 4m,
                    PrepTimeMinutes: 20,
                    CookTimeMinutes: 50,
                    TotalTimeMinutes: 70,
                    Ingredients:
                    [
                        new RecipeIngredientInput(
                            DisplayName: "Heirloom Tomato",
                            FoodItemId: tomato.Id,
                            Quantity: 2m,
                            Unit: MeasurementUnit.Whole
                        ),
                        new RecipeIngredientInput(
                            DisplayName: "Fresh Basil",
                            FoodItemId: basil.Id,
                            Quantity: 1m,
                            Unit: MeasurementUnit.Bunch
                        ),
                        new RecipeIngredientInput(
                            DisplayName: "Fresh Mozzarella",
                            FoodItemId: mozzarella.Id,
                            Quantity: 8m,
                            Unit: MeasurementUnit.Oz
                        ),
                        new RecipeIngredientInput(
                            DisplayName: "Peanuts",
                            FoodItemId: peanut.Id,
                            Quantity: 0.5m,
                            Unit: MeasurementUnit.Cup
                        ),
                    ],
                    Steps: [new RecipeStepInput(Instruction: "Cook slowly.")]
                )
            )
        ).Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(slowPeanutBowl);

        // Match with [tomato, basil] -> both Quick Marinara Sub (via direct) and Caprese Sub Pasta (via sub-recipe!) match!
        // Sort by Readiness -> 0 missing items come first, Slow Peanut Bowl (2 missing) last.
        var readinessResp = await _client.PostAsJsonAsync(
            "/api/recipes/match-ingredients",
            new IngredientMatchRequest(
                FoodItemIds: [tomato.Id, basil.Id],
                SortBy: IngredientMatchSortBy.Readiness
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, readinessResp.StatusCode);
        var readinessResults = await readinessResp.Content.ReadFromJsonAsync<
            List<IngredientMatchResultDto>
        >();
        Assert.IsNotNull(readinessResults);
        Assert.IsTrue(readinessResults.Any(r => r.Recipe.Id == capresePasta.Id));
        Assert.AreEqual(0, readinessResults[0].AdditionalNonStapleCount);

        var peanutMatch = readinessResults.First(r => r.Recipe.Id == slowPeanutBowl.Id);
        Assert.IsNotNull(peanutMatch.MissingNonStapleItems);
        Assert.IsTrue(
            peanutMatch.MissingNonStapleItems.Any(m =>
                m.FoodItemId == mozzarella.Id && m.Quantity == 8m && m.Unit == MeasurementUnit.Oz
            )
        );

        // Exclude Peanuts + MaxTotalTime 30 + CollectionId -> only Caprese Sub Pasta remains
        var filteredResp = await _client.PostAsJsonAsync(
            "/api/recipes/match-ingredients",
            new IngredientMatchRequest(
                FoodItemIds: [tomato.Id],
                ExcludeFoodItemIds: [peanut.Id],
                MaxTotalTimeMinutes: 30,
                CollectionId: col.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, filteredResp.StatusCode);
        var filtered = await filteredResp.Content.ReadFromJsonAsync<
            List<IngredientMatchResultDto>
        >();
        Assert.IsNotNull(filtered);
        Assert.HasCount(1, filtered);
        Assert.AreEqual(capresePasta.Id, filtered[0].Recipe.Id);
    }
}
