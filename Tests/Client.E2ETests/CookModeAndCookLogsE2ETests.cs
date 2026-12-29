using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class CookModeAndCookLogsE2ETests : E2ETestBase
{
    private static readonly byte[] ValidPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
    );

    private async Task CreateRecipeQuickAsync(
        string title,
        string ingredientName,
        string instruction,
        int baseServings = 4,
        int? timerMinutes = null,
        string? timerLabel = null
    )
    {
        await Page.GotoAsync($"{ServerUrl}/recipes/new");
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/new.*"));

        await Page.Locator("input[formcontrolname='title']").FillAsync(title);
        await Page.Locator("input[formcontrolname='baseServings']")
            .FillAsync(baseServings.ToString());
        await Page.Locator("input[formcontrolname='displayName']").First.FillAsync(ingredientName);
        await Page.Locator("input[formcontrolname='quantity']").First.FillAsync("2");
        await Page.Locator("[formcontrolname='instruction'] .step-instruction-editable")
            .First.FillAsync(instruction);

        if (timerMinutes.HasValue && !string.IsNullOrEmpty(timerLabel))
        {
            await Page.Locator(".add-timer-btn").First.ClickAsync();
            var timerDialog = Page.Locator("app-step-token-dialog");
            await Expect(timerDialog).ToBeVisibleAsync();
            await timerDialog
                .Locator("input[formcontrolname='minutes']")
                .FillAsync(timerMinutes.Value.ToString());
            await timerDialog.Locator("input[formcontrolname='label']").FillAsync(timerLabel);
            await timerDialog.Locator("button", new() { HasText = "Insert Token" }).ClickAsync();
            await Expect(timerDialog).ToHaveCountAsync(0);
        }

        await Page.Locator("button[type='submit']", new() { HasText = "Save Recipe" })
            .First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));
    }

    private async Task<string> CreateRecipeViaApiAsync(object payload)
    {
        return await Page.EvaluateAsync<string>(
            @"async (payload) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const res = await fetch('/api/recipes', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'Authorization': `Bearer ${token}`
                    },
                    body: JSON.stringify(payload)
                });
                if (!res.ok) throw new Error(`POST /api/recipes failed: ${res.status} ${await res.text()}`);
                const data = await res.json();
                return data.id;
            }",
            payload
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task CookMode_WakeLock_LiveScaling_StepNavigation_AndMultiTimers_CompletesAndLogsCook()
    {
        // 1. Install deterministic wake lock spy before loading page
        await Page.AddInitScriptAsync(
            @"
            Object.defineProperty(navigator, 'wakeLock', {
                value: {
                    request: async () => ({
                        released: false,
                        addEventListener: () => {},
                        removeEventListener: () => {},
                        release: async function() { this.released = true; }
                    })
                },
                configurable: true,
                writable: true
            });

            class MockSpeechRecognition {
                constructor() {
                    this.continuous = false;
                    this.interimResults = false;
                    this.lang = 'en-US';
                    this.onresult = null;
                    this.onerror = null;
                    this.onend = null;
                    this.onstart = null;
                }
                start() {
                    if (this.onstart) setTimeout(() => this.onstart(), 5);
                }
                stop() {
                    if (this.onend) setTimeout(() => this.onend(), 5);
                }
                abort() {
                    if (this.onend) setTimeout(() => this.onend(), 5);
                }
            }
            window.SpeechRecognition = MockSpeechRecognition;
            window.webkitSpeechRecognition = MockSpeechRecognition;


        "
        );

        var (username, _) = await RegisterAndLoginAsync();

        // 2. Create recipe with 2 ingredients and a step timer
        await Page.Locator("a[routerlink='/recipes/new']").First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/new.*"));

        var recipeTitle = $"Honey Garlic Chicken {Guid.NewGuid():N}"[..26];
        await Page.Locator("input[formcontrolname='title']").FillAsync(recipeTitle);
        await Page.Locator("input[formcontrolname='baseServings']").FillAsync("4");
        await Page.Locator("textarea[formcontrolname='description']")
            .FillAsync("Crisp pan-seared chicken in sweet and savory garlic glaze.");

        // Ingredient 1: Soy Sauce (2 tbsp)
        await Page.Locator("input[formcontrolname='displayName']").First.FillAsync("Soy Sauce");
        await Page.Locator("input[formcontrolname='quantity']").First.FillAsync("2");
        await Page.Locator("mat-select[formcontrolname='unit']").First.ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Tablespoon (tbsp)" })
            .First.ClickAsync();

        // Ingredient 2: Garlic (4 clove)
        await Page.Locator("button", new() { HasText = "Add Ingredient" }).ClickAsync();
        var secondIng = Page.Locator(".builder-item-card").Nth(1);
        await secondIng.Locator("input[formcontrolname='displayName']").FillAsync("Garlic");
        await secondIng.Locator("input[formcontrolname='quantity']").FillAsync("4");
        await secondIng.Locator("mat-select[formcontrolname='unit']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Clove" }).First.ClickAsync();

        // Step 1: Simmer sauce with inline ingredients and timer
        var step1Card = Page.Locator(".builder-list").Last.Locator(".builder-item-card").First;
        var step1Editable = step1Card.Locator(
            "[formcontrolname='instruction'] .step-instruction-editable"
        );
        await step1Editable.ClickAsync();
        await Page.Keyboard.TypeAsync("Simmer ");

        await step1Card.Locator(".add-ingredient-btn").ClickAsync();
        var tokenDialog = Page.Locator("app-step-token-dialog");
        await Expect(tokenDialog).ToBeVisibleAsync();
        await tokenDialog.Locator(".quick-chip-btn", new() { HasText = "Soy Sauce" }).ClickAsync();
        await tokenDialog.Locator("button", new() { HasText = "Insert Token" }).ClickAsync();
        await Expect(tokenDialog).ToHaveCountAsync(0);

        await Page.Keyboard.TypeAsync("with ");
        await step1Card.Locator(".add-ingredient-btn").ClickAsync();
        await Expect(tokenDialog).ToBeVisibleAsync();
        await tokenDialog.Locator(".quick-chip-btn", new() { HasText = "Garlic" }).ClickAsync();
        await tokenDialog.Locator("button", new() { HasText = "Insert Token" }).ClickAsync();
        await Expect(tokenDialog).ToHaveCountAsync(0);

        await Page.Keyboard.TypeAsync("until glaze forms ");

        // Add 15 min timer inline to Step 1
        await step1Card.Locator(".add-timer-btn").ClickAsync();
        await Expect(tokenDialog).ToBeVisibleAsync();
        await tokenDialog.Locator("input[formcontrolname='minutes']").FillAsync("15");
        await tokenDialog.Locator("input[formcontrolname='label']").FillAsync("Simmer glaze");
        await tokenDialog.Locator("button", new() { HasText = "Insert Token" }).ClickAsync();
        await Expect(tokenDialog).ToHaveCountAsync(0);

        // Step 2: Finish and serve
        await Page.GetByRole(AriaRole.Button, new() { Name = "Add Step", Exact = true })
            .ClickAsync();
        await Page.Locator("[formcontrolname='instruction'] .step-instruction-editable")
            .Nth(1)
            .FillAsync("Garnish with scallions and serve hot.");

        await Page.Locator("button[type='submit']", new() { HasText = "Save Recipe" })
            .First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));

        // 3. Launch Cook Mode
        var startCookingBtn = Page.Locator("button.start-cooking-btn");
        await Expect(startCookingBtn).ToBeVisibleAsync();
        await startCookingBtn.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+/cook.*"));

        // Verify Wake Lock Pill is active
        var wakeLockPill = Page.Locator(".wake-lock-pill");
        await Expect(wakeLockPill).ToBeVisibleAsync();
        await Expect(wakeLockPill).ToContainTextAsync("Screen Awake");

        // Verify Voice Narration Pill is visible and toggles persistence
        var narrationPill = Page.Locator(".narration-pill-btn");
        await Expect(narrationPill).ToBeVisibleAsync();
        await Expect(narrationPill).ToContainTextAsync("Voice OFF");

        // Click to enable voice narration
        await narrationPill.ClickAsync();
        await Expect(narrationPill).ToContainTextAsync("Voice ON");
        await Expect(narrationPill).ToHaveClassAsync(new Regex(".*is-active.*"));

        // Verify local storage persistence
        var isPersistedEnabled = await Page.EvaluateAsync<string>(
            "() => localStorage.getItem('local-roast:cook-narration-enabled')"
        );
        Assert.AreEqual("true", isPersistedEnabled);

        // Verify Step Card has manual read aloud button
        var stepSpeakBtn = Page.Locator(".step-speak-btn");
        await Expect(stepSpeakBtn).ToBeVisibleAsync();
        await stepSpeakBtn.ClickAsync();

        // Verify Voice Control Pill is visible and toggles persistence
        var voiceControlPill = Page.Locator(".voice-control-pill-btn");
        await Expect(voiceControlPill).ToBeVisibleAsync();
        await Expect(voiceControlPill).ToContainTextAsync("Mic OFF");

        // Click to enable voice control
        await voiceControlPill.ClickAsync();
        await Expect(voiceControlPill).ToContainTextAsync("Mic ON");
        await Expect(voiceControlPill).ToHaveClassAsync(new Regex(".*is-active.*"));

        var isVoicePersistedEnabled = await Page.EvaluateAsync<string>(
            "() => localStorage.getItem('local-roast:cook-voice-control-enabled')"
        );
        Assert.AreEqual("true", isVoicePersistedEnabled);

        // Verify voice feedback strip is visible
        var feedbackStrip = Page.Locator(".voice-feedback-strip");
        await Expect(feedbackStrip).ToBeVisibleAsync();

        // Toggle voice control back off
        await voiceControlPill.ClickAsync();
        await Expect(voiceControlPill).ToContainTextAsync("Mic OFF");
        await Expect(voiceControlPill).Not.ToHaveClassAsync(new Regex(".*is-active.*"));

        var isVoicePersistedDisabled = await Page.EvaluateAsync<string>(
            "() => localStorage.getItem('local-roast:cook-voice-control-enabled')"
        );
        Assert.AreEqual("false", isVoicePersistedDisabled);

        // Verify Step 1 is active
        await Expect(Page.Locator(".step-counter")).ToContainTextAsync("Step 1 of 2");

        // Verify pinned ingredients at 4 servings
        var ingredientsPane = Page.Locator(".cook-ingredients-pane");
        var soySauce = ingredientsPane.Locator(".ingredient-item", new() { HasText = "Soy Sauce" });
        var garlic = ingredientsPane.Locator(".ingredient-item", new() { HasText = "Garlic" });
        await Expect(soySauce.Locator(".item-qty")).ToHaveTextAsync("2 tbsp");
        await Expect(garlic.Locator(".item-qty")).ToHaveTextAsync("4 cloves");

        // 4. Live scaling: scale to 2x (8 servings)
        await Page.Locator(".mult-chip", new() { HasText = "2x" }).ClickAsync();
        await Expect(soySauce.Locator(".item-qty")).ToHaveTextAsync("1/4 cup");
        await Expect(garlic.Locator(".item-qty")).ToHaveTextAsync("8 cloves");

        // Toggle to Metric
        await Page.Locator("mat-button-toggle[value='Metric'] button").ClickAsync();
        await Expect(soySauce.Locator(".item-qty")).ToContainTextAsync("ml");

        // 5. Multi-timer Engine
        // Start Step 1's timer ("Simmer glaze")
        var stepTimerBtn = Page.Locator("button.start-step-timer-btn").First;
        await Expect(stepTimerBtn).ToBeVisibleAsync();
        await stepTimerBtn.ClickAsync();

        // Verify floating timer tray is visible
        var timerTray = Page.Locator(".floating-timer-tray");
        await Expect(timerTray).ToBeVisibleAsync();
        await Expect(timerTray).ToContainTextAsync("Simmer glaze");

        // Add a custom timer (+ Custom Timer)
        await Page.Locator("button.custom-timer-toggle-btn").ClickAsync();
        var customForm = Page.Locator(".custom-timer-form");
        await Expect(customForm).ToBeVisibleAsync();
        await customForm.Locator("input.custom-timer-input").FillAsync("Toast sesame");
        await customForm.Locator("input.custom-timer-mins").FillAsync("1");
        await customForm.Locator("button.start-custom-btn").ClickAsync();

        // Verify 2 active timer cards in tray
        var timerCards = timerTray.Locator(".timer-card");
        await Expect(timerCards).ToHaveCountAsync(2);

        // Bump "Simmer glaze" timer by +1m
        var simmerCard = timerTray.Locator(".timer-card", new() { HasText = "Simmer glaze" });
        await simmerCard.Locator("button.bump-btn").ClickAsync();

        // Pause and Resume "Simmer glaze"
        await simmerCard.Locator("button[aria-label='Pause timer']").ClickAsync();
        await Expect(simmerCard).ToHaveClassAsync(new Regex(".*is-paused.*"));
        await simmerCard.Locator("button[aria-label='Resume timer']").ClickAsync();
        await Expect(simmerCard).Not.ToHaveClassAsync(new Regex(".*is-paused.*"));

        // Dismiss "Toast sesame" timer
        var sesameCard = timerTray.Locator(".timer-card", new() { HasText = "Toast sesame" });
        await sesameCard.Locator("button.dismiss-btn").ClickAsync();
        await Expect(timerTray.Locator(".timer-card")).ToHaveCountAsync(1);

        // 6. Navigate to Step 2 using keyboard ArrowRight
        await Page.Keyboard.PressAsync("ArrowRight");
        await Expect(Page.Locator(".step-counter")).ToContainTextAsync("Step 2 of 2");

        // Toggle narration back off and verify persistence
        await narrationPill.ClickAsync();
        await Expect(narrationPill).ToContainTextAsync("Voice OFF");
        await Expect(narrationPill).Not.ToHaveClassAsync(new Regex(".*is-active.*"));
        var isPersistedDisabled = await Page.EvaluateAsync<string>(
            "() => localStorage.getItem('local-roast:cook-narration-enabled')"
        );
        Assert.AreEqual("false", isPersistedDisabled);

        // Final step button reads "Finish & Log Cook"
        var finishBtn = Page.Locator("button.next-btn");
        await Expect(finishBtn).ToContainTextAsync("Finish & Log Cook");
        await finishBtn.ClickAsync();

        // 7. Complete Cook Log Dialog
        var cookDialog = Page.Locator("app-cook-log-dialog");
        await Expect(cookDialog).ToBeVisibleAsync();

        // 5 Star rating
        await cookDialog.Locator("button[aria-label='5 stars']").ClickAsync();

        // Notes
        await cookDialog
            .Locator("textarea[formcontrolname='notes']")
            .FillAsync("Doubled the lime zest and seared 2 mins longer");

        // Upload dish photo
        await cookDialog
            .Locator("input[type='file']")
            .SetInputFilesAsync(
                new FilePayload
                {
                    Name = "dish.png",
                    MimeType = "image/png",
                    Buffer = ValidPngBytes,
                }
            );
        await Expect(cookDialog.Locator(".photo-preview-card")).ToBeVisibleAsync();

        // Submit
        await cookDialog.Locator("button.submit-btn").ClickAsync();
        await Expect(cookDialog).Not.ToBeVisibleAsync();

        // 8. Assertions on Recipe Detail Page
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));

        // Stats strip shows Cooked 1x
        await Expect(Page.Locator(".stat-pill:has-text('Cooked')")).ToContainTextAsync("1x");

        // Latest tweak banner at top of recipe
        var tweakBanner = Page.Locator(".latest-tweak-banner");
        await Expect(tweakBanner).ToBeVisibleAsync();
        await Expect(tweakBanner)
            .ToContainTextAsync("Doubled the lime zest and seared 2 mins longer");

        // Cook history section
        var historySection = Page.Locator(".cook-history-section");
        await Expect(historySection).ToBeVisibleAsync();
        await Expect(historySection).ToContainTextAsync(username);
        await Expect(historySection.Locator("img.log-thumb-img")).ToBeVisibleAsync();

        // Cook history card actions are grouped inside an overflow menu
        await historySection.Locator(".cook-log-menu-btn").First.ClickAsync();
        await Expect(Page.Locator("button.edit-log-btn")).ToBeVisibleAsync();
        await Expect(Page.Locator("button.delete-log-btn")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task CookLogs_SearchByTweakNote_ForgottenFavoritesFilter_MealPlanStartCooking_AndPublicShareOptIn()
    {
        var (username, email) = await RegisterAndLoginAsync();

        // 1. Create Recipe A: "Sunday Beef Bourguignon"
        var bourguignonTitle = $"Beef Bourguignon {Guid.NewGuid():N}"[..24];
        await CreateRecipeQuickAsync(
            bourguignonTitle,
            "Beef Chuck",
            "Brown beef thoroughly and simmer with red wine.",
            4
        );

        var urlA = Page.Url;
        var matchA = Regex.Match(urlA, @"/recipes/([a-f0-9-]+)$");
        Assert.IsTrue(matchA.Success, "Expected recipe A URL to contain GUID.");
        var recipeAId = matchA.Groups[1].Value;

        // Seed two older cook logs on Recipe A via authenticated fetch
        await Page.EvaluateAsync(
            @"async (args) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = { 'Content-Type': 'application/json' };
                if (token) headers['Authorization'] = `Bearer ${token}`;

                const res1 = await fetch(`/api/recipes/${args.id}/cook-logs`, {
                    method: 'POST',
                    headers,
                    body: JSON.stringify({
                        cookedAt: args.cookedAt1,
                        rating: 5,
                        notes: 'Secret splash of aged balsamic',
                        servingsMade: 4
                    })
                });
                if (!res1.ok) throw new Error(`Failed to create log 1: ${res1.status} ${await res1.text()}`);

                const res2 = await fetch(`/api/recipes/${args.id}/cook-logs`, {
                    method: 'POST',
                    headers,
                    body: JSON.stringify({
                        cookedAt: args.cookedAt2,
                        rating: 4,
                        notes: 'Great with mushrooms',
                        servingsMade: 4
                    })
                });
                if (!res2.ok) throw new Error(`Failed to create log 2: ${res2.status} ${await res2.text()}`);
            }",
            new
            {
                id = recipeAId,
                cookedAt1 = DateTimeOffset.UtcNow.AddDays(-80).ToString("o"),
                cookedAt2 = DateTimeOffset.UtcNow.AddDays(-70).ToString("o"),
            }
        );

        // 2. Create Recipe B: "Quick Weeknight Quesadillas" (Cooked today)
        var quesadillasTitle = $"Quesadillas {Guid.NewGuid():N}"[..20];
        await CreateRecipeQuickAsync(
            quesadillasTitle,
            "Tortillas",
            "Warm tortillas with cheese and fold.",
            4
        );

        var urlB = Page.Url;
        var matchB = Regex.Match(urlB, @"/recipes/([a-f0-9-]+)$");
        Assert.IsTrue(matchB.Success, "Expected recipe B URL to contain GUID.");
        var recipeBId = matchB.Groups[1].Value;

        // Seed cook log for today on Recipe B
        await Page.EvaluateAsync(
            @"async (args) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = { 'Content-Type': 'application/json' };
                if (token) headers['Authorization'] = `Bearer ${token}`;

                const res = await fetch(`/api/recipes/${args.id}/cook-logs`, {
                    method: 'POST',
                    headers,
                    body: JSON.stringify({
                        cookedAt: args.cookedAt,
                        rating: 5,
                        notes: 'Quick dinner',
                        servingsMade: 4
                    })
                });
                if (!res.ok) throw new Error(`Failed to create log for B: ${res.status} ${await res.text()}`);
            }",
            new { id = recipeBId, cookedAt = DateTimeOffset.UtcNow.ToString("o") }
        );

        // 3. Test Global Search matches cook notes
        await Page.Keyboard.PressAsync("Control+k");
        var searchDialog = Page.Locator("app-global-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();

        var searchInput = searchDialog.Locator("input.dialog-search-input");
        await searchInput.FillAsync("aged balsamic");

        // Expect Beef Bourguignon to appear in search results
        var resultItem = searchDialog.Locator(".result-item", new() { HasText = bourguignonTitle });
        await Expect(resultItem).ToBeVisibleAsync();

        // Close search dialog
        await Page.Keyboard.PressAsync("Escape");
        await Expect(searchDialog).Not.ToBeVisibleAsync();

        // 4. Test Forgotten Favorites Filter in Cookbook
        await Page.GotoAsync($"{ServerUrl}/recipes");
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes.*"));

        // Toggle Forgotten Favorites pill
        await Page.Locator("button.filter-toggle-btn").ClickAsync();
        var forgottenPill = Page.Locator("button[aria-label='Filter by forgotten favorites']");
        await Expect(forgottenPill).ToBeVisibleAsync();
        await forgottenPill.ClickAsync();

        // Beef Bourguignon (cooked 70+ days ago, rated 4.5) is shown
        var recipeCardA = Page.Locator(
            "mat-card.recipe-card",
            new() { HasText = bourguignonTitle }
        );
        await Expect(recipeCardA).ToBeVisibleAsync();

        // Quesadillas (cooked today) is excluded
        var recipeCardB = Page.Locator(
            "mat-card.recipe-card",
            new() { HasText = quesadillasTitle }
        );
        await Expect(recipeCardB).Not.ToBeVisibleAsync();

        // Toggle off
        await forgottenPill.ClickAsync();

        // 5. Schedule Quesadillas onto Meal Plan and Launch Cook Mode with pre-scaled servings
        await Page.GotoAsync($"{ServerUrl}/recipes/{recipeBId}");
        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Plan meal']").ClickAsync();

        var planDialog = Page.Locator("mat-dialog-container");
        await Expect(planDialog).ToBeVisibleAsync();

        // Increase servings from 4 to 8
        var incBtn = planDialog.Locator("button[aria-label='Increase servings']");
        await incBtn.ClickAsync();
        await incBtn.ClickAsync();
        await incBtn.ClickAsync();
        await incBtn.ClickAsync();

        // Plan meal
        await planDialog
            .Locator("button[color='primary']", new() { HasText = "Plan Meal" })
            .ClickAsync();
        await Expect(planDialog).Not.ToBeVisibleAsync();

        // Navigate to Meal Plan
        await Page.GotoAsync($"{ServerUrl}/meal-plan");
        await Expect(Page).ToHaveURLAsync(new Regex(".*/meal-plan.*"));

        // Click 1-tap Start Cooking button on Today's scheduled card
        var startCookingMealBtn = Page.Locator("button.start-cooking-meal-btn").First;
        await Expect(startCookingMealBtn).ToBeVisibleAsync();
        await startCookingMealBtn.ClickAsync();

        // Verify Cook Mode loaded with 8 servings
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+/cook.*"));
        await Expect(Page.Locator(".servings-val")).ToContainTextAsync("8");

        // 6. Test Public Share Link Privacy Boundary
        await Page.GotoAsync($"{ServerUrl}/recipes/{recipeAId}");

        // Create share link WITHOUT cook logs
        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Share recipe']").ClickAsync();
        var shareDialog = Page.Locator("app-recipe-share-dialog");
        await Expect(shareDialog).ToBeVisibleAsync();

        await shareDialog.Locator("input[formcontrolname='label']").FillAsync("Public No Logs");
        await shareDialog.Locator("button[aria-label='Create share link']").ClickAsync();

        var linkNoLogs = shareDialog.Locator(".link-card", new() { HasText = "Public No Logs" });
        await Expect(linkNoLogs).ToBeVisibleAsync();
        await linkNoLogs.Locator(".link-actions-menu-btn").ClickAsync();
        var urlNoLogs = await Page.Locator("a[aria-label='Open public view in new tab']")
            .GetAttributeAsync("href");
        await Page.Keyboard.PressAsync("Escape");
        Assert.IsNotNull(urlNoLogs);

        // Create share link WITH cook logs
        await shareDialog.Locator("input[formcontrolname='label']").FillAsync("Public With Logs");
        await shareDialog.Locator("mat-checkbox[formcontrolname='includeCookLogs']").ClickAsync();
        await shareDialog.Locator("button[aria-label='Create share link']").ClickAsync();

        var linkWithLogs = shareDialog.Locator(
            ".link-card",
            new() { HasText = "Public With Logs" }
        );
        await Expect(linkWithLogs).ToBeVisibleAsync();
        await linkWithLogs.Locator(".link-actions-menu-btn").ClickAsync();
        var urlWithLogs = await Page.Locator("a[aria-label='Open public view in new tab']")
            .GetAttributeAsync("href");
        await Page.Keyboard.PressAsync("Escape");
        Assert.IsNotNull(urlWithLogs);

        // 7. Verify in isolated unauthenticated context
        var (anonContext, anonPage) = await CreateIsolatedPageAsync("anonymous");
        try
        {
            // Link without logs: notes section is hidden and tweak note does not leak
            await anonPage.GotoAsync(urlNoLogs);
            await Expect(anonPage.Locator(".recipe-title")).ToContainTextAsync(bourguignonTitle);
            await Expect(anonPage.Locator(".public-cook-notes-section")).Not.ToBeVisibleAsync();

            var contentNoLogs = await anonPage.ContentAsync();
            Assert.DoesNotContain(
                "Secret splash of aged balsamic",
                contentNoLogs,
                "Private notes must not leak when includeCookLogs is false."
            );

            // Link with logs: notes section is visible and contains tweak note, but ZERO user attribution
            await anonPage.GotoAsync(urlWithLogs);
            await Expect(anonPage.Locator(".recipe-title")).ToContainTextAsync(bourguignonTitle);

            var notesSection = anonPage.Locator(".public-cook-notes-section");
            await Expect(notesSection).ToBeVisibleAsync();
            await Expect(notesSection).ToContainTextAsync("Secret splash of aged balsamic");

            var contentWithLogs = await anonPage.ContentAsync();
            Assert.DoesNotContain(
                username,
                contentWithLogs,
                "Chef username must not leak in public view."
            );
            Assert.DoesNotContain(
                email,
                contentWithLogs,
                "Chef email must not leak in public view."
            );
        }
        finally
        {
            // Managed by E2ETestBase cleanup
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task CookMode_MobileViewport_360px_FullScreenSteps_IngredientsDrawer_AndTimerTray_ZeroOverflow()
    {
        // Set mobile viewport to 360x640 (standard Android phone)
        await Page.SetViewportSizeAsync(360, 640);

        await RegisterAndLoginAsync();

        var title = $"Campfire Skillet {Guid.NewGuid():N}"[..22];
        await CreateRecipeQuickAsync(
            title,
            "Baby Potatoes",
            "Dice potatoes and pan fry in seasoned butter.",
            2,
            timerMinutes: 10,
            timerLabel: "Fry potatoes"
        );

        // Launch Cook Mode
        var startCookingBtn = Page.Locator("button.start-cooking-btn");
        await Expect(startCookingBtn).ToBeVisibleAsync();
        await startCookingBtn.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+/cook.*"));

        // Check zero horizontal overflow on initial load
        var initialOverflow = await Page.EvaluateAsync<bool>(
            @"() => document.documentElement.scrollWidth > document.documentElement.clientWidth"
        );
        Assert.IsFalse(
            initialOverflow,
            "Cook Mode initial view at 360px must have zero horizontal overflow."
        );

        // Open mobile ingredients drawer
        var openDrawerBtn = Page.Locator("button.mobile-ingredients-btn");
        await Expect(openDrawerBtn).ToBeVisibleAsync();
        await openDrawerBtn.ClickAsync();

        var mobileDrawer = Page.Locator(".mobile-ingredients-drawer");
        await Expect(mobileDrawer).ToBeVisibleAsync();

        // Check off ingredient
        var firstItem = mobileDrawer.Locator(".ingredient-item").First;
        await firstItem.ClickAsync();
        await Expect(firstItem).ToHaveClassAsync(new Regex(".*is-checked.*"));

        // Close drawer via Material drawer backdrop (click exposed left scrim outside drawer)
        var backdropBtn = Page.Locator(".mat-drawer-backdrop.mat-drawer-shown");
        await backdropBtn.ClickAsync(
            new()
            {
                Position = new() { X = 12, Y = 120 },
            }
        );
        await Expect(mobileDrawer).Not.ToBeVisibleAsync();

        // Start step timer
        var timerBtn = Page.Locator("button.start-step-timer-btn").First;
        await Expect(timerBtn).ToBeVisibleAsync();
        await timerBtn.ClickAsync();

        // Verify timer tray visible
        var timerTray = Page.Locator(".floating-timer-tray");
        await Expect(timerTray).ToBeVisibleAsync();

        // Check zero horizontal overflow with active timer tray at 360px
        var timerOverflow = await Page.EvaluateAsync<bool>(
            @"() => document.documentElement.scrollWidth > document.documentElement.clientWidth"
        );
        Assert.IsFalse(
            timerOverflow,
            "Cook Mode with active floating timer tray at 360px must have zero horizontal overflow."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task CookMode_TimerSurvivesReload_DetailTimerStarts_Step0AndMultiDishWork()
    {
        await RegisterAndLoginAsync();

        var dishATitle = $"Sheet Pan Salmon {Guid.NewGuid():N}"[..22];
        var dishBTitle = $"Herb Rice Pilaf {Guid.NewGuid():N}"[..21];

        var dishAId = await CreateRecipeViaApiAsync(
            new
            {
                title = dishATitle,
                baseServings = 4,
                ingredients = new object[]
                {
                    new
                    {
                        displayName = "Salmon Fillets",
                        quantity = 4,
                        unit = "Whole",
                        preparationNote = "patted dry",
                    },
                },
                steps = new object[]
                {
                    new
                    {
                        instruction = "Preheat oven to ||{\"type\":\"temperature\",\"fahrenheit\":425}|| and roast for ||{\"type\":\"timer\",\"seconds\":720,\"label\":\"Roast Salmon\"}||.",
                        timers = new object[]
                        {
                            new { durationSeconds = 720, label = "Roast Salmon" },
                        },
                    },
                    new { instruction = "Serve immediately with lemon." },
                },
            }
        );

        var dishBId = await CreateRecipeViaApiAsync(
            new
            {
                title = dishBTitle,
                baseServings = 2,
                ingredients = new object[]
                {
                    new
                    {
                        displayName = "Jasmine Rice",
                        quantity = 1,
                        unit = "Cup",
                    },
                },
                steps = new object[]
                {
                    new { instruction = "Rinse rice and simmer covered." },
                    new { instruction = "Fluff with a fork." },
                },
            }
        );

        // 1. Recipe Detail: click step timer badge to start a survivable timer
        await Page.GotoAsync($"{ServerUrl}/recipes/{dishAId}");
        var detailTimerBtn = Page.Locator("[data-testid='detail-step-timer-btn']").First;
        await Expect(detailTimerBtn).ToBeVisibleAsync();
        await detailTimerBtn.ClickAsync();

        var navTimerPill = Page.Locator(".top-bar .active-timer-nav-pill");
        await Expect(navTimerPill).ToBeVisibleAsync();
        await Expect(navTimerPill).ToContainTextAsync("Roast Salmon");

        // Reload full browser page -> timer survives via localStorage + server sync
        await Page.ReloadAsync();
        await Expect(navTimerPill).ToBeVisibleAsync();
        await Expect(navTimerPill).ToContainTextAsync("Roast Salmon");

        // 2. Open Multi-Dish Cook Mode with Step 0 Mise en Place
        await Page.GotoAsync(
            $"{ServerUrl}/recipes/{dishAId}/cook?dishes={dishAId},{dishBId}&servingsMap={dishAId}:6,{dishBId}:4"
        );

        var dishTabs = Page.Locator("[data-testid='dish-tab']");
        await Expect(dishTabs).ToHaveCountAsync(2);
        await Expect(Page.Locator(".servings-val")).ToContainTextAsync("6");

        // Open Step 0 Mise en Place
        var prepBtn = Page.Locator("[data-testid='prep-step-btn']");
        await Expect(prepBtn).ToBeVisibleAsync();
        await prepBtn.ClickAsync();

        var prepCard = Page.Locator("[data-testid='cook-prep-card']");
        await Expect(prepCard).ToBeVisibleAsync();
        await Expect(prepCard).ToContainTextAsync("425°F");
        await Expect(prepCard).ToContainTextAsync("patted dry");

        await Page.Locator("[data-testid='begin-step-one-btn']").ClickAsync();
        await Expect(Page.Locator(".cook-step-card")).ToBeVisibleAsync();

        // Switch to second dish tab and verify its servings and steps load cleanly
        await dishTabs.Nth(1).ClickAsync();
        await Expect(Page.Locator(".recipe-title")).ToContainTextAsync(dishBTitle);
        await Expect(Page.Locator(".servings-val")).ToContainTextAsync("4");
        await Expect(Page.Locator(".cook-step-card"))
            .ToContainTextAsync("Rinse rice and simmer covered.");
    }
}
