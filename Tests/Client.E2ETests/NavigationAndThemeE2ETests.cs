using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class NavigationAndThemeE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AppShell_DesktopNavigation_SwitchesRoutes_AndUpdatesActiveLink()
    {
        await RegisterAndLoginAsync();

        // Initially on recipes
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes.*"));
        var cookbookLink = Page.Locator("nav.desktop-nav a", new() { HasText = "Cookbook" });
        await Expect(cookbookLink).ToHaveClassAsync(new Regex(".*active-nav-link.*"));

        // Click Food Catalog
        var catalogLink = Page.Locator("nav.desktop-nav a", new() { HasText = "Food Catalog" });
        await catalogLink.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/catalog.*"));
        await Expect(catalogLink).ToHaveClassAsync(new Regex(".*active-nav-link.*"));

        // Navigate back to Cookbook
        await cookbookLink.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes.*"));
        await Expect(cookbookLink).ToHaveClassAsync(new Regex(".*active-nav-link.*"));
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AppShell_TabletAndIntermediateViewports_AllNavButtonsFullyVisibleWithoutOverlap()
    {
        await RegisterAndLoginAsync();

        int[] widths =
        [
            769,
            820,
            900,
            901,
            960,
            961,
            1024,
            1133,
            1200,
            1280,
            1281,
            1366,
            1440,
            1920,
        ];

        foreach (var width in widths)
        {
            await Page.SetViewportSizeAsync(width, 768);

            var desktopNav = Page.Locator("nav.desktop-nav");
            await Expect(desktopNav).ToBeVisibleAsync();

            var metrics = await Page.EvaluateAsync<NavMetrics>(
                @"() => {
                    const brand = document.querySelector('.brand-section').getBoundingClientRect();
                    const nav = document.querySelector('nav.desktop-nav');
                    const navRect = nav.getBoundingClientRect();
                    const actions = document.querySelector('.top-actions').getBoundingClientRect();
                    const links = Array.from(nav.querySelectorAll('a.nav-link'));
                    const firstLink = links[0].getBoundingClientRect();
                    const firstIcon = links[0].querySelector('mat-icon').getBoundingClientRect();
                    const lastLink = links[links.length - 1].getBoundingClientRect();
                    const lastLabel = links[links.length - 1].querySelector('span:not(.mat-mdc-button-persistent-ripple):not(.mat-focus-indicator):not(.mat-mdc-button-touch-target)').getBoundingClientRect();

                    return {
                        navClientWidth: nav.clientWidth,
                        navScrollWidth: nav.scrollWidth,
                        navTop: navRect.top,
                        brandBottom: brand.bottom,
                        actionsBottom: actions.bottom,
                        brandRight: brand.right,
                        navLeft: navRect.left,
                        navRight: navRect.right,
                        actionsLeft: actions.left,
                        firstLinkLeft: firstLink.left,
                        firstIconLeft: firstIcon.left,
                        lastLinkRight: lastLink.right,
                        lastLabelRight: lastLabel.right
                    };
                }"
            );

            Assert.IsLessThanOrEqualTo(
                metrics.NavClientWidth + 1,
                metrics.NavScrollWidth,
                $"At {width}px, desktop-nav overflowed (scrollWidth={metrics.NavScrollWidth}, clientWidth={metrics.NavClientWidth})."
            );
            if (width < 1440)
            {
                Assert.IsGreaterThanOrEqualTo(
                    Math.Max(metrics.BrandBottom, metrics.ActionsBottom) - 0.5,
                    metrics.NavTop,
                    $"At {width}px, tablet navigation must sit below the brand and account controls."
                );
            }
            else
            {
                Assert.IsGreaterThanOrEqualTo(
                    metrics.BrandRight - 0.5,
                    metrics.FirstLinkLeft,
                    $"At {width}px, navigation overlaps the brand."
                );
                Assert.IsLessThanOrEqualTo(
                    metrics.ActionsLeft + 0.5,
                    metrics.LastLinkRight,
                    $"At {width}px, navigation overlaps account controls."
                );
            }
            Assert.IsGreaterThanOrEqualTo(
                metrics.NavLeft - 0.5,
                metrics.FirstIconLeft,
                $"At {width}px, Cookbook icon is clipped on the left (navLeft={metrics.NavLeft}, firstIconLeft={metrics.FirstIconLeft})."
            );
            Assert.IsLessThanOrEqualTo(
                metrics.NavRight + 0.5,
                metrics.LastLabelRight,
                $"At {width}px, Food Catalog label is clipped on the right (lastLabelRight={metrics.LastLabelRight}, navRight={metrics.NavRight})."
            );
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AppShell_MobileNavigation_360pxViewport_RendersBottomBar()
    {
        await RegisterAndLoginAsync();

        // Set to 360px mobile viewport
        await Page.SetViewportSizeAsync(360, 640);

        // Verify desktop nav hidden, 4-tab mobile bottom nav visible
        await Expect(Page.Locator("nav.desktop-nav")).Not.ToBeVisibleAsync();
        var mobileNav = Page.Locator("nav.mobile-bottom-nav");
        await Expect(mobileNav).ToBeVisibleAsync();
        await Expect(mobileNav.Locator(".mobile-tab")).ToHaveCountAsync(4);

        // Open Catalog via user menu on mobile
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.GetByTestId("nav-catalog-menu-item").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/catalog.*"));
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Canonical Food Catalog");

        // Tap Cookbook in mobile nav
        var cookbookTab = mobileNav.Locator("a", new() { HasText = "Cookbook" });
        await cookbookTab.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes.*"));
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Cookbook");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ThemeAndUserMenu_OpensDialogs_AndLogsOut()
    {
        var (username, _) = await RegisterAndLoginAsync();

        // 1. Open Theme Customizer Dialog
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        var customizeBtn = Page.Locator(
            "button[role='menuitem']",
            new() { HasText = "Customize Theme" }
        );
        await customizeBtn.ClickAsync();

        var dialog = Page.Locator("mat-dialog-container");
        await Expect(dialog.Locator("h2")).ToContainTextAsync("Theme & Appearance");
        await dialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        // 2. Open User Menu and Logout
        var userMenuBtn = Page.Locator("button.user-profile-btn");
        await userMenuBtn.ClickAsync();
        var logoutBtn = Page.Locator("button[role='menuitem']", new() { HasText = "Log Out" });
        await logoutBtn.ClickAsync();

        // Verify returned to login page
        await Expect(Page).ToHaveURLAsync(new Regex(".*/login.*"));
        await Expect(Page.Locator("h1")).ToContainTextAsync("Welcome to LocalRoast");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AccountSettings_ResetApplicationData_RequiresConfirmation_AndClearsData()
    {
        await RegisterAndLoginAsync();

        // Create a recipe so there is data to reset
        await CreateRecipeWithIngredientViaApiAsync("Grandma Stew", "Beef");

        // 1. Open User Menu -> Account Settings
        await Page.Locator("button.user-profile-btn").ClickAsync();
        var accountSettingsMenuItem = Page.Locator(
            "button[role='menuitem']",
            new() { HasText = "Account Settings" }
        );
        await accountSettingsMenuItem.ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();

        // 2. Click Data tab
        var dataTab = accountDialog.Locator(".mat-mdc-tab", new() { HasText = "Data" });
        await dataTab.ClickAsync();

        var openResetBtn = accountDialog.Locator("button.reset-data-button");
        await Expect(openResetBtn).ToBeVisibleAsync();
        await openResetBtn.ClickAsync();

        // 4. Verify Reset App Data dialog opens
        var resetDialog = Page.Locator("app-reset-app-data-dialog");
        await Expect(resetDialog).ToBeVisibleAsync();

        var confirmBtn = resetDialog.Locator("button.destructive-btn");
        // Button should be disabled before typing DELETE
        await Expect(confirmBtn).ToBeDisabledAsync();

        // 5. Type confirmation text
        var confirmInput = resetDialog.Locator(
            "input[aria-label='Confirm data reset by typing DELETE']"
        );
        await confirmInput.FillAsync("DELETE");

        // Button should become enabled
        await Expect(confirmBtn).ToBeEnabledAsync();

        // 6. Submit reset
        await confirmBtn.ClickAsync();

        // Dialogs close
        await Expect(resetDialog).Not.ToBeVisibleAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        // Verify Cookbook now has empty state (recipe was wiped)
        await Page.GotoAsync($"{ServerUrl}/recipes");
        await Expect(Page.GetByTestId("cookbook-quickstart-empty")).ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ResetAppData_WithKeepIngestionJobsChecked_RequeuesJobsAndKeepsReferencedCollections()
    {
        await RegisterAndLoginAsync();

        // Pause background queue so re-queued job stays in Queued for assertion
        // and seed referenced/unreferenced collections + a published ingestion job.
        var seededJobId = await Page.EvaluateAsync<string>(
            @"async () => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${token}`
                };

                await fetch('/api/llm-settings/workflows', {
                    method: 'PUT',
                    headers,
                    body: JSON.stringify({ enableIngestion: false, autoResumeQueue: false })
                });

                const bookRes = await fetch('/api/collections', {
                    method: 'POST',
                    headers,
                    body: JSON.stringify({ name: 'Cookbook Imports', description: 'Book', sortOrder: 1 })
                });
                const bookCol = await bookRes.json();

                await fetch('/api/collections', {
                    method: 'POST',
                    headers,
                    body: JSON.stringify({ name: 'Extra Unused Collection', description: 'Temp', sortOrder: 2 })
                });

                const jobRes = await fetch('/api/ingestion/jobs/text', {
                    method: 'POST',
                    headers,
                    body: JSON.stringify({
                        rawText: 'Ingredients:\n- 1 cup oats\nInstructions:\nCook oats.',
                        titleHint: 'Morning Oats',
                        collectionIds: [bookCol.id]
                    })
                });
                const job = await jobRes.json();

                await fetch(`/api/ingestion/jobs/${job.id}/approve`, {
                    method: 'POST',
                    headers,
                    body: JSON.stringify({
                        title: 'Morning Oats',
                        description: 'Warm breakfast',
                        suggestedCollectionIds: [bookCol.id],
                        ingredients: [
                            {
                                quantity: 1,
                                unit: 'Cup',
                                isNewFoodItem: true,
                                proposedFoodItemName: 'Rolled Oats',
                                createNewFoodItem: true,
                                displayName: 'rolled oats'
                            }
                        ],
                        steps: [{ instruction: 'Cook oats.' }]
                    })
                });

                return job.id;
            }"
        );

        // 1. Open User Menu -> Account Settings -> Data tab -> Reset App Data
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();

        await accountDialog.Locator(".mat-mdc-tab", new() { HasText = "Data" }).ClickAsync();
        await accountDialog.Locator("button.reset-data-button").ClickAsync();

        var resetDialog = Page.Locator("app-reset-app-data-dialog");
        await Expect(resetDialog).ToBeVisibleAsync();

        // 2. Toggle 'Reset and re-queue ingestion jobs' option
        var keepJobsCheckbox = resetDialog.Locator("[data-testid='keep-ingestion-jobs-checkbox']");
        await keepJobsCheckbox.ClickAsync();

        await Expect(resetDialog.Locator(".will-keep"))
            .ToContainTextAsync("Non-discarded ingestion jobs");
        var confirmBtn = resetDialog.Locator("button.destructive-btn");
        await Expect(confirmBtn).ToContainTextAsync("Reset data & re-queue jobs");

        // 3. Confirm and submit
        await resetDialog
            .Locator("input[aria-label='Confirm data reset by typing DELETE']")
            .FillAsync("DELETE");
        await Expect(confirmBtn).ToBeEnabledAsync();
        await confirmBtn.ClickAsync();

        await Expect(resetDialog).Not.ToBeVisibleAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        // 4. Verify recipes were wiped while referenced collection remains and unreferenced collection is deleted
        await Page.GotoAsync($"{ServerUrl}/recipes");
        await Expect(Page.GetByTestId("cookbook-quickstart-empty")).ToBeVisibleAsync();

        var state = await Page.EvaluateAsync<string>(
            @"async (jobId) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const headers = { 'Authorization': `Bearer ${token}` };

                const colRes = await fetch('/api/collections', { headers });
                const cols = await colRes.json();
                const colNames = cols.map(c => c.name);

                const jobRes = await fetch(`/api/ingestion/jobs/${jobId}`, { headers });
                const job = await jobRes.json();

                return JSON.stringify({ colNames, status: job.status, recipeId: job.resultingRecipeId });
            }",
            seededJobId
        );

        StringAssert.Contains(state, "Cookbook Imports");
        Assert.IsFalse(state.Contains("Extra Unused Collection", StringComparison.Ordinal));
        StringAssert.Contains(state, "\"status\":\"Queued\"");
        StringAssert.Contains(state, "\"recipeId\":null");

        // 5. Verify Ingestion Hub visibly displays the re-queued job
        await Page.GotoAsync($"{ServerUrl}/ingest");
        var jobCard = Page.Locator(".job-card", new() { HasText = "Morning Oats" });
        await Expect(jobCard).ToBeVisibleAsync();
        await Expect(jobCard.Locator(".status-badge")).ToContainTextAsync("Queued");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Branding_SvgLogoAndFavicon_LoadCleanlyAcrossLoginAndAppShell()
    {
        await Page.GotoAsync($"{ServerUrl}/login");

        // Verify SVG favicon and web manifest links are wired and served cleanly
        var svgIconHref = await Page.Locator("link[rel='icon'][type='image/svg+xml']")
            .GetAttributeAsync("href");
        Assert.AreEqual("favicon.svg", svgIconHref);

        var faviconResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/favicon.svg");
        Assert.AreEqual(200, faviconResponse.Status);
        var manifestResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/site.webmanifest");
        Assert.AreEqual(200, manifestResponse.Status);

        // Verify Login header and hero emblem inline SVG marks render cleanly
        var loginHeaderSvg = Page.Locator(".brand-badge svg.brand-mark-svg");
        var loginEmblemSvg = Page.Locator(".auth-brand-emblem svg.brand-mark-svg");
        await Expect(loginHeaderSvg).ToBeVisibleAsync();
        await Expect(loginEmblemSvg).ToBeVisibleAsync();
        Assert.IsTrue(
            await loginHeaderSvg.EvaluateAsync<bool>(
                "el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; }"
            )
        );
        Assert.IsTrue(
            await loginEmblemSvg.EvaluateAsync<bool>(
                "el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; }"
            )
        );

        // Authenticate and verify AppShell inline SVG brand mark on desktop & 360px mobile viewports
        await RegisterAndLoginAsync();

        var shellBrandSvg = Page.Locator(".top-bar .brand-badge svg.brand-mark-svg");
        await Expect(shellBrandSvg).ToBeVisibleAsync();
        Assert.IsTrue(
            await shellBrandSvg.EvaluateAsync<bool>(
                "el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; }"
            )
        );

        await Page.SetViewportSizeAsync(360, 640);
        await Expect(shellBrandSvg).ToBeVisibleAsync();
        Assert.IsTrue(
            await shellBrandSvg.EvaluateAsync<bool>(
                "el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; }"
            )
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task BackupExportAndImport_ViaAccountSettingsDialog_DownloadsZipAndRestoresAfterReset()
    {
        await RegisterAndLoginAsync();

        // 1. Seed a recipe so the backup contains concrete data
        await CreateRecipeWithIngredientViaApiAsync(
            "Backup Roundtrip Sourdough",
            "Sourdough Starter"
        );

        // 2. Open User Menu -> Account Settings -> Data tab
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        await accountDialog.Locator(".mat-mdc-tab", new() { HasText = "Data" }).ClickAsync();

        var backupCard = accountDialog.Locator(".backup-restore-card").First;
        await Expect(backupCard).ToBeVisibleAsync();

        // Verify mobile responsiveness at 360px width (no horizontal overflow on the backup card)
        await Page.SetViewportSizeAsync(360, 640);
        var hasMobileOverflow = await backupCard.EvaluateAsync<bool>(
            "el => el.scrollWidth > el.clientWidth + 1"
        );
        Assert.IsFalse(hasMobileOverflow, "Backup card should fit within 360px mobile viewport.");
        await Page.SetViewportSizeAsync(1280, 800);

        // 3. Download backup .zip via Download Backup button
        var tempZipPath = Path.Combine(
            Path.GetTempPath(),
            $"e2e-localroast-backup-{Guid.NewGuid():N}.zip"
        );
        try
        {
            var download = await Page.RunAndWaitForDownloadAsync(async () =>
            {
                await accountDialog.Locator("[data-testid='export-backup-button']").ClickAsync();
            });
            await download.SaveAsAsync(tempZipPath);
            Assert.IsTrue(File.Exists(tempZipPath));
            Assert.IsGreaterThan(0, new FileInfo(tempZipPath).Length);

            // 4. Reset app data to verify restore brings back the wiped recipe
            await accountDialog.Locator("button.reset-data-button").ClickAsync();
            var resetDialog = Page.Locator("app-reset-app-data-dialog");
            await Expect(resetDialog).ToBeVisibleAsync();
            await resetDialog
                .Locator("input[aria-label='Confirm data reset by typing DELETE']")
                .FillAsync("DELETE");
            await resetDialog.Locator("button.destructive-btn").ClickAsync();
            await Expect(resetDialog).Not.ToBeVisibleAsync();
            await Expect(accountDialog).Not.ToBeVisibleAsync();

            await Page.GotoAsync($"{ServerUrl}/recipes");
            await Expect(Page.GetByTestId("cookbook-quickstart-empty")).ToBeVisibleAsync();

            // 5. Open Account Settings -> Data tab -> Restore from Backup...
            await Page.Locator("button.user-profile-btn").ClickAsync();
            await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
                .ClickAsync();
            await Expect(accountDialog).ToBeVisibleAsync();
            await accountDialog.Locator(".mat-mdc-tab", new() { HasText = "Data" }).ClickAsync();

            await accountDialog.Locator("[data-testid='import-backup-button']").ClickAsync();
            var importDialog = Page.Locator("app-import-app-data-dialog");
            await Expect(importDialog).ToBeVisibleAsync();

            var confirmImportBtn = importDialog.Locator(
                "[data-testid='confirm-import-backup-button']"
            );
            await Expect(confirmImportBtn).ToBeDisabledAsync();

            await importDialog
                .Locator("[data-testid='import-backup-file-input']")
                .SetInputFilesAsync(tempZipPath);
            await Expect(importDialog.Locator("[data-testid='selected-backup-file-info']"))
                .ToContainTextAsync(".zip");

            await importDialog
                .Locator("[data-testid='import-backup-confirm-input']")
                .FillAsync("IMPORT");
            await Expect(confirmImportBtn).ToBeEnabledAsync();
            await confirmImportBtn.ClickAsync();

            await Expect(importDialog).Not.ToBeVisibleAsync();
            await Expect(accountDialog).Not.ToBeVisibleAsync();

            // 6. Verify restored recipe appears in /recipes
            await Page.GotoAsync($"{ServerUrl}/recipes");
            await Expect(
                    Page.Locator(".recipe-card", new() { HasText = "Backup Roundtrip Sourdough" })
                )
                .ToBeVisibleAsync();
        }
        finally
        {
            if (File.Exists(tempZipPath))
            {
                File.Delete(tempZipPath);
            }
        }
    }

    private sealed class NavMetrics
    {
        public double NavClientWidth { get; set; }
        public double NavScrollWidth { get; set; }
        public double NavTop { get; set; }
        public double BrandBottom { get; set; }
        public double ActionsBottom { get; set; }
        public double BrandRight { get; set; }
        public double NavLeft { get; set; }
        public double NavRight { get; set; }
        public double ActionsLeft { get; set; }
        public double FirstLinkLeft { get; set; }
        public double FirstIconLeft { get; set; }
        public double LastLinkRight { get; set; }
        public double LastLabelRight { get; set; }
    }
}
