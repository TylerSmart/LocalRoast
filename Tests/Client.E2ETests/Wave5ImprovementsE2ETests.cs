using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Wave5ImprovementsE2ETests : E2ETestBase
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
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item13_MobileNav_EmptyQuickStart_CardPolish_CompactView_CtrlK_AndLoginAbout360px()
    {
        // 1. /login (Create Account tab) & /about at 360x800 with inline SVG brand mark
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{ServerUrl}/login");
        await Expect(Page.Locator("svg.brand-mark-svg").First).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync("/login");

        var createTab = Page.GetByRole(AriaRole.Tab, new() { Name = "Create Account" });
        if (await createTab.IsVisibleAsync())
        {
            await createTab.ClickAsync();
            await AssertNoHorizontalOverflowAsync("/login (Create Account)");
        }

        await Page.GotoAsync($"{ServerUrl}/about");
        await Expect(Page.Locator("svg.brand-mark-svg").First).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync("/about");

        // 2. Register & login, reset app data for deterministic 0-recipe Quick-Start empty state
        await Page.SetViewportSizeAsync(1280, 900);
        await RegisterAndLoginAsync();
        await Page.EvaluateAsync(
            """
            async () => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const res = await fetch('/api/account/reset-data', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'Authorization': `Bearer ${token}`
                    },
                    body: JSON.stringify({})
                });
                if (!res.ok) throw new Error(`Reset failed: ${res.status} ${await res.text()}`);
            }
            """
        );
        await Page.GotoAsync($"{ServerUrl}/recipes");

        var quickStart = Page.GetByTestId("cookbook-quickstart-empty");
        await Expect(quickStart).ToBeVisibleAsync();
        await Expect(quickStart).ToContainTextAsync("Ingest a Recipe");
        await Expect(quickStart).ToContainTextAsync("Import Paprika");
        await Expect(quickStart).ToContainTextAsync("Create First Recipe");

        // 3. Seed photo-less recipe with tag, cook log note, food item, and shopping list
        var uid = Guid.NewGuid().ToString("N")[..8];
        var recipeTitle = $"Herb Polenta {uid}";
        var cookNote = $"Extra rosemary worked wonders {uid}";
        var foodName = $"Fontina {uid}";
        var listName = $"Market List {uid}";

        await Page.EvaluateAsync(
            """
            async ({ recipeTitle, cookNote, foodName, listName }) => {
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

                const tags = await (await fetch('/api/tags', { headers })).json();
                const tagIds = tags.length > 0 ? [tags[0].id] : [];

                const recipe = await post('/api/recipes', {
                    title: recipeTitle,
                    baseServings: 4,
                    tagIds,
                    steps: [{ stepNumber: 1, instruction: 'Whisk cornmeal into simmering broth.' }]
                });

                await post(`/api/recipes/${recipe.id}/cook-logs`, {
                    rating: 5,
                    notes: cookNote
                });

                await post('/api/food-items', {
                    name: foodName,
                    isPantryStaple: false
                });

                await post('/api/shopping-lists', {
                    name: listName
                });
            }
            """,
            new
            {
                recipeTitle,
                cookNote,
                foodName,
                listName,
            }
        );

        await Page.GotoAsync($"{ServerUrl}/recipes");
        await Expect(Page.Locator(".recipe-card", new() { HasTextString = recipeTitle }))
            .ToBeVisibleAsync();
        await Expect(Page.GetByTestId("recipe-card-tinted-header")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("recipe-card-cook-note").First).ToContainTextAsync(cookNote);

        // 4. Compact List view toggle persists across reload
        await Page.GetByTestId("cookbook-view-compact-btn").ClickAsync();
        await Expect(Page.GetByTestId("recipes-compact-list")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(Page.GetByTestId("recipes-compact-list")).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync("/recipes (compact)");

        // 5. 4-tab mobile bottom nav + Matcher/Catalog in user menu
        await Expect(Page.Locator("nav.mobile-bottom-nav .mobile-tab")).ToHaveCountAsync(4);
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Expect(Page.GetByTestId("nav-matcher-menu-item")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("nav-catalog-menu-item")).ToBeVisibleAsync();
        await Page.GetByTestId("nav-catalog-menu-item").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/catalog"));

        // 6. Expanded Ctrl+K global command palette (foods + shopping lists)
        await Page.SetViewportSizeAsync(1280, 900);
        await Page.GetByTestId("global-search-btn").ClickAsync();
        var searchInput = Page.Locator("app-global-search-dialog .dialog-search-input");
        await searchInput.FillAsync(foodName);
        await Expect(Page.Locator("app-global-search-dialog")).ToContainTextAsync(foodName);

        await searchInput.FillAsync(listName);
        await Expect(Page.Locator("app-global-search-dialog")).ToContainTextAsync(listName);
    }
}
