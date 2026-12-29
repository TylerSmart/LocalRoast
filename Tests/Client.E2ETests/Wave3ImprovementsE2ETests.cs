using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Wave3ImprovementsE2ETests : E2ETestBase
{
    public override BrowserNewContextOptions ContextOptions()
    {
        var options = base.ContextOptions();
        options.ServiceWorkers = ServiceWorkerPolicy.Block;
        return options;
    }

    private async Task AssertNoHorizontalOverflowAsync(string pageLabel)
    {
        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, $"{pageLabel} must not horizontally overflow at 360px width.");
        await Page.SetViewportSizeAsync(1280, 900);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item8_MealPlanCarryover_PrepBanner_CompletionToggle_LeftoversNextDay_AndQuickSchedule()
    {
        await RegisterAndLoginAsync();

        var uid = Guid.NewGuid().ToString("N")[..8];
        var ribsTitle = $"Overnight Ribs {uid}";
        var pastaTitle = $"Weeknight Pasta {uid}";

        await Page.EvaluateAsync<JsonElement>(
            """
            async ({ ribsTitle, pastaTitle }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${token}`
                };
                const post = async (url, body) => {
                    const res = await fetch(url, { method: 'POST', headers, body: JSON.stringify(body) });
                    if (!res.ok) throw new Error(`${url} failed: ${res.status} ${await res.text()}`);
                    return await res.json();
                };
                const toIso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

                const now = new Date();
                const tomorrow = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1);
                const lastSunday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - now.getDay() - 7);

                const ribs = await post('/api/recipes', {
                    title: ribsTitle,
                    baseServings: 4,
                    ingredients: [{ displayName: 'Short Ribs', quantity: 2, unit: 'Lb' }],
                    steps: [{ stepNumber: 1, instruction: 'Marinate beef ribs overnight in red wine.' }]
                });

                const pasta = await post('/api/recipes', {
                    title: pastaTitle,
                    baseServings: 4,
                    ingredients: [{ displayName: 'Dry Pasta', quantity: 1, unit: 'Lb' }],
                    steps: [{ stepNumber: 1, instruction: 'Boil pasta for 10 minutes.' }]
                });

                await post('/api/meal-plans/entries', {
                    entryType: 'Recipe',
                    isOnDeck: false,
                    scheduledDate: toIso(tomorrow),
                    slot: 'Dinner',
                    recipeId: ribs.id,
                    targetServings: 4
                });

                await post('/api/meal-plans/entries', {
                    entryType: 'Recipe',
                    isOnDeck: true,
                    weekStartDate: toIso(lastSunday),
                    recipeId: pasta.id,
                    targetServings: 4
                });

                return { ribsId: ribs.id, pastaId: pasta.id };
            }
            """,
            new { ribsTitle, pastaTitle }
        );

        await Page.GotoAsync($"{ServerUrl}/meal-plan");
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Meal Plan");

        // 1. Prep tonight banner visible + dismiss persists across reload
        var prepBanner = Page.GetByTestId("prep-tonight-banner");
        await Expect(prepBanner).ToBeVisibleAsync();
        await Expect(prepBanner).ToContainTextAsync(ribsTitle);
        await Expect(prepBanner).ToContainTextAsync("Marinate");
        await Page.GetByTestId("dismiss-prep-banner-btn").ClickAsync();
        await Expect(prepBanner).ToHaveCountAsync(0);

        await Page.ReloadAsync();
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Meal Plan");
        await Expect(Page.GetByTestId("prep-tonight-banner")).ToHaveCountAsync(0);

        // 2. Carryover On-Deck banner -> roll over to this week
        var carryoverBanner = Page.GetByTestId("ondeck-carryover-banner");
        await Expect(carryoverBanner).ToBeVisibleAsync();
        await Expect(carryoverBanner).ToContainTextAsync("1 On-Deck meal(s)");
        await Page.GetByTestId("rollover-ondeck-btn").ClickAsync();
        await Expect(carryoverBanner).ToHaveCountAsync(0);

        var ondeckCard = Page.Locator(
            ".ondeck-sidebar .ondeck-card",
            new() { HasText = pastaTitle }
        );
        await Expect(ondeckCard).ToBeVisibleAsync();

        // 3. Templates menu available in Next 7 Days view
        await Page.Locator("button[aria-label='More meal plan actions']").ClickAsync();
        await Expect(Page.Locator("button[aria-label='Manage reusable week templates']"))
            .ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");

        // 4. 2-Tap Quick Schedule dialog onto Today's Dinner
        await ondeckCard.GetByTestId("quick-schedule-btn").ClickAsync();
        var quickDialog = Page.Locator("app-quick-schedule-dialog");
        await Expect(quickDialog).ToBeVisibleAsync();
        await quickDialog.Locator("[data-testid='quick-schedule-day-btn'].is-today").ClickAsync();
        await quickDialog
            .GetByTestId("quick-schedule-slot-btn")
            .Filter(new() { HasText = "Dinner" })
            .ClickAsync();
        await Expect(quickDialog).ToHaveCountAsync(0);

        var todayCol = Page.Locator(".day-column.is-today");
        var scheduledPastaCard = todayCol.Locator(
            ".meal-entry-card",
            new() { HasText = pastaTitle }
        );
        await Expect(scheduledPastaCard).ToBeVisibleAsync();

        // 5. Completion toggle marks card completed
        await scheduledPastaCard.GetByTestId("toggle-meal-complete-btn").ClickAsync();
        await Expect(scheduledPastaCard).ToHaveClassAsync(new Regex(".*is-completed.*"));
        await Expect(scheduledPastaCard.GetByTestId("meal-completed-icon")).ToBeVisibleAsync();

        // 6. Quick Leftovers Next Day (+Lunch)
        await scheduledPastaCard.Locator("button.entry-menu-btn").ClickAsync();
        await Page.GetByTestId("quick-leftovers-next-day-btn").ClickAsync();
        await Expect(
                Page.Locator(".meal-entry-card", new() { HasText = $"Leftovers: {pastaTitle}" })
            )
            .ToBeVisibleAsync();

        await AssertNoHorizontalOverflowAsync("Meal Plan (Wave 3)");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item9_EditableServings_ReverseScale_PanScaler_ForkVariations_Tweaks_CoverPromotion_AndCookJournal()
    {
        await RegisterAndLoginAsync();

        var uid = Guid.NewGuid().ToString("N")[..8];
        var brownieTitle = $"Classic Brownies {uid}";
        const string tweakNote = "Add espresso powder next time.";

        var seeded = await Page.EvaluateAsync<JsonElement>(
            """
            async ({ brownieTitle, tweakNote }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const authHeaders = { 'Authorization': `Bearer ${token}` };
                const jsonHeaders = { ...authHeaders, 'Content-Type': 'application/json' };

                const post = async (url, body) => {
                    const res = await fetch(url, { method: 'POST', headers: jsonHeaders, body: JSON.stringify(body) });
                    if (!res.ok) throw new Error(`${url} failed: ${res.status} ${await res.text()}`);
                    return await res.json();
                };

                const recipe = await post('/api/recipes', {
                    title: brownieTitle,
                    baseServings: 4,
                    yieldDisplay: '16 brownies',
                    description: 'Fudgy chocolate brownies.',
                    ingredients: [
                        { displayName: 'Dark Chocolate', quantity: 8, unit: 'Oz' }
                    ],
                    steps: [
                        { stepNumber: 1, instruction: 'Bake batter in an 8x8 square pan for 25 minutes.' }
                    ]
                });

                const pngBase64 = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=';
                const bin = atob(pngBase64);
                const bytes = new Uint8Array(bin.length);
                for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
                const form = new FormData();
                form.append('file', new Blob([bytes], { type: 'image/png' }), 'brownie.png');
                const upRes = await fetch('/api/media/cook-log-photo', {
                    method: 'POST',
                    headers: authHeaders,
                    body: form
                });
                if (!upRes.ok) throw new Error(`upload failed: ${upRes.status}`);
                const uploaded = await upRes.json();

                await post(`/api/recipes/${recipe.id}/cook-logs`, {
                    rating: 5,
                    servingsMade: 4,
                    notes: tweakNote,
                    photoImagePath: uploaded.photoImagePath,
                    photoThumbnailPath: uploaded.photoThumbnailPath
                });

                return { recipeId: recipe.id };
            }
            """,
            new { brownieTitle, tweakNote }
        );

        var recipeId = seeded.GetProperty("recipeId").GetString()!;

        await Page.GotoAsync($"{ServerUrl}/recipes/{recipeId}");
        await Expect(Page.Locator(".recipe-title")).ToContainTextAsync(brownieTitle);

        // 1. Editable exact servings & live scaled yield pill
        await Page.Locator(".servings-display").ClickAsync();
        var servingsInput = Page.GetByTestId("servings-number-input");
        await Expect(servingsInput).ToBeVisibleAsync();
        await servingsInput.FillAsync("2");
        await servingsInput.PressAsync("Enter");
        await Expect(Page.Locator(".servings-display")).ToContainTextAsync("2");
        await Expect(Page.GetByTestId("scaled-yield-pill")).ToContainTextAsync("8 brownies");

        // 2. Reverse-scale by ingredient (12 oz vs 8 oz => 1.5x => 6 servings)
        await Page.GetByTestId("scale-by-ingredient-btn").ClickAsync();
        await Page.GetByTestId("reverse-scale-qty-input").FillAsync("12");
        await Page.GetByTestId("apply-reverse-scale-btn").ClickAsync();
        await Expect(Page.Locator(".servings-display")).ToContainTextAsync("6");

        // 3. Baking pan scaler banner
        var panBanner = Page.GetByTestId("baking-pan-scaler-banner");
        await Expect(panBanner).ToBeVisibleAsync();
        await Page.GetByTestId("pan-target-select").ClickAsync();
        await Expect(Page.Locator(".mat-mdc-select-panel")).ToBeVisibleAsync();
        await Page.Locator("mat-option", new() { HasText = "9×13" }).First.ClickAsync();
        await Expect(Page.Locator(".mat-mdc-select-panel")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("pan-multiplier-hint")).ToBeVisibleAsync();
        await Page.GetByTestId("apply-pan-scale-btn").ClickAsync();

        // 4. Promote cook log photo to cover
        await Page.Locator("button.cook-log-menu-btn").First.ClickAsync();
        await Page.GetByTestId("promote-cook-log-photo-btn").ClickAsync();
        await Expect(Page.Locator("img.recipe-hero-image")).ToBeVisibleAsync();

        // 5. Apply tweak note to recipe via Recipe Editor
        await Page.Locator("button.cook-log-menu-btn").First.ClickAsync();
        await Page.GetByTestId("apply-tweak-to-recipe-btn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($".*/recipes/{recipeId}/edit\\?tweakLogId=.*"));
        var tweakBar = Page.GetByTestId("apply-tweak-notes-bar");
        await Expect(tweakBar).ToBeVisibleAsync();
        await Expect(tweakBar).ToContainTextAsync(tweakNote);
        await Page.GetByTestId("append-tweak-to-description-btn").ClickAsync();
        await Page.Locator("button[type='button'][aria-label='Save recipe']").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($".*/recipes/{recipeId}$"));
        await Expect(Page.Locator("app-recipe-description")).ToContainTextAsync(tweakNote);

        // 6. Fork recipe variation & navigate lineage links
        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.GetByTestId("fork-recipe-btn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($".*/recipes/(?!{recipeId}$)[a-f0-9-]+$"));
        var parentLink = Page.GetByTestId("parent-recipe-link");
        await Expect(parentLink).ToBeVisibleAsync();
        await Expect(parentLink).ToContainTextAsync(brownieTitle);
        await parentLink.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($".*/recipes/{recipeId}$"));
        await Expect(Page.GetByTestId("recipe-variations-section")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("variation-recipe-card").First).ToBeVisibleAsync();

        await AssertNoHorizontalOverflowAsync("Recipe Detail (Wave 3)");

        // 7. Navigate to Cook Journal via Cookbook link
        await Page.GotoAsync($"{ServerUrl}/recipes");
        await Page.GetByTestId("cookbook-journal-link").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/journal$"));
        var entry = Page.GetByTestId("cook-journal-entry").Filter(new() { HasText = brownieTitle });
        await Expect(entry).ToBeVisibleAsync();
        await Expect(entry).ToContainTextAsync(tweakNote);

        await AssertNoHorizontalOverflowAsync("Cook Journal (Wave 3)");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item10_FridgeMatcher2_RecentlyBought_ReadinessSort_Filters_AndAddMissingToShop()
    {
        await RegisterAndLoginAsync();

        var uid = Guid.NewGuid().ToString("N")[..8];
        var tomatoName = $"Tomato_{uid}";
        var garlicName = $"Garlic_{uid}";
        var creamName = $"Cream_{uid}";
        var basilName = $"Basil_{uid}";
        var peanutName = $"Peanut_{uid}";
        var quickTitle = $"Quick Bruschetta {uid}";
        var slowTitle = $"Creamy Peanut Tomato Pasta {uid}";

        var seeded = await Page.EvaluateAsync<JsonElement>(
            """
            async ({ tomatoName, garlicName, creamName, basilName, peanutName, quickTitle, slowTitle }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${token}`
                };
                const post = async (url, body) => {
                    const res = await fetch(url, { method: 'POST', headers, body: JSON.stringify(body) });
                    if (!res.ok) throw new Error(`${url} failed: ${res.status} ${await res.text()}`);
                    return await res.json();
                };
                const get = async (url) => {
                    const res = await fetch(url, { headers });
                    if (!res.ok) throw new Error(`${url} failed: ${res.status}`);
                    return await res.json();
                };

                const tomato = await post('/api/food-items', { name: tomatoName, isPantryStaple: false });
                const garlic = await post('/api/food-items', { name: garlicName, isPantryStaple: false });
                const cream = await post('/api/food-items', { name: creamName, isPantryStaple: false });
                const basil = await post('/api/food-items', { name: basilName, isPantryStaple: false });
                const peanut = await post('/api/food-items', { name: peanutName, isPantryStaple: false });

                const lists = await get('/api/shopping-lists');
                const listId = lists[0].id;
                const shopItem = await post(`/api/shopping-lists/${listId}/items`, {
                    displayName: tomatoName,
                    foodItemId: tomato.id
                });
                const checkRes = await fetch(`/api/shopping-lists/${listId}/items/${shopItem.id}/checked`, {
                    method: 'PATCH',
                    headers,
                    body: JSON.stringify({ isChecked: true })
                });
                if (!checkRes.ok) throw new Error(`check item failed: ${checkRes.status}`);

                await post('/api/recipes', {
                    title: quickTitle,
                    baseServings: 4,
                    totalTimeMinutes: 15,
                    ingredients: [
                        { displayName: tomatoName, foodItemId: tomato.id, quantity: 2, unit: 'Whole' },
                        { displayName: garlicName, foodItemId: garlic.id, quantity: 2, unit: 'Clove' }
                    ],
                    steps: [{ stepNumber: 1, instruction: 'Toast bread and rub garlic.' }]
                });

                await post('/api/recipes', {
                    title: slowTitle,
                    baseServings: 4,
                    totalTimeMinutes: 45,
                    ingredients: [
                        { displayName: tomatoName, foodItemId: tomato.id, quantity: 2, unit: 'Whole' },
                        { displayName: garlicName, foodItemId: garlic.id, quantity: 2, unit: 'Clove' },
                        { displayName: creamName, foodItemId: cream.id, quantity: 1, unit: 'Cup' },
                        { displayName: basilName, foodItemId: basil.id, quantity: 1, unit: 'Bunch' },
                        { displayName: peanutName, foodItemId: peanut.id, quantity: 0.5, unit: 'Cup' }
                    ],
                    steps: [{ stepNumber: 1, instruction: 'Simmer sauce slowly.' }]
                });

                return { listId };
            }
            """,
            new
            {
                tomatoName,
                garlicName,
                creamName,
                basilName,
                peanutName,
                quickTitle,
                slowTitle,
            }
        );

        var listId = seeded.GetProperty("listId").GetString()!;

        await Page.GotoAsync($"{ServerUrl}/matcher");
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Use Up Ingredients");

        // 0. Assert suggestion chips never allocate vertical scroll containers/scrollbars on desktop or 360px mobile
        var recentStrip = Page.GetByTestId("matcher-recent-bought-chips");
        await Expect(recentStrip).ToBeVisibleAsync();
        await Expect(Page.Locator(".suggestion-pill").Nth(1)).ToBeVisibleAsync();

        foreach (
            var (vpWidth, vpHeight, vpLabel) in new[]
            {
                (1280, 900, "desktop"),
                (360, 800, "mobile"),
            }
        )
        {
            await Page.SetViewportSizeAsync(vpWidth, vpHeight);
            await Page.WaitForTimeoutAsync(150);

            var chipCheck = await Page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const chips = Array.from(document.querySelectorAll('.suggestion-pill'))
                        .filter(el => el.getClientRects().length);
                    const violations = [];
                    for (const chip of chips) {
                        const text = chip.textContent?.replace(/\s+/g, ' ').trim() || '';
                        for (const inner of chip.querySelectorAll('.mdc-evolution-chip__cell--primary, .mdc-evolution-chip__action--primary')) {
                            const cs = getComputedStyle(inner);
                            const barWidth = inner.offsetWidth - inner.clientWidth;
                            if (cs.overflowY === 'auto' || cs.overflowY === 'scroll' || barWidth > 1) {
                                violations.push(`${text}: ${inner.className} overflowY=${cs.overflowY}, barWidth=${barWidth}`);
                            }
                        }
                    }
                    return { count: chips.length, violations };
                }
                """
            );
            var chipCount = chipCheck.GetProperty("count").GetInt32();
            var chipViolations = chipCheck
                .GetProperty("violations")
                .EnumerateArray()
                .Select(x => x.GetString()!)
                .ToArray();
            Assert.IsGreaterThanOrEqualTo(
                2,
                chipCount,
                $"Expected at least 2 visible suggestion pills on {vpLabel}."
            );
            Assert.IsEmpty(
                chipViolations,
                $"Suggestion pills must not render vertical scrollbars on {vpLabel}:\n{string.Join("\n", chipViolations)}"
            );
        }
        await Page.SetViewportSizeAsync(1280, 900);

        // 1. Click Recently Bought chip for Tomato
        await Expect(recentStrip).ToBeVisibleAsync();
        await recentStrip
            .GetByTestId("matcher-recent-chip")
            .Filter(new() { HasText = tomatoName })
            .ClickAsync();

        await Expect(Page.Locator(".matcher-result-card", new() { HasText = quickTitle }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator(".matcher-result-card", new() { HasText = slowTitle }))
            .ToBeVisibleAsync();

        // 2. Max Time filter (<= 30m)
        await Page.GetByTestId("matcher-max-time-select").ClickAsync();
        await Expect(Page.Locator(".mat-mdc-select-panel")).ToBeVisibleAsync();
        await Page.Locator("mat-option", new() { HasText = "≤ 30 min" }).First.ClickAsync();
        await Expect(Page.Locator(".mat-mdc-select-panel")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".matcher-result-card", new() { HasText = quickTitle }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator(".matcher-result-card", new() { HasText = slowTitle }))
            .ToHaveCountAsync(0);
        await Page.GetByTestId("matcher-max-time-select").ClickAsync();
        await Expect(Page.Locator(".mat-mdc-select-panel")).ToBeVisibleAsync();
        await Page.Locator("mat-option", new() { HasText = "Any Time" }).First.ClickAsync();
        await Expect(Page.Locator(".mat-mdc-select-panel")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".matcher-result-card", new() { HasText = slowTitle }))
            .ToBeVisibleAsync();

        // 3. Exclude Peanut
        var excludeInput = Page.GetByTestId("matcher-exclude-input");
        await excludeInput.FillAsync(peanutName);
        await Page.Locator("mat-option", new() { HasText = peanutName }).First.ClickAsync();
        await Expect(Page.GetByTestId("matcher-excluded-chip")).ToContainTextAsync(peanutName);
        await Expect(Page.Locator(".matcher-result-card", new() { HasText = slowTitle }))
            .ToHaveCountAsync(0);
        await Page.GetByTestId("matcher-excluded-chip").Locator("button").ClickAsync();
        await Expect(Page.Locator(".matcher-result-card", new() { HasText = slowTitle }))
            .ToBeVisibleAsync();

        // 4. Sort by Readiness -> Quick Bruschetta (1 missing) comes first
        await Page.Locator(
                "[data-testid='matcher-sort-toggle'] mat-button-toggle[value='Readiness'] button"
            )
            .ClickAsync();
        await Expect(Page.Locator(".matcher-result-card").First).ToContainTextAsync(quickTitle);

        // 5. Add Missing (1) to Shop -> persists Garlic in shopping list
        var quickCard = Page.Locator(".matcher-result-card", new() { HasText = quickTitle });
        await quickCard.GetByTestId("matcher-add-missing-btn").ClickAsync();
        await Expect(Page.Locator("mat-snack-bar-container")).ToContainTextAsync("Added 1 missing");

        var hasGarlicOnList = await Page.EvaluateAsync<bool>(
            """
            async ({ listId, garlicName }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const res = await fetch(`/api/shopping-lists/${listId}`, {
                    headers: { 'Authorization': `Bearer ${token}` }
                });
                const list = await res.json();
                return (list.activeItems || []).some(i => i.displayName === garlicName);
            }
            """,
            new { listId, garlicName }
        );
        Assert.IsTrue(
            hasGarlicOnList,
            "Expected missing ingredient Garlic to be added to shopping list."
        );

        await AssertNoHorizontalOverflowAsync("Fridge Matcher 2.0 (Wave 3)");
    }
}
