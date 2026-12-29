using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Wave2ImprovementsE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item5_ActivePassiveTimes_EstimateFromSteps_AndStorageReheatNotes()
    {
        await RegisterAndLoginAsync();

        await Page.GotoAsync($"{ServerUrl}/recipes/new");
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("New Recipe");

        var uid = Guid.NewGuid().ToString("N")[..8];
        var recipeTitle = $"Roast Chicken {uid}";

        await Page.Locator("input[formcontrolname='title']").FillAsync(recipeTitle);
        await Page.Locator("input[formcontrolname='baseServings']").FillAsync("4");
        await Page.Locator("input[formcontrolname='displayName']")
            .First.FillAsync("Chicken Thighs");
        await Page.Locator("input[formcontrolname='quantity']").First.FillAsync("2");
        await Page.Locator("[formcontrolname='instruction'] .step-instruction-editable")
            .First.FillAsync("Saute aromatics until softened, then bake in the oven.");

        var timerDialog = Page.Locator("app-step-token-dialog");
        await Page.Locator(".add-timer-btn").First.ClickAsync();
        await Expect(timerDialog).ToBeVisibleAsync();
        await timerDialog.Locator("input[formcontrolname='minutes']").FillAsync("10");
        await timerDialog.Locator("input[formcontrolname='label']").FillAsync("Saute");
        await timerDialog.Locator("button", new() { HasText = "Insert Token" }).ClickAsync();
        await Expect(timerDialog).ToHaveCountAsync(0);

        await Page.Locator(".add-timer-btn").First.ClickAsync();
        await Expect(timerDialog).ToBeVisibleAsync();
        await timerDialog.Locator("input[formcontrolname='minutes']").FillAsync("35");
        await timerDialog.Locator("input[formcontrolname='label']").FillAsync("Bake");
        await timerDialog.Locator("button", new() { HasText = "Insert Token" }).ClickAsync();
        await Expect(timerDialog).ToHaveCountAsync(0);

        await Page.GetByTestId("estimate-times-btn").ClickAsync();
        await Expect(Page.GetByTestId("active-time-input")).ToHaveValueAsync("15");
        await Expect(Page.GetByTestId("passive-time-input")).ToHaveValueAsync("35");

        const string notesText = "Keeps 4 days refrigerated; reheat covered at 350F.";
        await Page.GetByTestId("storage-reheat-notes-input").FillAsync(notesText);

        await Page.Locator("button[type='submit']", new() { HasText = "Save Recipe" })
            .First.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));
        await Expect(Page.GetByTestId("detail-active-time-pill")).ToContainTextAsync("15");
        await Expect(Page.GetByTestId("detail-passive-time-pill")).ToContainTextAsync("35");
        await Expect(Page.GetByTestId("storage-reheat-card")).ToContainTextAsync(notesText);

        await Page.SetViewportSizeAsync(360, 800);
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            hasOverflow,
            "Recipe detail with Wave 2 pills and storage card must not overflow at 360px."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item6_CookbookSort_MultiWordStepSearch_BulkOrganize_SurpriseMeFilters_AndSimilarRecipes()
    {
        await RegisterAndLoginAsync();

        var uid = Guid.NewGuid().ToString("N")[..8];
        var pinnedCollectionName = $"Z_Pinned_{uid}";
        var unpinnedCollectionName = $"A_Unpinned_{uid}";
        var sharedTagName = $"Cozy_{uid}";
        var sharedFoodName = $"Shallot_{uid}";
        var quickTitle = $"Skillet Pork {uid}";
        var slowTitle = $"Braised Beef {uid}";

        var seeded = await Page.EvaluateAsync<JsonElement>(
            """
            async ({ pinnedCollectionName, unpinnedCollectionName, sharedTagName, sharedFoodName, quickTitle, slowTitle }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${token}`
                };
                const post = async (url, body) => {
                    const res = await fetch(url, { method: 'POST', headers, body: JSON.stringify(body) });
                    if (!res.ok) throw new Error(`${url} failed: ${res.status}`);
                    return await res.json();
                };

                const pinnedCol = await post('/api/collections', { name: pinnedCollectionName, isPinned: true, sortOrder: 10 });
                await post('/api/collections', { name: unpinnedCollectionName, isPinned: false, sortOrder: 1 });
                const tag = await post('/api/tags', { name: sharedTagName, category: 'Custom', sortOrder: 0 });
                const food = await post('/api/food-items', { name: sharedFoodName, isPantryStaple: false, aliases: [] });

                const r1 = await post('/api/recipes', {
                    title: quickTitle,
                    baseServings: 4,
                    prepTimeMinutes: 5,
                    cookTimeMinutes: 10,
                    activeTimeMinutes: 15,
                    tagIds: [tag.id],
                    ingredients: [{ displayName: sharedFoodName, quantity: 2, foodItemId: food.id }],
                    steps: [{ stepNumber: 1, instruction: `Deglaze caramelized shallots ${tag.name} with cider.` }]
                });

                const r2 = await post('/api/recipes', {
                    title: slowTitle,
                    baseServings: 4,
                    prepTimeMinutes: 30,
                    cookTimeMinutes: 90,
                    activeTimeMinutes: 55,
                    tagIds: [tag.id],
                    ingredients: [{ displayName: sharedFoodName, quantity: 2, foodItemId: food.id }],
                    steps: [{ stepNumber: 1, instruction: 'Simmer slowly in a heavy dutch oven.' }]
                });

                return { pinnedColId: pinnedCol.id, r1Id: r1.id, r2Id: r2.id };
            }
            """,
            new
            {
                pinnedCollectionName,
                unpinnedCollectionName,
                sharedTagName,
                sharedFoodName,
                quickTitle,
                slowTitle,
            }
        );

        var r1Id = seeded.GetProperty("r1Id").GetString()!;

        await Page.GotoAsync($"{ServerUrl}/recipes");
        await Expect(Page.Locator(".recipe-card", new() { HasText = quickTitle }))
            .ToBeVisibleAsync();

        // Pinned collection appears before unpinned alphabetically earlier collection
        await Expect(
                Page.Locator(
                    ".collections-strip .collection-pill",
                    new() { HasText = pinnedCollectionName }
                )
            )
            .ToBeVisibleAsync();
        await Expect(
                Page.Locator(
                    ".collections-strip .collection-pill",
                    new() { HasText = unpinnedCollectionName }
                )
            )
            .ToBeVisibleAsync();
        var pillTexts = await Page.Locator(".collections-strip .collection-pill")
            .AllInnerTextsAsync();
        var pinnedIdx = pillTexts.ToList().FindIndex(t => t.Contains(pinnedCollectionName));
        var unpinnedIdx = pillTexts.ToList().FindIndex(t => t.Contains(unpinnedCollectionName));
        Assert.IsTrue(
            pinnedIdx >= 0 && unpinnedIdx >= 0 && pinnedIdx < unpinnedIdx,
            $"Expected {pinnedCollectionName} ({pinnedIdx}) before {unpinnedCollectionName} ({unpinnedIdx})."
        );

        // Multi-word search across Title ("Pork") + Step instruction ("caramelized")
        var searchInput = Page.Locator(".search-field input");
        await Page.RunAndWaitForResponseAsync(
            () => searchInput.FillAsync("Pork caramelized"),
            r =>
                r.Url.Contains("/api/recipes", StringComparison.Ordinal)
                && r.Request.Method == "GET"
                && r.Ok
        );
        await Expect(Page.Locator(".recipe-card", new() { HasText = quickTitle }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator(".recipe-card", new() { HasText = slowTitle }))
            .ToHaveCountAsync(0);
        await Page.RunAndWaitForResponseAsync(
            () => searchInput.FillAsync(string.Empty),
            r =>
                r.Url.Contains("/api/recipes", StringComparison.Ordinal)
                && r.Request.Method == "GET"
                && r.Ok
        );

        // Filters panel: Never Cooked + Max Active Time + Sort
        await Page.Locator("button.filter-toggle-btn").ClickAsync();
        await Expect(Page.GetByTestId("cookbook-never-cooked-toggle")).ToBeVisibleAsync();
        await Page.GetByTestId("cookbook-max-active-time-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "30" }).First.ClickAsync();
        await Expect(Page.Locator(".recipe-card", new() { HasText = quickTitle }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator(".recipe-card", new() { HasText = slowTitle }))
            .ToHaveCountAsync(0);

        await Page.GetByTestId("cookbook-sort-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Active Time" }).ClickAsync();
        await Page.GetByTestId("cookbook-sort-direction-btn").ClickAsync();

        // Clear filters before Bulk Organize
        await Page.Locator("button.clear-filters-btn").ClickAsync();
        await Expect(Page.Locator(".recipe-card", new() { HasText = quickTitle }))
            .ToBeVisibleAsync();

        // Bulk Organize mode
        await Page.GetByTestId("cookbook-bulk-select-toggle").ClickAsync();
        var quickCard = Page.Locator(".recipe-card", new() { HasText = quickTitle });
        await quickCard.GetByTestId("recipe-card-select-checkbox").ClickAsync();
        await Expect(Page.GetByTestId("cookbook-bulk-org-bar")).ToBeVisibleAsync();
        await Page.GetByTestId("cookbook-bulk-organize-btn").ClickAsync();

        var bulkDialog = Page.Locator("app-bulk-organize-recipes-dialog");
        await Expect(bulkDialog).ToBeVisibleAsync();
        await bulkDialog.GetByTestId("bulk-org-add-collections").Locator("input").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = pinnedCollectionName })
            .First.ClickAsync();
        await Page.Keyboard.PressAsync("Escape");
        await bulkDialog.GetByTestId("bulk-org-apply-btn").ClickAsync();
        await Expect(bulkDialog).Not.ToBeVisibleAsync();

        // Surprise Me + Randomizer Filters panel
        await Page.GetByTestId("cookbook-surprise-me-btn").ClickAsync();
        var randomizerDialog = Page.Locator("app-recipe-randomizer-dialog");
        await Expect(randomizerDialog).ToBeVisibleAsync();
        await randomizerDialog.GetByTestId("randomizer-filters-toggle").ClickAsync();
        await Expect(randomizerDialog.GetByTestId("randomizer-filters-panel")).ToBeVisibleAsync();
        await randomizerDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(randomizerDialog).Not.ToBeVisibleAsync();

        // Mobile 360px zero overflow on Cookbook
        await Page.SetViewportSizeAsync(360, 800);
        var cookbookOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(cookbookOverflow, "Cookbook page must not overflow at 360px width.");

        // Navigate to r1 detail -> verify Similar Recipes strip renders r2
        await Page.SetViewportSizeAsync(1440, 900);
        await Page.GotoAsync($"{ServerUrl}/recipes/{r1Id}");
        await Expect(Page.GetByTestId("similar-recipes-section")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("similar-recipe-card").Filter(new() { HasText = slowTitle }))
            .ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item7_FoodCatalogParentFamily_BulkUpdate_CleanupDialog_AndSearchableMerge()
    {
        await RegisterAndLoginAsync();

        var uid = Guid.NewGuid().ToString("N")[..8];
        var eggName = $"Farm Egg {uid}";
        var yolkName = $"Farm Egg Yolk {uid}";
        var saltedButter = $"Salted Butter {uid}";
        var unsaltedButter = $"Unsalted Butter {uid}";
        var orphanName = $"Orphan Spice {uid}";

        var seeded = await Page.EvaluateAsync<JsonElement>(
            """
            async ({ eggName, yolkName, saltedButter, unsaltedButter, orphanName }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${token}`
                };
                const post = async (url, body) => {
                    const res = await fetch(url, { method: 'POST', headers, body: JSON.stringify(body) });
                    if (!res.ok) throw new Error(`${url} failed: ${res.status}`);
                    return await res.json();
                };

                const egg = await post('/api/food-items', { name: eggName, category: 'DairyAndEggs', isPantryStaple: false, aliases: [] });
                const yolk = await post('/api/food-items', { name: yolkName, category: 'DairyAndEggs', isPantryStaple: false, aliases: [] });
                const salted = await post('/api/food-items', { name: saltedButter, category: 'DairyAndEggs', isPantryStaple: true, aliases: [] });
                await post('/api/food-items', { name: unsaltedButter, category: 'DairyAndEggs', isPantryStaple: false, aliases: [] });
                await post('/api/food-items', { name: orphanName, category: 'SpicesAndSeasonings', isPantryStaple: false, aliases: [] });

                // Reference Farm Egg Yolk & Salted Butter so only Orphan Spice counts cleanly
                await post('/api/recipes', {
                    title: `Custard ${saltedButter}`,
                    baseServings: 4,
                    ingredients: [
                        { displayName: yolkName, quantity: 3, foodItemId: yolk.id },
                        { displayName: saltedButter, quantity: 2, foodItemId: salted.id }
                    ],
                    steps: [{ stepNumber: 1, instruction: 'Whisk together.' }]
                });

                return { eggName, yolkName };
            }
            """,
            new
            {
                eggName,
                yolkName,
                saltedButter,
                unsaltedButter,
                orphanName,
            }
        );

        await Page.GotoAsync($"{ServerUrl}/catalog");
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Canonical Food Catalog");

        // Edit Farm Egg Yolk -> assign Shop-As Parent = Farm Egg via SearchableSelect UI
        var foodSearchInput = Page.Locator(".search-field input");
        await Page.RunAndWaitForResponseAsync(
            () => foodSearchInput.FillAsync(uid),
            r =>
                r.Url.Contains("/api/food-items", StringComparison.Ordinal)
                && r.Url.Contains($"search={uid}", StringComparison.Ordinal)
                && r.Ok
        );
        var yolkCard = Page.Locator(".food-item-card", new() { HasText = yolkName });
        await Expect(yolkCard).ToBeVisibleAsync();
        await yolkCard.Locator("button.food-item-menu-btn").ClickAsync();
        await Page.Locator(".mat-mdc-menu-item", new() { HasText = "Edit" }).ClickAsync();

        var editDialog = Page.Locator("mat-dialog-container");
        await Expect(editDialog).ToBeVisibleAsync();
        await editDialog.GetByTestId("food-item-parent-select").Locator("input").FillAsync(eggName);
        await Page.Locator("mat-option", new() { HasText = eggName }).First.ClickAsync();
        await editDialog
            .Locator("mat-dialog-actions button", new() { HasText = "Save Changes" })
            .ClickAsync();
        await Expect(editDialog).Not.ToBeVisibleAsync();

        await Expect(yolkCard.GetByTestId("food-item-parent-chip")).ToContainTextAsync(eggName);
        var eggCard = Page.Locator(".food-item-card", new() { HasText = eggName });
        await Expect(eggCard.GetByTestId("food-item-variants-chip")).ToContainTextAsync("1");

        // Open Catalog Cleanup Dialog -> verify summary, duplicate butter pair, align staple & purge orphan
        await Page.GetByTestId("catalog-cleanup-btn").ClickAsync();
        var cleanupDialog = Page.Locator("app-food-catalog-cleanup-dialog");
        await Expect(cleanupDialog).ToBeVisibleAsync();
        await Expect(cleanupDialog.GetByTestId("hygiene-summary-grid")).ToBeVisibleAsync();

        var butterPairCard = cleanupDialog
            .GetByTestId("cleanup-duplicate-card")
            .Filter(new() { HasTextRegex = new Regex($@"(?<!\w){Regex.Escape(saltedButter)}") })
            .Filter(new() { HasText = unsaltedButter });
        await Expect(butterPairCard).ToBeVisibleAsync();
        await butterPairCard.GetByTestId("cleanup-align-staple-btn").ClickAsync();
        await Expect(butterPairCard.GetByTestId("cleanup-align-staple-btn")).ToHaveCountAsync(0);

        await Expect(cleanupDialog.GetByTestId("orphan-purge-banner")).ToBeVisibleAsync();
        await cleanupDialog.GetByTestId("purge-unused-orphans-btn").ClickAsync();
        var confirmDialog = Page.Locator("app-confirm-dialog");
        await Expect(confirmDialog).ToBeVisibleAsync();
        await confirmDialog.Locator("button", new() { HasText = "Purge" }).ClickAsync();
        await Expect(confirmDialog).Not.ToBeVisibleAsync();

        await cleanupDialog
            .Locator("button[aria-label='Close catalog cleanup dialog']")
            .ClickAsync();
        await Expect(cleanupDialog).Not.ToBeVisibleAsync();

        // Verify orphan removed & Bulk Set Pantry Staple works on selection bar
        await Page.RunAndWaitForResponseAsync(
            () => foodSearchInput.FillAsync(orphanName),
            r => r.Url.Contains("/api/food-items", StringComparison.Ordinal) && r.Ok
        );
        await Expect(Page.Locator(".food-item-card", new() { HasText = orphanName }))
            .ToHaveCountAsync(0);

        await Page.RunAndWaitForResponseAsync(
            () => foodSearchInput.FillAsync(eggName),
            r => r.Url.Contains("/api/food-items", StringComparison.Ordinal) && r.Ok
        );
        var selectedEggCard = Page.Locator(".food-item-card", new() { HasText = eggName });
        await Expect(selectedEggCard).ToBeVisibleAsync();
        await selectedEggCard.GetByTestId("food-item-select-checkbox").ClickAsync();
        await Expect(Page.GetByTestId("food-catalog-selection-bar")).ToBeVisibleAsync();
        await Page.GetByTestId("food-catalog-bulk-staple-btn").ClickAsync();
        await Page.Locator(".mat-mdc-menu-item", new() { HasText = "Mark as Pantry Staple" })
            .ClickAsync();

        // Mobile 360px zero overflow on Food Catalog
        await Page.SetViewportSizeAsync(360, 800);
        var catalogOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(catalogOverflow, "Food Catalog page must not overflow at 360px width.");
    }
}
