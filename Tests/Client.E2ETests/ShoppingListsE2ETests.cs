using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class ShoppingListsE2ETests : E2ETestBase
{
    private async Task<string> CreateRecipeWithIngredientsAsync(
        string title,
        int baseServings,
        params (string Name, decimal Quantity, string Unit)[] ingredients
    )
    {
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Cookbook" }).ClickAsync();
        await Page.Locator("a[routerlink='/recipes/new']").First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/new.*"));

        await Page.Locator("input[formcontrolname='title']").FillAsync(title);
        await Page.Locator("input[formcontrolname='baseServings']")
            .FillAsync(baseServings.ToString(CultureInfo.InvariantCulture));

        for (var i = 0; i < ingredients.Length; i++)
        {
            if (i > 0)
            {
                await Page.Locator("button", new() { HasText = "Add Ingredient" }).ClickAsync();
            }

            var (name, qty, unit) = ingredients[i];
            await Page.Locator("input[formcontrolname='displayName']").Nth(i).FillAsync(name);
            await Page.Locator("input[formcontrolname='quantity']")
                .Nth(i)
                .FillAsync(qty.ToString(CultureInfo.InvariantCulture));
            await Page.Locator("mat-select[formcontrolname='unit']").Nth(i).ClickAsync();
            await Page.Locator("mat-option", new() { HasText = unit }).First.ClickAsync();
        }

        await Page.Locator("[formcontrolname='instruction'] .step-instruction-editable")
            .First.FillAsync("Cook and prepare thoroughly.");
        await Page.Locator("button[type='submit']", new() { HasText = "Save Recipe" })
            .First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));

        var url = Page.Url;
        return url[(url.LastIndexOf('/') + 1)..];
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_GenerateFromMealPlan_ConsolidatesUnits_ExcludesLeftoversAndPantryStaples_AndPreventsDuplicates()
    {
        await RegisterAndLoginAsync();
        await EnsureFoodItemExistsViaApiAsync("Extra-Virgin Olive Oil", isPantryStaple: true);
        await EnsureFoodItemExistsViaApiAsync("Garlic", isPantryStaple: false);
        await EnsureFoodItemExistsViaApiAsync("Yellow Onion", isPantryStaple: false);
        await EnsureShoppingListExistsViaApiAsync("Weekly Groceries", isPinned: true);

        var recipeATitle = $"Taco Recipe {Guid.NewGuid():N}"[..18];
        var recipeBTitle = $"Salsa Recipe {Guid.NewGuid():N}"[..18];

        // 1. Create Recipe A (base 4 servings): Extra-Virgin Olive Oil (2 tbsp), Garlic (2 cloves), Yellow Onion (2 whole)
        await CreateRecipeWithIngredientsAsync(
            recipeATitle,
            4,
            ("Extra-Virgin Olive Oil", 2m, "Tablespoon"),
            ("Garlic", 2m, "Clove"),
            ("Yellow Onion", 2m, "Whole")
        );

        // Schedule Recipe A with 8 servings on Monday
        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        var planMealBtn = Page.Locator("button[aria-label='Plan meal']");
        await planMealBtn.ClickAsync();

        var planDialog = Page.Locator("mat-dialog-container");
        await Expect(planDialog.Locator("h2")).ToContainTextAsync("Plan a Meal");
        await planDialog.Locator("input[formcontrolname='targetServings']").FillAsync("8");
        await planDialog
            .Locator("button[color='primary']", new() { HasText = "Plan Meal" })
            .ClickAsync();
        await Expect(planDialog).Not.ToBeVisibleAsync();

        // 2. Create Recipe B (base 4 servings): Extra-Virgin Olive Oil (0.25 cup), Garlic (3 cloves), Yellow Onion (1 cup)
        await CreateRecipeWithIngredientsAsync(
            recipeBTitle,
            4,
            ("Extra-Virgin Olive Oil", 0.25m, "Cup"),
            ("Garlic", 3m, "Clove"),
            ("Yellow Onion", 1m, "Cup")
        );

        // Put Recipe B in On-Deck
        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Plan meal']").ClickAsync();
        var ondeckDialog = Page.Locator("mat-dialog-container");
        await Expect(ondeckDialog.Locator("h2")).ToContainTextAsync("Plan a Meal");
        await ondeckDialog.Locator("mat-button-toggle[value='ondeck'] button").ClickAsync();
        await ondeckDialog
            .Locator("button[color='primary']", new() { HasText = "Plan Meal" })
            .ClickAsync();
        await Expect(ondeckDialog).Not.ToBeVisibleAsync();

        // 3. Navigate to Meal Plan
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Meal Plan" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/meal-plan.*"));

        // Add Leftovers dish
        await Page.Locator("button.add-meal-primary-btn").ClickAsync();
        var leftoverDialog = Page.Locator("mat-dialog-container");
        await leftoverDialog.Locator("mat-button-toggle[value='Leftovers'] button").ClickAsync();
        await leftoverDialog
            .Locator("input[formcontrolname='customTitle']")
            .FillAsync("Leftovers: Taco Night");
        await leftoverDialog
            .Locator("button[color='primary']", new() { HasText = "Plan Meal" })
            .ClickAsync();
        await Expect(leftoverDialog).Not.ToBeVisibleAsync();

        // Add Freeform Note dish
        await Page.Locator("button.add-meal-primary-btn").ClickAsync();
        var noteDialog = Page.Locator("mat-dialog-container");
        await noteDialog.Locator("mat-button-toggle[value='FreeformNote'] button").ClickAsync();
        await noteDialog.Locator("input[formcontrolname='customTitle']").FillAsync("Friday Pizza");
        await noteDialog
            .Locator("button[color='primary']", new() { HasText = "Plan Meal" })
            .ClickAsync();
        await Expect(noteDialog).Not.ToBeVisibleAsync();

        // 4. Click "Shop Week"
        var shopWeekBtn = Page.Locator("button.shop-week-btn");
        await Expect(shopWeekBtn).ToBeVisibleAsync();
        await shopWeekBtn.ClickAsync();

        var genDialog = Page.Locator("mat-dialog-container");
        await Expect(genDialog.Locator("h2")).ToContainTextAsync("Generate Shopping List");

        // Opened from Meal Plan -> pre-selects the Default List ("Shopping List")
        await Expect(genDialog.Locator("mat-select.target-list-select"))
            .ToContainTextAsync("Shopping List");
        await Expect(genDialog.Locator("input.new-list-name-input")).Not.ToBeVisibleAsync();

        // Select existing "Weekly Groceries" list so Step 8 validates duplicate detection against it
        await genDialog.Locator("mat-select.target-list-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Weekly Groceries" }).First.ClickAsync();

        // Verify preview reflects eligible meals and ignored leftovers/notes
        await Expect(genDialog.Locator(".preview-card")).ToContainTextAsync("Meals");
        await Expect(genDialog.Locator(".ignored-note")).ToContainTextAsync("leftovers");
        await Expect(genDialog.Locator(".ignored-note")).ToContainTextAsync("freeform note");

        // Generate into Weekly Groceries
        await genDialog.Locator("button", new() { HasText = "Generate Items" }).ClickAsync();
        await Expect(genDialog).Not.ToBeVisibleAsync();

        // 5. Navigate to Shopping Workspace and select Weekly Groceries
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Shop" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Shopping Lists");
        await Page.Locator(".desktop-list-pills .list-pill", new() { HasText = "Weekly Groceries" })
            .ClickAsync();
        await Expect(Page.Locator(".desktop-list-pills .list-pill.active"))
            .ToContainTextAsync("Weekly Groceries");

        // 6. Verify Active Items
        var activeCard = Page.Locator(".active-items-card");

        // Garlic: 2 cloves * 2 (from 8/4 scale) + 3 cloves = 7 cloves
        var garlicRow = activeCard.Locator(".shopping-item-row", new() { HasText = "Garlic" });
        await Expect(garlicRow).ToBeVisibleAsync();
        await Expect(garlicRow.Locator(".item-qty-badge")).ToContainTextAsync("7 cloves");
        await Expect(garlicRow.Locator(".provenance-chip")).ToHaveCountAsync(2);

        // Yellow Onion: 4 whole (Recipe A 2x scale) and 1 cup (Recipe B) must be separate rows
        var onionRows = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Yellow Onion" }
        );
        await Expect(onionRows).ToHaveCountAsync(2);
        await Expect(onionRows.Filter(new() { HasText = "1 cup" })).ToBeVisibleAsync();
        await Expect(onionRows.Filter(new() { HasNotText = "1 cup" }).Locator(".item-qty-badge"))
            .ToContainTextAsync("4");

        // Leftovers & Notes must not be present in active items
        await Expect(activeCard.Locator(".shopping-item-row", new() { HasText = "Leftovers" }))
            .Not.ToBeVisibleAsync();
        await Expect(activeCard.Locator(".shopping-item-row", new() { HasText = "Friday Pizza" }))
            .Not.ToBeVisibleAsync();

        // 7. Verify Pantry Staples Excluded Drawer
        var pantryDrawer = Page.Locator(".pantry-staples-drawer");
        await Expect(pantryDrawer).ToBeVisibleAsync();
        await Expect(pantryDrawer).ToContainTextAsync("Verify Pantry Staples (Excluded) (1)");

        // Expand drawer
        await pantryDrawer.Locator("button.drawer-header-btn").ClickAsync();

        // Extra-Virgin Olive Oil: 2 tbsp * 2 = 4 tbsp = 1/4 cup + 1/4 cup = 1/2 cup
        var evooRow = pantryDrawer.Locator(
            ".pantry-item-row",
            new() { HasText = "Extra-Virgin Olive Oil" }
        );
        await Expect(evooRow).ToBeVisibleAsync();
        await Expect(evooRow.Locator(".item-qty-badge")).ToContainTextAsync("1/2 cup");

        // 1-Tap Promote Pantry Staple to Active Checklist
        await evooRow.Locator("button.promote-staple-btn").ClickAsync();

        // Extra-Virgin Olive Oil is now active
        var activeEvoo = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Extra-Virgin Olive Oil" }
        );
        await Expect(activeEvoo).ToBeVisibleAsync();
        await Expect(activeEvoo.Locator(".item-qty-badge")).ToContainTextAsync("1/2 cup");

        // 8. Re-open Generate Dialog to test Idempotent Duplicate Detection
        await Page.Locator("button.generate-btn").ClickAsync();
        var reGenDialog = Page.Locator("mat-dialog-container");
        await Expect(reGenDialog.Locator("h2")).ToContainTextAsync("Generate Shopping List");
        await Expect(reGenDialog.Locator(".duplicate-meals-banner")).ToBeVisibleAsync();
        await Expect(reGenDialog.Locator(".duplicate-meals-banner"))
            .ToContainTextAsync("Already Imported Meals");

        await reGenDialog.Locator("button", new() { HasText = "Cancel" }).ClickAsync();
        await Expect(reGenDialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_GroupsItemsByFoodCategory_TogglesFlat_AndFitsAt360px()
    {
        await RegisterAndLoginAsync();
        var listName = $"Category Walk {Guid.NewGuid():N}"[..20];

        await Page.Locator("nav.desktop-nav a", new() { HasText = "Shop" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));
        await Page.Locator("button.new-list-btn").ClickAsync();
        var listDialog = Page.Locator("mat-dialog-container");
        await listDialog.Locator("input[formcontrolname='name']").FillAsync(listName);
        await listDialog
            .Locator("button[type='submit']", new() { HasText = "Create" })
            .ClickAsync();
        await Expect(listDialog).Not.ToBeVisibleAsync();
        await Expect(Page.Locator(".desktop-list-pills .list-pill.active"))
            .ToContainTextAsync(listName);

        await Page.SetViewportSizeAsync(360, 740);

        var quickInput = Page.Locator(".quick-add-bar input");
        var activeCard = Page.Locator(".active-items-card");
        foreach (
            var name in new[]
            {
                "Curry Powder",
                "Granny Smith Apples",
                "Paper Towels",
                "Romaine Lettuce",
            }
        )
        {
            await quickInput.FillAsync(name);
            await Page.Locator("button.quick-add-submit-btn").ClickAsync();
            await Expect(activeCard.Locator(".shopping-item-row", new() { HasText = name }))
                .ToBeVisibleAsync();
        }

        var headings = activeCard.Locator(".category-heading");
        await Expect(headings).ToHaveCountAsync(3);
        await Expect(headings.Nth(0)).ToContainTextAsync("Produce");
        await Expect(headings.Nth(1)).ToContainTextAsync("Spices & Seasonings");
        await Expect(headings.Nth(2)).ToContainTextAsync("Other");

        var produce = activeCard.Locator("section.category-group[data-category='Produce']");
        await Expect(produce.Locator(".shopping-item-row")).ToHaveCountAsync(2);
        await Expect(produce).ToContainTextAsync("Granny Smith Apples");
        await Expect(produce).ToContainTextAsync("Romaine Lettuce");

        var scrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        var innerWidth = await Page.EvaluateAsync<int>("() => window.innerWidth");
        Assert.IsLessThanOrEqualTo(
            scrollWidth,
            innerWidth,
            $"Grouped list overflows at 360px: scrollWidth={scrollWidth}, innerWidth={innerWidth}"
        );

        var toggle = Page.Locator("[data-testid='group-by-category-toggle']");
        await toggle.ClickAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(headings).ToHaveCountAsync(0);
        await Expect(activeCard.Locator(".shopping-item-row")).ToHaveCountAsync(4);

        // The flat preference survives a reload (re-select the populated test list on mobile).
        await Page.ReloadAsync();
        await Page.Locator("mat-select[aria-label='Select shopping list']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = listName }).ClickAsync();
        await Expect(Page.Locator("[data-testid='group-by-category-toggle']"))
            .ToHaveAttributeAsync("aria-pressed", "false");
        await Page.Locator("[data-testid='group-by-category-toggle']").ClickAsync();
        await Expect(Page.Locator(".active-items-card .category-heading")).Not.ToHaveCountAsync(0);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_MultipleNamedLists_QuickAdd_Edit_CheckOffAndClear()
    {
        await RegisterAndLoginAsync();
        await EnsureShoppingListExistsViaApiAsync("Weekly Groceries", isPinned: true);

        await Page.Locator("nav.desktop-nav a", new() { HasText = "Shop" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));

        // 1. Create a new list "Costco Run"
        await Page.Locator("button.new-list-btn").ClickAsync();
        var listDialog = Page.Locator("mat-dialog-container");
        await Expect(listDialog.Locator("h2")).ToContainTextAsync("New Shopping List");

        await listDialog.Locator("input[formcontrolname='name']").FillAsync("Costco Run");
        await listDialog
            .Locator("button[type='submit']", new() { HasText = "Create" })
            .ClickAsync();
        await Expect(listDialog).Not.ToBeVisibleAsync();

        // Verify Costco Run is active in pills
        var costcoPill = Page.Locator(".desktop-list-pills .list-pill.active");
        await Expect(costcoPill).ToContainTextAsync("Costco Run");

        // 2. Quick-add items
        var quickInput = Page.Locator(".quick-add-bar input");
        await quickInput.FillAsync("Paper Towels");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();

        var activeCard = Page.Locator(".active-items-card");
        await Expect(activeCard.Locator(".shopping-item-row", new() { HasText = "Paper Towels" }))
            .ToBeVisibleAsync();

        await quickInput.FillAsync("Rotisserie Chicken");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();
        await Expect(
                activeCard.Locator(".shopping-item-row", new() { HasText = "Rotisserie Chicken" })
            )
            .ToBeVisibleAsync();

        // 3. Edit "Paper Towels" with quantity and notes via item overflow menu
        var paperTowelsRow = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Paper Towels" }
        );
        await paperTowelsRow.Locator(".shopping-item-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Edit Paper Towels']").ClickAsync();

        var itemDialog = Page.Locator("mat-dialog-container");
        await Expect(itemDialog.Locator("h2")).ToContainTextAsync("Edit Item");
        await itemDialog.Locator("input[formcontrolname='quantity']").FillAsync("2");
        await itemDialog
            .Locator("input[formcontrolname='notes']")
            .FillAsync("Bulk pack from warehouse");
        await itemDialog.Locator("button", new() { HasText = "Save Changes" }).ClickAsync();
        await Expect(itemDialog).Not.ToBeVisibleAsync();

        // Verify updated badge and notes
        await Expect(paperTowelsRow.Locator(".item-qty-badge")).ToContainTextAsync("2");
        await Expect(paperTowelsRow.Locator(".item-notes"))
            .ToContainTextAsync("Bulk pack from warehouse");

        // 4. Check off "Paper Towels"
        await paperTowelsRow.Locator("mat-checkbox").ClickAsync();

        // Verify moved into Checked Off section
        var checkedSection = Page.Locator(".checked-items-section");
        await Expect(checkedSection).ToBeVisibleAsync();
        await Expect(checkedSection).ToContainTextAsync("Checked Off (1)");
        await Expect(
                checkedSection.Locator(".shopping-item-row", new() { HasText = "Paper Towels" })
            )
            .ToBeVisibleAsync();

        // Rotisserie Chicken stays active
        await Expect(
                activeCard.Locator(".shopping-item-row", new() { HasText = "Rotisserie Chicken" })
            )
            .ToBeVisibleAsync();

        // 5. Clear Checked Items
        await checkedSection.Locator("button.clear-checked-btn").ClickAsync();
        await Expect(checkedSection).Not.ToBeVisibleAsync();
        await Expect(
                activeCard.Locator(".shopping-item-row", new() { HasText = "Rotisserie Chicken" })
            )
            .ToBeVisibleAsync();

        // 6. Switch back to "Weekly Groceries" and verify independent list
        var weeklyPill = Page.Locator(
            ".desktop-list-pills .list-pill",
            new() { HasText = "Weekly Groceries" }
        );
        await weeklyPill.ClickAsync();
        await Expect(Page.Locator(".desktop-list-pills .list-pill.active"))
            .ToContainTextAsync("Weekly Groceries");
        await Expect(
            activeCard.Locator(".shopping-item-row", new() { HasText = "Rotisserie Chicken" })
        )
            .Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_AddFromRecipeDetail_AndMobileViewport_360px_RendersCleanly()
    {
        await RegisterAndLoginAsync();
        await EnsureShoppingListExistsViaApiAsync("Weekly Groceries", isPinned: true);

        var recipeTitle = $"Mojito Chicken {Guid.NewGuid():N}"[..18];

        // 1. Create Recipe with 2 Whole Limes (base 4 servings)
        await CreateRecipeWithIngredientsAsync(recipeTitle, 4, ("Limes", 2m, "Whole"));

        // 2. On Recipe Detail: scale servings to 8 via 2x multiplier and click "Add to List"
        await Page.Locator("button.mult-chip", new() { HasText = "2x" }).ClickAsync();

        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        var addToListBtn = Page.Locator("button[aria-label='Add ingredients to shopping list']");
        await Expect(addToListBtn).ToBeVisibleAsync();
        await addToListBtn.ClickAsync();

        var addDialog = Page.Locator("mat-dialog-container");
        await Expect(addDialog.Locator("h2")).ToContainTextAsync("Add to Shopping List");

        await addDialog.Locator("button", new() { HasText = "Add Ingredients" }).ClickAsync();
        await Expect(addDialog).Not.ToBeVisibleAsync();

        // 3. Switch to 360x640 mobile viewport
        await Page.SetViewportSizeAsync(360, 640);

        // Navigate via mobile bottom navigation
        var shopTab = Page.Locator("nav.mobile-bottom-nav a[aria-label='Shop']");
        await Expect(shopTab).ToBeVisibleAsync();
        await shopTab.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));
        await Expect(shopTab).ToHaveClassAsync(new Regex(".*active-tab.*"));

        // Verify zero horizontal overflow at 360px
        var scrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        var innerWidth = await Page.EvaluateAsync<int>("() => window.innerWidth");
        Assert.IsLessThanOrEqualTo(
            scrollWidth,
            innerWidth,
            $"Page horizontally overflows at 360px: scrollWidth={scrollWidth}, innerWidth={innerWidth}"
        );

        // 4. Verify "Limes" scaled to 4 whole on active checklist
        var activeCard = Page.Locator(".active-items-card");
        var limesRow = activeCard.Locator(".shopping-item-row", new() { HasText = "Limes" });
        await Expect(limesRow).ToBeVisibleAsync();
        await Expect(limesRow.Locator(".item-qty-badge")).ToContainTextAsync("4");

        // 5. Quick-add "Avocados" at 360px
        await Page.Locator(".quick-add-bar input").FillAsync("Avocados");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();

        var avoRow = activeCard.Locator(".shopping-item-row", new() { HasText = "Avocados" });
        await Expect(avoRow).ToBeVisibleAsync();

        // 6. Check off Avocados with touch-friendly checkbox
        await avoRow.Locator("mat-checkbox").ClickAsync();

        var checkedSection = Page.Locator(".checked-items-section");
        await Expect(checkedSection).ToBeVisibleAsync();
        await Expect(checkedSection).ToContainTextAsync("Checked Off (1)");

        // 7. Verify horizontal overflow remains zero after dynamic interactions
        scrollWidth = await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        innerWidth = await Page.EvaluateAsync<int>("() => window.innerWidth");
        Assert.IsLessThanOrEqualTo(
            scrollWidth,
            innerWidth,
            $"Page horizontally overflows at 360px after interactions: scrollWidth={scrollWidth}, innerWidth={innerWidth}"
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_FromMealPlan_DefaultsToDefaultList_AndSupportsCreatingNewWeeklyListInline()
    {
        await RegisterAndLoginAsync();
        var recipeTitle = $"Skillet Lasagna {Guid.NewGuid():N}"[..20];

        await CreateRecipeWithIngredientsAsync(recipeTitle, 4, ("Ground Beef", 2m, "Pound"));

        // Schedule recipe on Meal Plan
        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Plan meal']").ClickAsync();
        var planDialog = Page.Locator("mat-dialog-container");
        await Expect(planDialog.Locator("h2")).ToContainTextAsync("Plan a Meal");
        await planDialog
            .Locator("button[color='primary']", new() { HasText = "Plan Meal" })
            .ClickAsync();
        await Expect(planDialog).Not.ToBeVisibleAsync();

        // Navigate to Meal Plan and click Shop Week
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Meal Plan" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/meal-plan.*"));

        await Page.Locator("button.shop-week-btn").ClickAsync();
        var genDialog = Page.Locator("mat-dialog-container");
        await Expect(genDialog.Locator("h2")).ToContainTextAsync("Generate Shopping List");

        // Pre-selects Default List by default
        await Expect(genDialog.Locator("mat-select.target-list-select"))
            .ToContainTextAsync("Shopping List");

        // Switching to "Create new list for this week" reveals inline "Week of ..." name
        await genDialog.Locator("mat-select.target-list-select").ClickAsync();
        await Page.Locator("mat-option.new-list-option").ClickAsync();

        var newListNameInput = genDialog.Locator("input.new-list-name-input");
        await Expect(newListNameInput).ToBeVisibleAsync();
        await Expect(newListNameInput).ToHaveValueAsync(new Regex("^Week of "));

        var submitBtn = genDialog.Locator(
            "button[color='primary']",
            new() { HasText = "Create & Generate" }
        );
        await Expect(submitBtn).ToBeEnabledAsync();
        await submitBtn.ClickAsync();
        await Expect(genDialog).Not.ToBeVisibleAsync();

        // Click "Open List" in snackbar to jump directly to the newly created list
        var openListSnackBtn = Page.Locator(
            ".mat-mdc-snack-bar-container button",
            new() { HasText = "Open List" }
        );
        await Expect(openListSnackBtn).ToBeVisibleAsync();
        await openListSnackBtn.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping\\?listId="));
        await Expect(Page.Locator(".desktop-list-pills .list-pill.active"))
            .ToContainTextAsync("Week of ");

        var beefRow = Page.Locator(
            ".active-items-card .shopping-item-row",
            new() { HasText = "Ground Beef" }
        );
        await Expect(beefRow).ToBeVisibleAsync();
        await Expect(beefRow.Locator(".item-qty-badge")).ToContainTextAsync("2");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_AddFromRecipeDetail_DefaultsToDefaultList_AndSupportsNewWeeklyListInline()
    {
        await RegisterAndLoginAsync();

        var recipeTitle = $"Herb Flatbread {Guid.NewGuid():N}"[..20];
        await CreateRecipeWithIngredientsAsync(recipeTitle, 4, ("Fresh Cilantro", 2m, "Bunch"));

        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Add ingredients to shopping list']").ClickAsync();

        var addDialog = Page.Locator("mat-dialog-container");
        await Expect(addDialog.Locator("h2")).ToContainTextAsync("Add to Shopping List");

        // Pre-selects the permanent Default List
        await Expect(addDialog.Locator("mat-select.target-list-select"))
            .ToContainTextAsync("Shopping List");

        // Switching to "Create new list for this week" creates a weekly list inline
        await addDialog.Locator("mat-select.target-list-select").ClickAsync();
        await Page.Locator("mat-option.new-list-option").ClickAsync();

        var newListNameInput = addDialog.Locator("input.new-list-name-input");
        await Expect(newListNameInput).ToBeVisibleAsync();
        await Expect(newListNameInput).ToHaveValueAsync(new Regex("^Week of "));

        var submitBtn = addDialog.Locator(
            "button[color='primary']",
            new() { HasText = "Create & Add Ingredients" }
        );
        await Expect(submitBtn).ToBeEnabledAsync();
        await submitBtn.ClickAsync();
        await Expect(addDialog).Not.ToBeVisibleAsync();

        var viewListSnackBtn = Page.Locator(
            ".mat-mdc-snack-bar-container button",
            new() { HasText = "View List" }
        );
        await Expect(viewListSnackBtn).ToBeVisibleAsync();
        await viewListSnackBtn.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping\\?listId="));
        await Expect(Page.Locator(".desktop-list-pills .list-pill.active"))
            .ToContainTextAsync("Week of ");

        var cilantroRow = Page.Locator(
            ".active-items-card .shopping-item-row",
            new() { HasText = "Fresh Cilantro" }
        );
        await Expect(cilantroRow).ToBeVisibleAsync();
        await Expect(cilantroRow.Locator(".item-qty-badge")).ToContainTextAsync("2");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_AddFromRecipeDetail_IntoExistingPopulatedList_ConsolidatesWithoutError()
    {
        await RegisterAndLoginAsync();
        await EnsureFoodItemExistsViaApiAsync("Unsalted Butter", isPantryStaple: false);
        await EnsureFoodItemExistsViaApiAsync("Wild Blueberries", isPantryStaple: false);
        await EnsureShoppingListExistsViaApiAsync("Weekend Baking", isPinned: true);

        // 1. Seed existing "Weekend Baking" list with Unsalted Butter (1 cup) from an initial recipe
        var crustTitle = $"Pie Crust {Guid.NewGuid():N}"[..18];
        await CreateRecipeWithIngredientsAsync(crustTitle, 8, ("Unsalted Butter", 1m, "Cup"));

        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Add ingredients to shopping list']").ClickAsync();
        var seedDialog = Page.Locator("mat-dialog-container");
        await Expect(seedDialog.Locator("h2")).ToContainTextAsync("Add to Shopping List");
        await seedDialog.Locator("mat-select.target-list-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Weekend Baking" }).First.ClickAsync();
        await seedDialog
            .Locator("button[color='primary']", new() { HasText = "Add Ingredients" })
            .ClickAsync();
        await Expect(seedDialog).Not.ToBeVisibleAsync();

        // 2. Create Blueberry Pie recipe with overlapping Unsalted Butter (0.5 cup) + Wild Blueberries (4 cups)
        var pieTitle = $"Blueberry Pie {Guid.NewGuid():N}"[..20];
        await CreateRecipeWithIngredientsAsync(
            pieTitle,
            8,
            ("Unsalted Butter", 0.5m, "Cup"),
            ("Wild Blueberries", 4m, "Cup")
        );

        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Add ingredients to shopping list']").ClickAsync();

        var addDialog = Page.Locator("mat-dialog-container");
        await Expect(addDialog.Locator("h2")).ToContainTextAsync("Add to Shopping List");

        await addDialog.Locator("mat-select.target-list-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Weekend Baking" }).First.ClickAsync();

        var submitBtn = addDialog.Locator(
            "button[color='primary']",
            new() { HasText = "Add Ingredients" }
        );
        await Expect(submitBtn).ToBeEnabledAsync();
        await submitBtn.ClickAsync();
        await Expect(addDialog).Not.ToBeVisibleAsync();

        var viewListSnackBtn = Page.Locator(
            ".mat-mdc-snack-bar-container button",
            new() { HasText = "View List" }
        );
        await Expect(viewListSnackBtn).ToBeVisibleAsync();
        await viewListSnackBtn.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping\\?listId="));
        var activeCard = Page.Locator(".active-items-card");

        var butterRow = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Unsalted Butter" }
        );
        await Expect(butterRow).ToBeVisibleAsync();
        await Expect(butterRow.Locator(".item-qty-badge")).ToContainTextAsync("1 1/2 cups");
        await Expect(butterRow.Locator(".provenance-chip")).ToHaveCountAsync(2);
        await Expect(butterRow.Locator(".provenance-chip", new() { HasText = crustTitle }))
            .ToBeVisibleAsync();
        await Expect(butterRow.Locator(".provenance-chip", new() { HasText = pieTitle }))
            .ToBeVisibleAsync();

        var berriesRow = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Wild Blueberries" }
        );
        await Expect(berriesRow).ToBeVisibleAsync();
        await Expect(berriesRow.Locator(".item-qty-badge")).ToContainTextAsync("1 qt");

        await Page.SetViewportSizeAsync(360, 740);
        var scrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        var innerWidth = await Page.EvaluateAsync<int>("() => window.innerWidth");
        Assert.IsLessThanOrEqualTo(
            scrollWidth,
            innerWidth,
            $"Merged shopping list overflows at 360px: scrollWidth={scrollWidth}, innerWidth={innerWidth}"
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_DefaultList_ProtectsDelete_ClearsAllBuckets_AndSupportsExtraLists()
    {
        await RegisterAndLoginAsync();
        await EnsureFoodItemExistsViaApiAsync("Kosher Salt", isPantryStaple: true);
        await EnsureFoodItemExistsViaApiAsync("Romaine Lettuce", isPantryStaple: false);

        // Create a recipe with both an active item and a pantry staple so we populate all buckets
        var recipeTitle = $"Caesar Salad {Guid.NewGuid():N}"[..18];
        await CreateRecipeWithIngredientsAsync(
            recipeTitle,
            2,
            ("Romaine Lettuce", 2m, "Whole"),
            ("Kosher Salt", 1m, "Teaspoon")
        );

        await Page.Locator("button.recipe-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Add ingredients to shopping list']").ClickAsync();
        var addDialog = Page.Locator("mat-dialog-container");
        await Expect(addDialog.Locator("mat-select.target-list-select"))
            .ToContainTextAsync("Shopping List");
        await addDialog
            .Locator("button[color='primary']", new() { HasText = "Add Ingredients" })
            .ClickAsync();
        await Expect(addDialog).Not.ToBeVisibleAsync();

        // Navigate to /shopping and verify Default List is active first
        await Page.Locator("nav.desktop-nav a", new() { HasText = "Shop" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));
        var activePill = Page.Locator(".desktop-list-pills .list-pill.active");
        await Expect(activePill).ToContainTextAsync("Shopping List");

        // Quick-add an item and check it off so we have active + checked + excluded pantry items
        await Page.Locator(".quick-add-bar input").FillAsync("Croutons");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();
        var activeCard = Page.Locator(".active-items-card");
        var croutonsRow = activeCard.Locator(".shopping-item-row", new() { HasText = "Croutons" });
        await Expect(croutonsRow).ToBeVisibleAsync();
        await croutonsRow.Locator("mat-checkbox").ClickAsync();

        await Expect(Page.Locator(".checked-items-section")).ToBeVisibleAsync();
        await Expect(Page.Locator(".pantry-staples-drawer")).ToBeVisibleAsync();

        // Open options menu on Default List: Rename List and Clear List present, Delete List & Pin hidden
        await Page.Locator("button[aria-label='Shopping list options']").ClickAsync();
        await Expect(Page.Locator(".mat-mdc-menu-item", new() { HasText = "Rename List" }))
            .ToBeVisibleAsync();
        var clearListMenuItem = Page.Locator("button.clear-list-menu-item");
        await Expect(clearListMenuItem).ToBeVisibleAsync();
        await Expect(Page.Locator("button.delete-menu-item")).ToHaveCountAsync(0);

        // Trigger Clear List -> confirm in dialog
        await clearListMenuItem.ClickAsync();
        var confirmDialog = Page.Locator("mat-dialog-container");
        await Expect(confirmDialog.Locator("h2")).ToContainTextAsync("Clear Shopping List");
        await confirmDialog.Locator("button", new() { HasText = "Clear Items" }).ClickAsync();
        await Expect(confirmDialog).Not.ToBeVisibleAsync();

        // Verify active, checked, and pantry buckets are all cleared and pill count resets to (0)
        await Expect(Page.Locator(".empty-items-state")).ToBeVisibleAsync();
        await Expect(Page.Locator(".checked-items-section")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".pantry-staples-drawer")).ToHaveCountAsync(0);
        await Expect(activePill.Locator(".pill-count")).ToContainTextAsync("(0)");

        // Create an extra list and verify it has both Clear List and Delete List
        var extraName = $"Costco {Guid.NewGuid():N}"[..14];
        await Page.Locator("button.new-list-btn").ClickAsync();
        var listDialog = Page.Locator("mat-dialog-container");
        await listDialog.Locator("input[formcontrolname='name']").FillAsync(extraName);
        await listDialog
            .Locator("button[type='submit']", new() { HasText = "Create" })
            .ClickAsync();
        await Expect(listDialog).Not.ToBeVisibleAsync();

        await Expect(Page.Locator(".desktop-list-pills .list-pill.active"))
            .ToContainTextAsync(extraName);

        await Page.Locator("button[aria-label='Shopping list options']").ClickAsync();
        await Expect(Page.Locator("button.clear-list-menu-item")).ToBeVisibleAsync();
        await Expect(Page.Locator("button.delete-menu-item")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");

        // Verify 360px mobile viewport layout has zero horizontal overflow
        await Page.SetViewportSizeAsync(360, 740);
        var scrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        var innerWidth = await Page.EvaluateAsync<int>("() => window.innerWidth");
        Assert.IsLessThanOrEqualTo(
            scrollWidth,
            innerWidth,
            $"Shopping workspace overflows at 360px: scrollWidth={scrollWidth}, innerWidth={innerWidth}"
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_CheckOffItem_ShowsUndoSnackbar_AndRestoresItemOnUndo()
    {
        await RegisterAndLoginAsync();

        await Page.Locator("nav.desktop-nav a", new() { HasText = "Shop" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));

        var quickInput = Page.Locator(".quick-add-bar input");
        var activeCard = Page.Locator(".active-items-card");

        await quickInput.FillAsync("Sourdough Bread");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();
        var breadRow = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Sourdough Bread" }
        );
        await Expect(breadRow).ToBeVisibleAsync();

        await quickInput.FillAsync("Salted Butter");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();
        var butterRow = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Salted Butter" }
        );
        await Expect(butterRow).ToBeVisibleAsync();

        // Check off Sourdough Bread -> moves to Checked Off and displays Undo snackbar
        await breadRow.Locator("mat-checkbox").ClickAsync();

        var checkedSection = Page.Locator(".checked-items-section");
        await Expect(
                checkedSection.Locator(".shopping-item-row", new() { HasText = "Sourdough Bread" })
            )
            .ToBeVisibleAsync();

        var breadSnackBar = Page.Locator(
            ".mat-mdc-snack-bar-container:not([mat-exit])",
            new() { HasText = "Checked off Sourdough Bread" }
        );
        await Expect(breadSnackBar).ToBeVisibleAsync();

        var undoBtn = breadSnackBar.Locator("button", new() { HasText = "Undo" });
        await Expect(undoBtn).ToBeVisibleAsync();
        await undoBtn.ClickAsync();

        // Verify item returns to active list, Checked Off collapses away, and pill count restores
        await Expect(breadRow).ToBeVisibleAsync();
        await Expect(checkedSection).Not.ToBeVisibleAsync();
        await Expect(Page.Locator(".desktop-list-pills .list-pill.active .pill-count"))
            .ToContainTextAsync("(2)");

        // Reload to verify the Undo persisted to the backend
        await Page.ReloadAsync();
        await Expect(
                Page.Locator(
                    ".active-items-card .shopping-item-row",
                    new() { HasText = "Sourdough Bread" }
                )
            )
            .ToBeVisibleAsync();

        // Verify mobile 360px snackbar does not overflow or obscure mobile bottom nav, and Undo works
        await Page.SetViewportSizeAsync(360, 740);
        await butterRow.Locator("mat-checkbox").ClickAsync();

        var butterSnackBar = Page.Locator(
            ".mat-mdc-snack-bar-container:not([mat-exit])",
            new() { HasText = "Checked off Salted Butter" }
        );
        await Expect(butterSnackBar).ToBeVisibleAsync();

        var scrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        var innerWidth = await Page.EvaluateAsync<int>("() => window.innerWidth");
        Assert.IsLessThanOrEqualTo(
            scrollWidth,
            innerWidth,
            $"Shopping workspace with snackbar overflows at 360px: scrollWidth={scrollWidth}, innerWidth={innerWidth}"
        );

        var snackOverlapsNav = await Page.EvaluateAsync<bool>(
            """
            () => {
                const nav = document.querySelector('.mobile-bottom-nav');
                const snack = document.querySelector('mat-snack-bar-container:not([mat-exit])');
                if (!nav || !snack) return true;
                return snack.getBoundingClientRect().bottom > nav.getBoundingClientRect().top + 1;
            }
            """
        );
        Assert.IsFalse(snackOverlapsNav, "Undo snackbar overlapped mobile bottom navigation.");

        await butterSnackBar.Locator("button", new() { HasText = "Undo" }).ClickAsync();
        await Expect(butterRow).ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_GenerateModal_DateLabelsMatchSelectedDates()
    {
        await RegisterAndLoginAsync();

        await Page.Locator("nav.desktop-nav a", new() { HasText = "Meal Plan" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/meal-plan.*"));

        var today = DateOnly.FromDateTime(DateTime.Now);
        var expectedStartDay = today.ToString("ddd", CultureInfo.InvariantCulture);
        var expectedEndDay = today.AddDays(6).ToString("ddd", CultureInfo.InvariantCulture);

        await Page.Locator("button.shop-week-btn").ClickAsync();
        var genDialog = Page.Locator("mat-dialog-container");
        await Expect(genDialog.Locator("h2")).ToContainTextAsync("Generate Shopping List");

        await Expect(genDialog.Locator(".start-date-field mat-label"))
            .ToHaveTextAsync($"Start Date ({expectedStartDay})");
        await Expect(genDialog.Locator(".end-date-field mat-label"))
            .ToHaveTextAsync($"End Date ({expectedEndDay})");

        var startInput = genDialog.Locator("input[formcontrolname='startDate']");
        await startInput.FillAsync("11/4/2026");
        await startInput.PressAsync("Tab");
        await Expect(genDialog.Locator(".start-date-field mat-label"))
            .ToHaveTextAsync("Start Date (Wed)");

        var endInput = genDialog.Locator("input[formcontrolname='endDate']");
        await endInput.FillAsync("11/10/2026");
        await endInput.PressAsync("Tab");
        await Expect(genDialog.Locator(".end-date-field mat-label"))
            .ToHaveTextAsync("End Date (Tue)");

        await startInput.FillAsync("");
        await startInput.BlurAsync();
        await Expect(genDialog.Locator(".start-date-field mat-label"))
            .ToHaveTextAsync("Start Date");

        await genDialog.Locator("button", new() { HasText = "Cancel" }).ClickAsync();
        await Expect(genDialog).Not.ToBeVisibleAsync();

        await Page.Locator("nav.desktop-nav a", new() { HasText = "Shop" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));
        await Page.Locator("button.generate-btn").ClickAsync();

        var shopGenDialog = Page.Locator("mat-dialog-container");
        await Expect(shopGenDialog.Locator("h2")).ToContainTextAsync("Generate Shopping List");
        await Expect(shopGenDialog.Locator(".start-date-field mat-label"))
            .ToHaveTextAsync("Start Date (Sun)");
        await Expect(shopGenDialog.Locator(".end-date-field mat-label"))
            .ToHaveTextAsync("End Date (Sat)");

        await Page.SetViewportSizeAsync(360, 740);
        var scrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        var innerWidth = await Page.EvaluateAsync<int>("() => window.innerWidth");
        Assert.IsLessThanOrEqualTo(
            scrollWidth,
            innerWidth,
            $"Generate Shopping List modal overflows at 360px: scrollWidth={scrollWidth}, innerWidth={innerWidth}"
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShoppingList_SmartQuickAdd_CategoryOverride_UsualStaples_WakeLock_AndOfflineOutbox()
    {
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
        "
        );

        await RegisterAndLoginAsync();

        await Page.Locator("nav.desktop-nav a", new() { HasText = "Shop" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/shopping.*"));

        // 1. Toggle Wake Lock Keep Awake -> Screen Awake
        var wakeBtn = Page.Locator("[data-testid='shopping-wake-lock-toggle']");
        await Expect(wakeBtn).ToBeVisibleAsync();
        await Expect(wakeBtn).ToContainTextAsync("Keep Awake");
        await wakeBtn.ClickAsync();
        await Expect(wakeBtn).ToContainTextAsync("Screen Awake");

        // 2. Smart Quick-Add parses "2 lb Chicken Breast" into structured quantity, unit & name
        var quickInput = Page.Locator(".quick-add-bar input");
        await quickInput.FillAsync("2 lb Chicken Breast");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();

        var activeCard = Page.Locator(".active-items-card");
        var chickenRow = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Chicken Breast" }
        );
        await Expect(chickenRow).ToBeVisibleAsync();
        await Expect(chickenRow.Locator(".item-qty-badge")).ToContainTextAsync("2 lb");

        // 3. Edit item with CategoryOverride -> Produce
        await chickenRow.Locator(".shopping-item-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Edit Chicken Breast']").ClickAsync();
        var itemDialog = Page.Locator("mat-dialog-container");
        await itemDialog.Locator("mat-select[formcontrolname='categoryOverride']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Produce" }).First.ClickAsync();
        await itemDialog.Locator("button", new() { HasText = "Save Changes" }).ClickAsync();
        await Expect(itemDialog).Not.ToBeVisibleAsync();

        var produceGroup = activeCard.Locator("section.category-group[data-category='Produce']");
        await Expect(
                produceGroup.Locator(".shopping-item-row", new() { HasText = "Chicken Breast" })
            )
            .ToBeVisibleAsync();

        // 4. Add "Greek Yogurt" to primary list, switch to secondary list, and 1-tap add via Usual Staples chip
        await quickInput.FillAsync("Greek Yogurt");
        await Page.Locator("button.quick-add-submit-btn").ClickAsync();
        var yogurtRow = activeCard.Locator(
            ".shopping-item-row",
            new() { HasText = "Greek Yogurt" }
        );
        await Expect(yogurtRow).ToBeVisibleAsync();

        await Page.Locator("button.new-list-btn").ClickAsync();
        var listDialog = Page.Locator("mat-dialog-container");
        await listDialog.Locator("input[formcontrolname='name']").FillAsync("Midweek Top-Up");
        await listDialog
            .Locator("button[type='submit']", new() { HasText = "Create" })
            .ClickAsync();
        await Expect(listDialog).Not.ToBeVisibleAsync();

        await Expect(Page.Locator(".desktop-list-pills .list-pill.active"))
            .ToContainTextAsync("Midweek Top-Up");

        var stapleChip = Page.Locator(
            "[data-testid='usual-staple-chip']",
            new() { HasText = "Greek Yogurt" }
        );
        await Expect(stapleChip).ToBeVisibleAsync();
        await stapleChip.ClickAsync();
        await Expect(yogurtRow).ToBeVisibleAsync();

        // Switch back to primary list for offline check-off test
        await Page.Locator(".desktop-list-pills .list-pill", new() { HasText = "Shopping List" })
            .ClickAsync();
        await Expect(chickenRow).ToBeVisibleAsync();

        // 5. Simulate going offline in the supermarket: check off Chicken Breast -> queued offline -> replay on reconnect
        await Context.SetOfflineAsync(true);
        await chickenRow.Locator("mat-checkbox").ClickAsync();

        var outboxPill = Page.Locator("[data-testid='shopping-outbox-pill']");
        await Expect(outboxPill).ToBeVisibleAsync();
        await Expect(outboxPill).ToContainTextAsync("1 queued offline");

        // Reconnect: automatic window:online flush clears the outbox
        await Context.SetOfflineAsync(false);
        await Expect(outboxPill).Not.ToBeVisibleAsync();

        await Page.ReloadAsync();
        await Expect(
                Page.Locator(
                    ".checked-items-section .shopping-item-row",
                    new() { HasText = "Chicken Breast" }
                )
            )
            .ToBeVisibleAsync();
    }
}
