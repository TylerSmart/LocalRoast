using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Maintenance;
using App.Core.Recipes;
using App.Data;
using App.Data.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class Wave4ImprovementsIntegrationTests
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
        _client = _factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
            }
        );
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

    [TestMethod]
    public async Task ShareTargetPost_RedirectsWithSingleUseToken_AndClaimReplayReturnsNotFound()
    {
        await RegisterAndAuthenticateAsync(_client, "w4_share@example.com", "w4share");

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(MinimalPngBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "media", "recipe-card.png");
        form.Add(new StringContent("Grandma Pie"), "title");

        var shareResponse = await _client.PostAsync("/share-target", form);
        Assert.AreEqual(HttpStatusCode.SeeOther, shareResponse.StatusCode);
        var location = shareResponse.Headers.Location?.ToString() ?? string.Empty;
        StringAssert.Contains(location, "shareToken=");

        var token = Uri.UnescapeDataString(location.Split("shareToken=")[1].Split('&')[0]);
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));

        var claimResponse = await _client.PostAsync(
            $"/api/ingestion/jobs/claim-share/{Uri.EscapeDataString(token)}",
            null
        );
        Assert.AreEqual(HttpStatusCode.Accepted, claimResponse.StatusCode);
        var claimedJobs = await claimResponse.Content.ReadFromJsonAsync<
            List<IngestionJobSummaryDto>
        >();
        Assert.IsNotNull(claimedJobs);
        Assert.AreEqual(1, claimedJobs.Count);
        Assert.AreEqual(IngestionChannel.Images, claimedJobs[0].Channel);

        // Replay must fail with 404 (single-use staging token)
        var replayResponse = await _client.PostAsync(
            $"/api/ingestion/jobs/claim-share/{Uri.EscapeDataString(token)}",
            null
        );
        Assert.AreEqual(HttpStatusCode.NotFound, replayResponse.StatusCode);
    }

    [TestMethod]
    public async Task CheckDuplicateUrls_NormalizesTrackingParamsAndTrailingSlash()
    {
        await RegisterAndAuthenticateAsync(_client, "w4_dup@example.com", "w4dup");

        var createResp = await _client.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(
                Title: "Normalized Pasta",
                BaseServings: 4m,
                SourceUrl: "https://example.com/recipes/pasta/",
                Steps: [new RecipeStepInput(Instruction: "Boil water and cook pasta.")]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<RecipeDetailDto>();
        Assert.IsNotNull(created);

        var dupResp = await _client.PostAsJsonAsync(
            "/api/ingestion/jobs/check-duplicates",
            new CheckDuplicateUrlsRequest([
                "http://EXAMPLE.COM/recipes/pasta?utm_source=newsletter&fbclid=abc123",
                "https://example.com/recipes/brand-new-dish",
            ])
        );
        Assert.AreEqual(HttpStatusCode.OK, dupResp.StatusCode);
        var matches = await dupResp.Content.ReadFromJsonAsync<List<DuplicateUrlMatchDto>>();
        Assert.IsNotNull(matches);
        Assert.AreEqual(1, matches.Count);
        Assert.AreEqual(created.Id, matches[0].ExistingRecipeId);
        Assert.AreEqual("Normalized Pasta", matches[0].ExistingRecipeTitle);
    }

    [TestMethod]
    public async Task ManualRecipeCreate_AutoBacklinksAndPromotesWaitingDraft()
    {
        await RegisterAndAuthenticateAsync(_client, "w4_promote@example.com", "w4promote");

        // Seed a ReadyForReview draft referencing "Secret BBQ Sauce"
        Guid waitingJobId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var draft = new IngestionExtractedDraftDto(
                Title: "Pulled Pork Sandwich",
                Description: "Slow roasted pork.",
                BaseServings: 4m,
                YieldDisplay: "4 sandwiches",
                PrepTimeMinutes: 15,
                CookTimeMinutes: 30,
                TotalTimeMinutes: 45,
                Difficulty: RecipeDifficulty.Medium,
                SourceUrl: null,
                SourceName: null,
                SourceAuthor: null,
                CoverImagePath: null,
                ThumbnailImagePath: null,
                Ingredients:
                [
                    new IngestionDraftIngredientDto(
                        SectionName: null,
                        Quantity: 1m,
                        MaxQuantity: null,
                        Unit: MeasurementUnit.Cup,
                        CustomUnitName: null,
                        DisplayName: "Secret BBQ Sauce",
                        PreparationNote: null,
                        IsOptional: false,
                        OriginalRawText: "1 cup Secret BBQ Sauce",
                        IsRecipeReference: true,
                        ReferencedRecipeTitle: "Secret BBQ Sauce"
                    ),
                ],
                Steps:
                [
                    new IngestionDraftStepDto(
                        SectionName: null,
                        Instruction: "Toss warm pork with BBQ sauce and pile onto buns.",
                        Timers: []
                    ),
                ],
                ConfidenceScore: 0.92m
            );

            var job = new IngestionJob
            {
                Id = Guid.NewGuid(),
                Channel = IngestionChannel.RawText,
                Status = IngestionJobStatus.ReadyForReview,
                AutoPublish = true,
                RawText = "Pulled Pork Sandwich with Secret BBQ Sauce",
                DisplayTitle = "Pulled Pork Sandwich",
                ExtractedDraftJson = JsonSerializer.Serialize(draft),
                ConfidenceScore = 0.92m,
                StatusDetail = "Referenced recipe 'Secret BBQ Sauce' is not published yet.",
                CreatedAt = DateTimeOffset.UtcNow,
                ModifiedAt = DateTimeOffset.UtcNow,
            };
            db.IngestionJobs.Add(job);
            await db.SaveChangesAsync();
            waitingJobId = job.Id;
        }

        // Now manually create & publish "Secret BBQ Sauce"
        var sauceResp = await _client.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(
                Title: "Secret BBQ Sauce",
                BaseServings: 2m,
                Status: RecipeStatus.Published,
                Steps: [new RecipeStepInput(Instruction: "Simmer ketchup, vinegar, and spices.")]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, sauceResp.StatusCode);

        // Waiting draft should have been auto-promoted to Published
        var updatedJob = await _client.GetFromJsonAsync<IngestionJobDetailDto>(
            $"/api/ingestion/jobs/{waitingJobId}"
        );
        Assert.IsNotNull(updatedJob);
        Assert.AreEqual(IngestionJobStatus.Published, updatedJob.Status);
        Assert.IsNotNull(updatedJob.ResultingRecipeId);
    }

    [TestMethod]
    public async Task TriageFilters_RevalidateInbox_AndBulkDiscard()
    {
        await RegisterAndAuthenticateAsync(_client, "w4_triage@example.com", "w4triage");

        Guid highCleanId;
        Guid lowIssueId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cleanDraft = new IngestionExtractedDraftDto(
                Title: "Clean Toast",
                Description: null,
                BaseServings: 2m,
                YieldDisplay: null,
                PrepTimeMinutes: 2,
                CookTimeMinutes: 3,
                TotalTimeMinutes: 5,
                Difficulty: RecipeDifficulty.Easy,
                SourceUrl: null,
                SourceName: null,
                SourceAuthor: null,
                CoverImagePath: null,
                ThumbnailImagePath: null,
                Ingredients:
                [
                    new IngestionDraftIngredientDto(
                        SectionName: null,
                        Quantity: 2m,
                        MaxQuantity: null,
                        Unit: MeasurementUnit.Slice,
                        CustomUnitName: null,
                        DisplayName: "Bread",
                        PreparationNote: null,
                        IsOptional: false,
                        OriginalRawText: "2 slices bread",
                        ProposedFoodItemName: "Bread"
                    ),
                ],
                Steps:
                [
                    new IngestionDraftStepDto(null, "Toast bread slices until golden brown.", []),
                ],
                ConfidenceScore: 0.95m
            );
            var issueDraft = cleanDraft with
            {
                Title = "Broken Chili",
                ConfidenceScore = 0.55m,
                ValidationIssues = ["Missing spice quantity"],
            };

            var j1 = new IngestionJob
            {
                Id = Guid.NewGuid(),
                Channel = IngestionChannel.WebUrl,
                Status = IngestionJobStatus.ReadyForReview,
                DisplayTitle = "Clean Toast",
                ExtractedDraftJson = JsonSerializer.Serialize(cleanDraft),
                ConfidenceScore = 0.95m,
                CreatedAt = DateTimeOffset.UtcNow,
                ModifiedAt = DateTimeOffset.UtcNow,
            };
            var j2 = new IngestionJob
            {
                Id = Guid.NewGuid(),
                Channel = IngestionChannel.RawText,
                Status = IngestionJobStatus.ReadyForReview,
                DisplayTitle = "Broken Chili",
                ExtractedDraftJson = JsonSerializer.Serialize(issueDraft),
                ConfidenceScore = 0.55m,
                CreatedAt = DateTimeOffset.UtcNow,
                ModifiedAt = DateTimeOffset.UtcNow,
            };
            db.IngestionJobs.AddRange(j1, j2);
            await db.SaveChangesAsync();
            highCleanId = j1.Id;
            lowIssueId = j2.Id;
        }

        // Filter by channel + diagnosticFilter=with-issues + sort=Confidence
        var withIssues = await _client.GetFromJsonAsync<JsonElement>(
            "/api/ingestion/jobs?page=1&pageSize=25&status=ReadyForReview&channel=RawText&diagnosticFilter=with-issues&sortBy=Confidence&sortDirection=Asc"
        );
        var items = withIssues.GetProperty("items");
        Assert.AreEqual(1, items.GetArrayLength());
        Assert.AreEqual(lowIssueId.ToString(), items[0].GetProperty("id").GetString());

        // Re-validate inbox auto-publishes clean high-confidence job
        var revalResp = await _client.PostAsJsonAsync(
            "/api/ingestion/jobs/revalidate-review",
            new RevalidateReviewInboxRequest(AutoPublishClean: true)
        );
        Assert.AreEqual(HttpStatusCode.OK, revalResp.StatusCode);
        var reval = await revalResp.Content.ReadFromJsonAsync<RevalidateReviewInboxResultDto>();
        Assert.IsNotNull(reval);
        Assert.AreEqual(1, reval.PromotedCount);

        // Bulk discard the remaining issue job
        var bulkResp = await _client.PostAsJsonAsync(
            "/api/ingestion/jobs/bulk-action",
            new BulkIngestionJobActionRequest([lowIssueId], "discard")
        );
        Assert.AreEqual(HttpStatusCode.OK, bulkResp.StatusCode);
        var bulk = await bulkResp.Content.ReadFromJsonAsync<BulkIngestionJobActionResultDto>();
        Assert.IsNotNull(bulk);
        Assert.AreEqual(1, bulk.SucceededCount);
        Assert.AreNotEqual(highCleanId, lowIssueId);
    }

    [TestMethod]
    public async Task ExternalRecipeImport_AndCookbookMarkdownAndPrintableExports()
    {
        await RegisterAndAuthenticateAsync(_client, "w4_io@example.com", "w4io");

        var mealieJson = """
            {
              "name": "Imported Lemon Pasta",
              "description": "Bright and zesty.",
              "recipeServings": 4,
              "prepTime": "PT10M",
              "cookTime": "PT15M",
              "recipeIngredient": [
                { "note": "1 lb spaghetti" },
                { "note": "2 tbsp olive oil" }
              ],
              "recipeInstructions": [
                { "text": "Boil spaghetti until al dente." },
                { "text": "Toss with olive oil and lemon juice." }
              ]
            }
            """;

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(mealieJson));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        form.Add(fileContent, "file", "lemon-pasta.json");
        form.Add(new StringContent("Auto"), "format");

        var importResp = await _client.PostAsync("/api/recipes/import-external", form);
        Assert.AreEqual(HttpStatusCode.OK, importResp.StatusCode);
        var importResult =
            await importResp.Content.ReadFromJsonAsync<ExternalRecipeImportResultDto>();
        Assert.IsNotNull(importResult);
        Assert.AreEqual("Mealie", importResult.DetectedFormat);
        Assert.AreEqual(1, importResult.ImportedCount);

        var mdResp = await _client.GetAsync("/api/recipes/export/markdown");
        Assert.AreEqual(HttpStatusCode.OK, mdResp.StatusCode);
        var mdText = await mdResp.Content.ReadAsStringAsync();
        StringAssert.Contains(mdText, "Imported Lemon Pasta");

        var htmlResp = await _client.GetAsync("/api/recipes/export/printable");
        Assert.AreEqual(HttpStatusCode.OK, htmlResp.StatusCode);
        var htmlText = await htmlResp.Content.ReadAsStringAsync();
        StringAssert.Contains(htmlText, "Imported Lemon Pasta");
        StringAssert.Contains(htmlText, "@media print");
    }

    [TestMethod]
    public async Task BackupPreview_AndScheduledBackupSnapshot()
    {
        await RegisterAndAuthenticateAsync(_client, "w4_backup@example.com", "w4backup");

        await _client.PostAsJsonAsync(
            "/api/recipes",
            new UpsertRecipeRequest(
                Title: "Backup Soup",
                BaseServings: 4m,
                Steps: [new RecipeStepInput(Instruction: "Simmer vegetables in broth.")]
            )
        );

        var exportBytes = await _client.GetByteArrayAsync(
            "/api/account/backup/export?includeMedia=false"
        );
        Assert.IsTrue(exportBytes.Length > 0);

        using var previewForm = new MultipartFormDataContent();
        var zipContent = new ByteArrayContent(exportBytes);
        zipContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        previewForm.Add(zipContent, "file", "backup.zip");

        var previewResp = await _client.PostAsync("/api/account/backup/preview", previewForm);
        Assert.AreEqual(HttpStatusCode.OK, previewResp.StatusCode);
        var preview = await previewResp.Content.ReadFromJsonAsync<BackupArchivePreviewDto>();
        Assert.IsNotNull(preview);
        Assert.AreEqual(1, preview.RecipesCount);
        Assert.AreEqual(1, preview.CurrentRecipesCount);

        var runResp = await _client.PostAsync("/api/account/backup/scheduled/run", null);
        Assert.AreEqual(HttpStatusCode.OK, runResp.StatusCode);
        var createdSnapshot = await runResp.Content.ReadFromJsonAsync<ScheduledBackupFileDto>();
        Assert.IsNotNull(createdSnapshot);
        StringAssert.EndsWith(createdSnapshot.FileName, ".zip");

        var status = await _client.GetFromJsonAsync<ScheduledBackupStatusDto>(
            "/api/account/backup/scheduled"
        );
        Assert.IsNotNull(status);
        Assert.IsTrue(status.Backups.Any(b => b.FileName == createdSnapshot.FileName));
    }
}
