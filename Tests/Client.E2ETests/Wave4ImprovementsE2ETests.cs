using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Wave4ImprovementsE2ETests : E2ETestBase
{
    private static readonly byte[] MinimalPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="
    );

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
    public async Task Item11_QuickCapture_DuplicateUrlWarning_ClipboardPaste_AndShareTargetClaim()
    {
        await RegisterAndLoginAsync();

        var uid = Guid.NewGuid().ToString("N")[..8];
        var existingTitle = $"Existing Dup Pasta {uid}";
        var sourceUrl = $"https://example.com/e2e-dup-pasta-{uid}/";

        await Page.EvaluateAsync(
            """
            async ({ title, sourceUrl }) => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                const res = await fetch('/api/recipes', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'Authorization': `Bearer ${token}`
                    },
                    body: JSON.stringify({
                        title,
                        baseServings: 4,
                        sourceUrl,
                        steps: [{ stepNumber: 1, instruction: 'Boil salted water and cook pasta.' }]
                    })
                });
                if (!res.ok) throw new Error(`Seed recipe failed: ${res.status} ${await res.text()}`);
            }
            """,
            new { title = existingTitle, sourceUrl }
        );

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Expect(Page.Locator(".page-title")).ToContainTextAsync("Recipe Ingestion");

        // 1. Quick Capture Tools panel
        await Page.GetByTestId("capture-tools-toggle").ClickAsync();
        await Expect(Page.GetByTestId("capture-tools-panel")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("copy-bookmarklet-btn")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("copy-shortcut-config-btn")).ToBeVisibleAsync();

        // 2. Duplicate SourceUrl warning (normalized ignoring scheme/case/utm/trailing slash)
        var urlTextarea = Page.Locator("textarea[formControlName='urlsText']");
        await urlTextarea.FillAsync(
            $"http://EXAMPLE.COM/e2e-dup-pasta-{uid}?utm_source=newsletter"
        );
        var dupWarning = Page.GetByTestId("duplicate-url-warning");
        await Expect(dupWarning).ToBeVisibleAsync();
        await Expect(dupWarning).ToContainTextAsync(existingTitle);

        // 3. Synthetic Ctrl+V image clipboard paste switches to Photos tab and attaches preview
        await Page.EvaluateAsync(
            """
            () => {
                const pngBase64 = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=';
                const bytes = Uint8Array.from(atob(pngBase64), c => c.charCodeAt(0));
                const file = new File([bytes], 'pasted-card.png', { type: 'image/png' });
                const dt = new DataTransfer();
                dt.items.add(file);
                const evt = new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true });
                window.dispatchEvent(evt);
            }
            """
        );
        await Expect(Page.Locator(".slots-indicator")).ToContainTextAsync("1 of 6 selected");

        // 4. Web Share Target Level 2 POST multipart/form-data -> 303 redirect -> single-use claim
        var multipart = Context.APIRequest.CreateFormData();
        multipart.Set(
            "media",
            new FilePayload
            {
                Name = "shared-recipe.png",
                MimeType = "image/png",
                Buffer = MinimalPngBytes,
            }
        );
        multipart.Set("title", $"Shared Card {uid}");

        var shareResp = await Context.APIRequest.PostAsync(
            $"{ServerUrl}/share-target",
            new() { Multipart = multipart, MaxRedirects = 0 }
        );
        Assert.AreEqual(303, shareResp.Status);
        Assert.IsTrue(shareResp.Headers.TryGetValue("location", out var location));
        StringAssert.Contains(location, "shareToken=");

        var redirectUrl = location.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? location
            : $"{ServerUrl}{location}";
        await Page.GotoAsync(redirectUrl);

        await Expect(Page).Not.ToHaveURLAsync(new Regex("shareToken="));
        await Expect(Page.Locator(".info-banner")).ToContainTextAsync("Claimed");
        await Expect(Page.Locator(".job-list")).ToContainTextAsync("Photo Scan");

        await AssertNoHorizontalOverflowAsync("/ingest");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Item12_ZeroLlmImport_CookbookExports_TriageFlow_AndBackupPreviewAndSnapshots()
    {
        await RegisterAndLoginAsync();

        var uid = Guid.NewGuid().ToString("N")[..8];
        var importedTitle = $"Mealie Lemon Risotto {uid}";
        var mealieJson = JsonSerializer.Serialize(
            new
            {
                name = importedTitle,
                description = "Bright lemon risotto imported with zero LLM calls.",
                recipeServings = 4,
                prepTime = "PT10M",
                cookTime = "PT25M",
                recipeIngredient = new[] { new { note = "1 cup arborio rice" } },
                recipeInstructions = new[] { new { text = "Stir broth gradually until creamy." } },
            }
        );

        var tempDir = Path.Combine(Path.GetTempPath(), $"LocalRoast_W4_E2E_{uid}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Zero-LLM Mealie Import tab
            var mealiePath = Path.Combine(tempDir, "risotto.json");
            await File.WriteAllTextAsync(mealiePath, mealieJson);

            await Page.GotoAsync($"{ServerUrl}/ingest");
            await Page.GetByTestId("ingest-import-tab").ClickAsync();
            await Page.GetByTestId("external-import-file-input").SetInputFilesAsync(mealiePath);
            await Page.GetByTestId("submit-external-import-btn").ClickAsync();
            var importResult = Page.GetByTestId("external-import-result");
            await Expect(importResult).ToBeVisibleAsync();
            await Expect(importResult).ToContainTextAsync("Mealie");
            await Expect(importResult).ToContainTextAsync("1");

            // 2. Cookbook export button removed; Cook Journal & Surprise Me share equal half-width on mobile + 360px overflow check
            await Page.GotoAsync($"{ServerUrl}/recipes");
            await Expect(Page.Locator(".recipes-page")).ToContainTextAsync(importedTitle);
            await Expect(Page.GetByTestId("cookbook-export-menu-btn")).ToHaveCountAsync(0);

            await Page.SetViewportSizeAsync(360, 800);
            await Page.WaitForTimeoutAsync(150);
            var journalBtn = Page.GetByTestId("cookbook-journal-link");
            var surpriseBtn = Page.GetByTestId("cookbook-surprise-me-btn");
            var newRecipeBtn = Page.Locator(".header-actions a.new-recipe-btn");
            await Expect(journalBtn).ToBeVisibleAsync();
            await Expect(surpriseBtn).ToBeVisibleAsync();
            await Expect(newRecipeBtn).ToBeVisibleAsync();

            var journalBox = await journalBtn.BoundingBoxAsync();
            var surpriseBox = await surpriseBtn.BoundingBoxAsync();
            var newBox = await newRecipeBtn.BoundingBoxAsync();
            Assert.IsNotNull(journalBox);
            Assert.IsNotNull(surpriseBox);
            Assert.IsNotNull(newBox);
            Assert.IsLessThanOrEqualTo(
                2f,
                MathF.Abs(journalBox.Y - surpriseBox.Y),
                "Cook Journal and Surprise Me buttons should share the first header row on mobile."
            );
            Assert.IsLessThanOrEqualTo(
                4f,
                MathF.Abs(journalBox.Width - surpriseBox.Width),
                "Cook Journal and Surprise Me buttons should have equal widths on mobile."
            );
            Assert.IsGreaterThanOrEqualTo(
                140f,
                journalBox.Width,
                "Cook Journal button should span half the mobile page width."
            );
            Assert.IsGreaterThanOrEqualTo(
                journalBox.Width + surpriseBox.Width,
                newBox.Width,
                "New Recipe button should span the full row below Cook Journal and Surprise Me."
            );

            await AssertNoHorizontalOverflowAsync("/recipes");

            // 3. Triage flow: channel/diagnostic filters, bulk discard bar, Approve & Next preserving returnTo
            var job1Id = Guid.NewGuid().ToString();
            var job2Id = Guid.NewGuid().ToString();
            var jobList = new[]
            {
                new
                {
                    id = job1Id,
                    channel = "WebUrl",
                    status = "ReadyForReview",
                    displayTitle = "Triage Dish One",
                    sourceUrl = (string?)null,
                    thumbnailImagePath = (string?)null,
                    confidenceScore = 0.96,
                    statusDetail = "Clean draft",
                    attemptCount = 1,
                    nextRetryAt = (string?)null,
                    resultingRecipeId = (string?)null,
                    resultingRecipeSlug = (string?)null,
                    submittedByUsername = "tester",
                    createdAt = DateTimeOffset.UtcNow.ToString("O"),
                    modifiedAt = DateTimeOffset.UtcNow.ToString("O"),
                },
                new
                {
                    id = job2Id,
                    channel = "WebUrl",
                    status = "ReadyForReview",
                    displayTitle = "Triage Dish Two",
                    sourceUrl = (string?)null,
                    thumbnailImagePath = (string?)null,
                    confidenceScore = 0.91,
                    statusDetail = "Clean draft 2",
                    attemptCount = 1,
                    nextRetryAt = (string?)null,
                    resultingRecipeId = (string?)null,
                    resultingRecipeSlug = (string?)null,
                    submittedByUsername = "tester",
                    createdAt = DateTimeOffset.UtcNow.ToString("O"),
                    modifiedAt = DateTimeOffset.UtcNow.ToString("O"),
                },
            };

            object BuildDetail(string id, string title) =>
                new
                {
                    id,
                    channel = "WebUrl",
                    status = "ReadyForReview",
                    displayTitle = title,
                    extractedDraft = new
                    {
                        title,
                        baseServings = 4,
                        ingredients = new[]
                        {
                            new
                            {
                                displayName = "Salt",
                                quantity = 1,
                                unit = "Tsp",
                                isOptional = false,
                            },
                        },
                        steps = new[]
                        {
                            new
                            {
                                instruction = "Cook until tender.",
                                timers = Array.Empty<object>(),
                            },
                        },
                        confidenceScore = 0.95,
                    },
                };

            var lastJobsUrl = string.Empty;
            await Context.RouteAsync(
                "**/api/ingestion/jobs?*",
                route =>
                {
                    lastJobsUrl = route.Request.Url;
                    return route.FulfillAsync(
                        new()
                        {
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(
                                new
                                {
                                    items = jobList,
                                    totalCount = jobList.Length,
                                    pageNumber = 1,
                                    pageSize = 25,
                                    totalPages = 1,
                                    hasPreviousPage = false,
                                    hasNextPage = false,
                                }
                            ),
                        }
                    );
                }
            );
            await Context.RouteAsync(
                "**/api/ingestion/jobs/bulk-action",
                route =>
                    route.FulfillAsync(
                        new()
                        {
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(
                                new
                                {
                                    succeededCount = 1,
                                    skippedCount = 0,
                                    errors = Array.Empty<string>(),
                                    publishedRecipeIds = Array.Empty<string>(),
                                }
                            ),
                        }
                    )
            );
            await Context.RouteAsync(
                $"**/api/ingestion/jobs/{job1Id}",
                route =>
                    route.FulfillAsync(
                        new()
                        {
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(BuildDetail(job1Id, "Triage Dish One")),
                        }
                    )
            );
            await Context.RouteAsync(
                $"**/api/ingestion/jobs/{job2Id}",
                route =>
                    route.FulfillAsync(
                        new()
                        {
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(BuildDetail(job2Id, "Triage Dish Two")),
                        }
                    )
            );
            await Context.RouteAsync(
                $"**/api/ingestion/jobs/{job1Id}/approve",
                route =>
                    route.FulfillAsync(
                        new()
                        {
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(
                                new { id = Guid.NewGuid().ToString(), title = "Triage Dish One" }
                            ),
                        }
                    )
            );
            await Context.RouteAsync(
                "**/api/ingestion/jobs/*/review-diagnostics",
                route =>
                    route.FulfillAsync(
                        new()
                        {
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(
                                new
                                {
                                    validationIssues = Array.Empty<string>(),
                                    qualityWarnings = Array.Empty<string>(),
                                    targetedDiagnostics = Array.Empty<object>(),
                                }
                            ),
                        }
                    )
            );

            await Page.GotoAsync($"{ServerUrl}/ingest?filter=ReadyForReview");
            await Expect(Page.Locator(".job-card")).ToHaveCountAsync(2);

            await Page.SetViewportSizeAsync(360, 800);
            await Page.WaitForTimeoutAsync(150);
            var retryAllBtn = Page.Locator(".queue-toolbar button.retry-all-tab-btn");
            var retryAllLabel = retryAllBtn.Locator(".mdc-button__label");
            await Expect(Page.GetByTestId("revalidate-inbox-btn")).ToBeVisibleAsync();
            await Expect(retryAllBtn).ToBeVisibleAsync();
            var retryBtnBox = await retryAllBtn.BoundingBoxAsync();
            var retryLabelBox = await retryAllLabel.BoundingBoxAsync();
            Assert.IsNotNull(retryBtnBox);
            Assert.IsNotNull(retryLabelBox);
            Assert.IsLessThanOrEqualTo(
                56f,
                retryBtnBox.Height,
                $"Retry All button wrapped unexpectedly tall on 360px mobile ({retryBtnBox.Height}px)."
            );
            Assert.IsGreaterThanOrEqualTo(
                retryBtnBox.Y - 1f,
                retryLabelBox.Y,
                "Retry All label must stay inside top of button outline."
            );
            Assert.IsLessThanOrEqualTo(
                retryBtnBox.Y + retryBtnBox.Height + 1f,
                retryLabelBox.Y + retryLabelBox.Height,
                "Retry All label must stay inside bottom of button outline."
            );
            Assert.IsGreaterThanOrEqualTo(
                retryBtnBox.X - 1f,
                retryLabelBox.X,
                "Retry All label must stay inside left of button outline."
            );
            Assert.IsLessThanOrEqualTo(
                retryBtnBox.X + retryBtnBox.Width + 1f,
                retryLabelBox.X + retryLabelBox.Width,
                "Retry All label must stay inside right of button outline."
            );
            await AssertNoHorizontalOverflowAsync("/ingest?filter=ReadyForReview");

            await Page.GetByTestId("ingest-channel-filter").ClickAsync();
            await Expect(Page.Locator(".mat-mdc-select-panel")).ToBeVisibleAsync();
            await Page.GetByRole(AriaRole.Option, new() { Name = "Web URL", Exact = true })
                .ClickAsync();
            await Expect(Page.Locator(".mat-mdc-select-panel")).ToHaveCountAsync(0);
            await Page.GetByTestId("ingest-diag-filter").ClickAsync();
            await Expect(Page.Locator(".mat-mdc-select-panel")).ToBeVisibleAsync();
            await Page.GetByRole(AriaRole.Option, new() { Name = "Clean", Exact = true })
                .ClickAsync();
            await Expect(Page.Locator(".mat-mdc-select-panel")).ToHaveCountAsync(0);
            await Expect(Page).ToHaveURLAsync(new Regex("channel=WebUrl"));
            await Expect(Page).ToHaveURLAsync(new Regex("diag=clean"));
            StringAssert.Contains(lastJobsUrl, "channel=WebUrl");
            StringAssert.Contains(lastJobsUrl, "diagnosticFilter=clean");

            await Page.GetByTestId("job-select-checkbox").First.ClickAsync();
            await Expect(Page.GetByTestId("ingest-bulk-bar")).ToBeVisibleAsync();
            await Page.GetByTestId("bulk-discard-jobs-btn").ClickAsync();
            await Expect(Page.Locator(".info-banner"))
                .ToContainTextAsync("Bulk action: 1 discarded");

            // Review Side-by-Side link preserves returnTo, Approve & Next advances to job2
            await Page.Locator(".review-action-btn").First.ClickAsync();
            await Expect(Page).ToHaveURLAsync(new Regex($"/ingest/review/{job1Id}"));
            await Expect(Page).ToHaveURLAsync(new Regex("returnTo="));
            await Page.GetByTestId("approve-and-next-btn").ClickAsync();
            await Expect(Page).ToHaveURLAsync(new Regex($"/ingest/review/{job2Id}"));
            await Expect(Page).ToHaveURLAsync(new Regex("returnTo="));

            await Context.UnrouteAllAsync(new() { Behavior = UnrouteBehavior.Wait });

            // 4. Scheduled local backup snapshot + pre-restore dry-run preview card
            await Page.GotoAsync($"{ServerUrl}/recipes");
            var exportBytes = await Page.EvaluateAsync<byte[]>(
                """
                async () => {
                    const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                    const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                    const res = await fetch('/api/account/backup/export?includeMedia=false', {
                        headers: { 'Authorization': `Bearer ${token}` }
                    });
                    if (!res.ok) throw new Error(`Export failed: ${res.status}`);
                    return Array.from(new Uint8Array(await res.arrayBuffer()));
                }
                """
            );
            var backupZipPath = Path.Combine(tempDir, "preview-backup.zip");
            await File.WriteAllBytesAsync(backupZipPath, exportBytes);

            await Page.Locator("button.account-menu-btn, button[aria-label*='Account' i]")
                .First.ClickAsync();
            await Page.GetByRole(
                    AriaRole.Menuitem,
                    new() { NameRegex = new Regex("Account Settings", RegexOptions.IgnoreCase) }
                )
                .ClickAsync();
            await Page.GetByRole(AriaRole.Tab, new() { Name = "Data Management" }).ClickAsync();

            var scheduledPanel = Page.GetByTestId("scheduled-backups-panel");
            await Expect(scheduledPanel).ToBeVisibleAsync();
            await Page.GetByTestId("run-scheduled-backup-btn").ClickAsync();
            await Expect(scheduledPanel).ToContainTextAsync(".zip");

            await Page.GetByTestId("import-backup-button").ClickAsync();
            await Page.GetByTestId("import-backup-file-input").SetInputFilesAsync(backupZipPath);
            var previewCard = Page.GetByTestId("backup-preview-card");
            await Expect(previewCard).ToBeVisibleAsync();
            await Expect(previewCard).ToContainTextAsync("Archive Preview");
            await Expect(previewCard)
                .ToContainTextAsync(new Regex(@"Recipes\s*[1-9]\d*\s*\(now\s*[1-9]\d*\)"));

            await Page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
