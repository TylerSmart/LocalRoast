using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

public sealed class MockLanLlmAndBlogServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    public string BaseUrl { get; }
    public bool SimulateOffline { get; set; }
    public string? ResponsePayload { get; set; }
    public string? Stage6RefinementPayload { get; set; }
    public Dictionary<string, string> ResponsesByModel { get; } =
        new(StringComparer.OrdinalIgnoreCase);
    public List<string> RequestedModels { get; } = [];
    public List<string> ExtraModels { get; } = [];
    public int EmbeddingCallCount { get; private set; }
    public int? LastNumGpu { get; private set; }
    public double? LastTemperature { get; private set; }
    public double? LastTopP { get; private set; }
    public int? LastTopK { get; private set; }
    public string? LastUserPrompt { get; private set; }
    public IReadOnlyList<string>? StreamThinkingChunks { get; set; }
    public TaskCompletionSource? StreamHoldGate { get; set; }

    private MockLanLlmAndBlogServer(WebApplication app, string baseUrl)
    {
        _app = app;
        BaseUrl = baseUrl;
    }

    public static async Task<MockLanLlmAndBlogServer> StartAsync()
    {
        var port = GetFreePort();
        var baseUrl = $"http://127.0.0.1:{port}";

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));

        var app = builder.Build();
        var server = new MockLanLlmAndBlogServer(app, baseUrl);

        app.MapGet(
            "/api/tags",
            () =>
            {
                if (server.SimulateOffline)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                var models = new List<string> { "qwen2.5:14b", "qwen2.5vl:7b" };
                models.AddRange(server.ExtraModels);
                return Results.Ok(new { models = models.Select(m => new { name = m }).ToArray() });
            }
        );

        app.MapPost(
            "/v1/embeddings",
            async (HttpRequest request) =>
            {
                if (server.SimulateOffline)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                server.EmbeddingCallCount++;
                using var body = await JsonDocument.ParseAsync(request.Body);
                var inputs = new List<string>();
                if (body.RootElement.TryGetProperty("input", out var inputProp))
                {
                    if (inputProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in inputProp.EnumerateArray())
                        {
                            inputs.Add(item.GetString() ?? "");
                        }
                    }
                    else if (inputProp.ValueKind == JsonValueKind.String)
                    {
                        inputs.Add(inputProp.GetString() ?? "");
                    }
                }
                if (inputs.Count == 0)
                {
                    inputs.Add("");
                }

                var data = inputs
                    .Select(
                        (text, i) =>
                            new
                            {
                                index = i,
                                embedding = text.Contains(
                                    "beef",
                                    StringComparison.OrdinalIgnoreCase
                                )
                                    ? new[] { 1.0f, 0.0f }
                                    : new[] { 0.0f, 1.0f },
                            }
                    )
                    .ToArray();
                return Results.Ok(new { data });
            }
        );

        app.MapPost(
            "/api/chat",
            async (HttpContext httpContext) =>
            {
                var request = httpContext.Request;
                using var body = await JsonDocument.ParseAsync(request.Body);
                var userContent = body
                    .RootElement.GetProperty("messages")[1]
                    .GetProperty("content");
                server.LastUserPrompt =
                    userContent.ValueKind == JsonValueKind.String
                        ? userContent.GetString()
                        : userContent[0].GetProperty("text").GetString();
                var hasOptions = body.RootElement.TryGetProperty("options", out var options);
                server.LastNumGpu =
                    hasOptions && options.TryGetProperty("num_gpu", out var numGpu)
                        ? numGpu.GetInt32()
                        : null;
                server.LastTemperature =
                    hasOptions && options.TryGetProperty("temperature", out var temperature)
                        ? temperature.GetDouble()
                        : null;
                server.LastTopP =
                    hasOptions && options.TryGetProperty("top_p", out var topP)
                        ? topP.GetDouble()
                        : null;
                server.LastTopK =
                    hasOptions && options.TryGetProperty("top_k", out var topK)
                        ? topK.GetInt32()
                        : null;
                if (server.SimulateOffline)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                var requestedModel = body.RootElement.TryGetProperty("model", out var modelValue)
                    ? modelValue.GetString() ?? ""
                    : "";
                lock (server.RequestedModels)
                {
                    server.RequestedModels.Add(requestedModel);
                }

                var payloadJson =
                    (
                        server.ResponsesByModel.TryGetValue(requestedModel, out var modelPayload)
                            ? modelPayload
                            : null
                    )
                    ?? server.ResponsePayload
                    ?? """
                        {
                          "title": "Crispy Sesame Tofu",
                          "description": "Golden crisp tofu tossed in fragrant sesame sauce.",
                          "baseServings": 4,
                          "yieldDisplay": "4 bowls",
                          "prepTimeMinutes": 15,
                          "cookTimeMinutes": 10,
                          "totalTimeMinutes": 25,
                          "difficulty": "Easy",
                          "sourceName": "Food Blog",
                          "sourceAuthor": "Chef Alex",
                          "ingredients": [
                            {
                              "sortOrder": 0,
                              "displayName": "Garlic",
                              "quantity": 2,
                              "unit": "Clove",
                              "matchedFoodName": "Garlic",
                              "isPantryStaple": true,
                              "originalRawText": "2 cloves garlic, minced"
                            },
                            {
                              "sortOrder": 1,
                              "displayName": "Toasted Sesame Oil",
                              "quantity": 2,
                              "unit": "Tbsp",
                              "isPantryStaple": false,
                              "originalRawText": "2 tbsp toasted sesame oil"
                            }
                          ],
                          "steps": [
                            {
                              "stepNumber": 1,
                              "instruction": "Heat oil and sauté minced garlic for 2 minutes.",
                              "ingredientIndices": [0, 1],
                              "timers": [
                                {
                                  "durationSeconds": 120,
                                  "label": "Sauté"
                                }
                              ]
                            }
                          ],
                          "suggestedTagNames": ["Quick & Easy"],
                          "confidenceScore": 0.92
                        }
                        """;

                var responseModel = string.IsNullOrWhiteSpace(requestedModel)
                    ? "qwen2.5:14b"
                    : requestedModel;
                var responseContent = TaggedPipelineMockResponder.Respond(
                    body.RootElement,
                    payloadJson,
                    server.Stage6RefinementPayload
                );

                if (server.StreamThinkingChunks is { Count: > 0 } thinkingChunks)
                {
                    httpContext.Response.StatusCode = StatusCodes.Status200OK;
                    httpContext.Response.ContentType = "application/x-ndjson";
                    var ct = httpContext.RequestAborted;

                    foreach (var chunk in thinkingChunks)
                    {
                        var line = JsonSerializer.Serialize(
                            new
                            {
                                model = responseModel,
                                message = new
                                {
                                    role = "assistant",
                                    content = "",
                                    thinking = chunk,
                                },
                                done = false,
                            }
                        );
                        await httpContext.Response.WriteAsync(line + "\n", ct);
                        await httpContext.Response.Body.FlushAsync(ct);
                    }

                    if (server.StreamHoldGate is { } gate)
                    {
                        await gate.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
                    }

                    var contentLine = JsonSerializer.Serialize(
                        new
                        {
                            model = responseModel,
                            message = new { role = "assistant", content = responseContent },
                            done = false,
                        }
                    );
                    await httpContext.Response.WriteAsync(contentLine + "\n", ct);

                    var doneLine = JsonSerializer.Serialize(
                        new
                        {
                            model = responseModel,
                            message = new { role = "assistant", content = "" },
                            done = true,
                            done_reason = "stop",
                            eval_count = 96,
                            eval_duration = 1_500_000_000L,
                        }
                    );
                    await httpContext.Response.WriteAsync(doneLine + "\n", ct);
                    await httpContext.Response.Body.FlushAsync(ct);
                    return Results.Empty;
                }

                return Results.Ok(
                    new
                    {
                        model = responseModel,
                        message = new { role = "assistant", content = responseContent },
                    }
                );
            }
        );

        app.MapGet(
            "/blog/tofu.png",
            () =>
            {
                var pngBytes = Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="
                );
                return Results.File(pngBytes, "image/png");
            }
        );

        app.MapGet(
            "/blog/crispy-sesame-tofu",
            () =>
            {
                var html = $$"""
                    <!DOCTYPE html>
                    <html>
                    <head>
                      <title>Crispy Sesame Tofu Recipe</title>
                      <script type="application/ld+json">
                      {
                        "@context": "https://schema.org",
                        "@type": "Recipe",
                        "name": "Crispy Sesame Tofu",
                        "description": "Golden crisp tofu tossed in fragrant sesame sauce.",
                        "author": { "@type": "Person", "name": "Chef Alex" },
                        "publisher": { "@type": "Organization", "name": "Food Blog" },
                        "image": "{{baseUrl}}/blog/tofu.png",
                        "recipeYield": "4 servings",
                        "prepTime": "PT15M",
                        "cookTime": "PT10M",
                        "totalTime": "PT25M",
                        "recipeIngredient": [
                          "2 cloves garlic, minced",
                          "2 tbsp toasted sesame oil"
                        ],
                        "recipeInstructions": [
                          {
                            "@type": "HowToStep",
                            "text": "Heat oil and sauté minced garlic for 2 minutes."
                          }
                        ]
                      }
                      </script>
                    </head>
                    <body>
                      <h1>Crispy Sesame Tofu</h1>
                      <p>Delicious golden tofu with sesame sauce.</p>
                    </body>
                    </html>
                    """;

                return Results.Content(html, "text/html");
            }
        );

        await app.StartAsync();
        return server;
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

[TestClass]
public sealed class LlmIngestionE2ETests : E2ETestBase
{
    // Matches the mock host's default tofu payload; the tagged pipeline keeps this method verbatim.
    private const string TofuSourceText =
        "Crispy Sesame Tofu\nIngredients:\n- 2 cloves garlic, minced\n- 2 tbsp toasted sesame oil\nInstructions:\nHeat oil and sauté minced garlic for 2 minutes.";

    private async Task DiscardAllJobCardsAsync()
    {
        var jobCards = Page.Locator(".job-card");
        for (var remaining = await jobCards.CountAsync(); remaining > 0; remaining--)
        {
            await jobCards.First.Locator(".job-actions-menu-btn").ClickAsync();
            await Page.Locator("button.discard-btn").ClickAsync();
            await Expect(jobCards).ToHaveCountAsync(remaining - 1);
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ReviewDiagnostics_RechecksIssuesAndSavesDraftOnMobile()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        mockServer.ResponsePayload = """
            {
              "title": "Repair Journey", "baseServings": 4,
              "ingredients": [
                {"displayName":"butter","canonicalFoodName":"butter","quantity":1,"unit":"Tbsp","originalRawText":"1 tbsp butter"},
                {"displayName":"salt","canonicalFoodName":"salt","quantity":null,"unit":null,"originalRawText":"Salt"}
              ],
              "steps": [
                {"instruction":"Melt butter and add salt.","ingredientIndices":[0],
                 "timers":[{"durationSeconds":60,"label":"Cook"}]}
              ]
            }
            """;
        await RegisterAndLoginAsync();
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var settings = Page.Locator("app-llm-settings-dialog");
        await ConfigureLlmInDialogAsync(settings, mockServer.BaseUrl, "qwen2.5:14b");
        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']")
            .FillAsync(
                "Repair Journey\nIngredients:\n- 1 tbsp butter\n- Salt\nInstructions:\nMelt butter and add salt, about 1 minute."
            );
        var queuedResponse = await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync(),
            response =>
                response.Url.EndsWith("/api/ingestion/jobs/text", StringComparison.Ordinal)
                && response.Request.Method == "POST"
        );
        Assert.IsTrue(queuedResponse.Ok);
        using var queuedJob = JsonDocument.Parse(await queuedResponse.TextAsync());
        var jobId = queuedJob.RootElement.GetProperty("id").GetGuid();
        try
        {
            var reviewButton = Page.Locator($"a.review-action-btn[href*='{jobId}']");
            await WaitForLocatorWithRefreshAsync(reviewButton);
            await reviewButton.ClickAsync();
            await Page.SetViewportSizeAsync(360, 800);

            var reviewCard = Page.Locator(".review-diagnostics-card");
            await Expect(reviewCard).ToContainTextAsync("Step 1");
            var stepCard = Page.Locator("#step-card-1");
            await Expect(stepCard.Locator(".inline-diagnostic-banner"))
                .ToContainTextAsync("vague label");
            var title = Page.Locator("input[formcontrolname='title']");
            await title.FillAsync("Unsaved user title");
            await Expect(reviewCard).ToContainTextAsync("draft has changed");
            await reviewCard.Locator("button", new() { HasText = "Recheck issues" }).ClickAsync();
            await Expect(reviewCard).Not.ToContainTextAsync("draft has changed");
            Assert.IsTrue(
                await Page.EvaluateAsync<bool>(
                    "document.documentElement.scrollWidth <= window.innerWidth"
                ),
                "The review page must fit a 360px viewport."
            );

            await Page.Locator("button[aria-label='Save review draft']").ClickAsync();
            await Expect(
                    Page.Locator("mat-snack-bar-container")
                        .Filter(new() { HasText = "Review draft saved." })
                )
                .ToBeVisibleAsync();
            await Page.ReloadAsync();
            await Expect(title).ToHaveValueAsync("Unsaved user title");
        }
        finally
        {
            var status = await Page.EvaluateAsync<int>(
                """
                async jobId => {
                    const tokenKey = Object.keys(localStorage).find(key => key.endsWith('-token'));
                    const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                    const response = await fetch(`/api/ingestion/jobs/${jobId}`, {
                        method: 'DELETE',
                        headers: { Authorization: `Bearer ${token}` }
                    });
                    return response.status;
                }
                """,
                jobId.ToString()
            );
            Assert.AreEqual(204, status, "The review journey must remove its own ingestion job.");
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task StarterMeasurements_SaveReviewPublishScaleAndSwitchOnMobile_ScalesTaggedPortions()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        mockServer.ResponsePayload = """
            {
              "title": "Measurement Starter", "baseServings": 4, "confidenceScore": 0.90,
              "ingredients": [{
                "displayName": "Starter Flour", "quantity": 5, "unit": "Cup",
                "originalRawText": "5 cups (25 ounces) Starter Flour"
              }],
              "steps": [
                { "instruction": "Combine ||{\"ingredient\":\"Starter Flour\",\"amount\":1,\"unit\":\"cup\"}|| with water.", "ingredientIndices": [0] },
                { "instruction": "Feed with ||{\"ingredient\":\"Starter Flour\",\"amount\":4,\"unit\":\"cup\"}||.", "ingredientIndices": [0] }
              ]
            }
            """;
        await RegisterAndLoginAsync();
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var dialog = Page.Locator("app-llm-settings-dialog");
        await AddLlmConnectionInDialogAsync(
            dialog,
            mockServer.BaseUrl,
            tune: async editor =>
            {
                await editor.GetByTestId("connection-form-test-btn").ClickAsync();
                await Expect(editor.Locator(".connection-status-banner.status-success"))
                    .ToBeVisibleAsync();
                await editor
                    .Locator("mat-checkbox[formcontrolname='ollamaCpuOnly'] label")
                    .ClickAsync();
            }
        );
        await Expect(dialog.Locator(".connection-card", new() { HasText = "CPU only" }))
            .ToBeVisibleAsync();
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");
        await SaveLlmWorkflowsAsync(dialog);
        await Page.Locator(".llm-settings-btn").ClickAsync();
        await OpenLlmSettingsTabAsync(dialog, "Connections");
        await dialog
            .Locator(".connection-card")
            .First.GetByTestId("connection-actions-menu-btn")
            .ClickAsync();
        await Page.GetByTestId("edit-connection-btn").ClickAsync();
        var connectionEditor = Page.GetByTestId("connection-editor-form");
        await Expect(
                connectionEditor.Locator("mat-checkbox[formcontrolname='ollamaCpuOnly'] input")
            )
            .ToBeCheckedAsync();
        await connectionEditor.GetByTestId("cancel-connection-btn").ClickAsync();
        await Expect(connectionEditor).Not.ToBeVisibleAsync();
        await SaveLlmWorkflowsAsync(dialog);

        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("input[formcontrolname='titleHint']").FillAsync("Measurement Starter");
        await Page.Locator("textarea[formcontrolname='rawText']")
            .FillAsync(
                "5 cups (25 ounces) Starter Flour\n4A. Combine 1 cup Starter Flour with water.\n4B. Feed with 4 cups Starter Flour."
            );
        await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();
        var job = Page.Locator(".job-card", new() { HasText = "Measurement Starter" });
        await WaitForLocatorWithRefreshAsync(job.Locator("a.review-action-btn"));
        Assert.AreEqual(0, mockServer.LastNumGpu);
        await job.Locator("a.review-action-btn").ClickAsync();
        await Page.SetViewportSizeAsync(360, 800);
        var alternative = Page.Locator(
            "app-measurement-editor[formcontrolname='alternativeMeasurement']"
        );
        await Expect(alternative.Locator("input[formcontrolname='quantity']"))
            .ToHaveValueAsync("25");
        await Page.Locator("mat-checkbox[formcontrolname='preferAlternativeMeasurement'] input")
            .CheckAsync();
        var instructions = Page.Locator("[formcontrolname='instruction']");
        await Expect(instructions.First)
            .ToHaveAttributeAsync(
                "data-serialized-value",
                "Combine ||{\"ingredient\":\"Starter Flour\",\"amount\":1,\"unit\":\"cup\",\"ingredientIndex\":0,\"type\":\"Ingredient\"}|| with water."
            );
        var taggedChips = Page.Locator(
            "app-step-instruction-editor .inline-step-chip.is-ingredient"
        );
        await Expect(taggedChips).ToHaveCountAsync(2);
        await Expect(taggedChips.First).ToContainTextAsync("1 cup Starter Flour");
        await Page.Locator("button[aria-label='Save review draft']").ClickAsync();
        await Expect(Page.Locator("mat-snack-bar-container"))
            .ToContainTextAsync("Review draft saved.");
        await Page.ReloadAsync();
        await Expect(
                Page.Locator("mat-checkbox[formcontrolname='preferAlternativeMeasurement'] input")
            )
            .ToBeCheckedAsync();
        await Expect(taggedChips).ToHaveCountAsync(2);
        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "Review must fit a 360px viewport."
        );
        await Page.Locator("button[aria-label='Approve and publish recipe']").ClickAsync();
        await Expect(Page.Locator(".recipe-title")).ToHaveTextAsync("Measurement Starter");
        await Page.Locator("mat-button-toggle[value='Metric']").ClickAsync();
        // Tagged portions scale in place through the preferred 25-ounce weight.
        var chips = Page.Locator(".step-instruction-text .inline-amount");
        await Expect(chips.First).ToHaveTextAsync("142 g Starter Flour");
        await Expect(chips.Nth(1)).ToHaveTextAsync("567 g Starter Flour");
        await Page.GetByRole(AriaRole.Button, new() { Name = "0.5x", Exact = true }).ClickAsync();
        await Expect(chips.First).ToHaveTextAsync("71 g Starter Flour");
        await Page.GetByRole(AriaRole.Button, new() { Name = "2x", Exact = true }).ClickAsync();
        await Expect(chips.First).ToHaveTextAsync("283 g Starter Flour");
        var switchButton = Page.Locator(
            "button[aria-label='Switch measurement for Starter Flour']"
        );
        await switchButton.ClickAsync();
        await Expect(chips.First).ToHaveTextAsync("473 ml Starter Flour");
        await switchButton.ClickAsync();
        await Expect(chips.First).ToHaveTextAsync("283 g Starter Flour");
        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "Detail must fit a 360px viewport."
        );

        await Page.Locator("button[aria-label='Start cooking in kitchen mode']").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(@"/cook(\?|$)"));
        var cookChip = Page.Locator(".instruction-text .inline-amount").First;
        var mobileControlsBtn = Page.Locator(
            "button[aria-label='Toggle scaling and voice controls']"
        );
        await Expect(mobileControlsBtn).ToBeVisibleAsync();
        await mobileControlsBtn.ClickAsync();
        await Page.Locator("mat-button-toggle[value='Metric']").ClickAsync();
        await Expect(cookChip).ToHaveTextAsync("283 g Starter Flour");
        await Page.GetByRole(AriaRole.Button, new() { Name = "0.5x", Exact = true }).ClickAsync();
        await Expect(cookChip).ToHaveTextAsync("71 g Starter Flour");
        await Page.GetByRole(AriaRole.Button, new() { Name = "2x", Exact = true }).ClickAsync();
        await Expect(cookChip).ToHaveTextAsync("283 g Starter Flour");
        await Page.Locator("button[aria-label='Open ingredients drawer']").ClickAsync();
        await Page.Locator(
                ".mobile-ingredients-drawer button[aria-label='Switch measurement for Starter Flour']"
            )
            .ClickAsync();
        await Page.Locator("button[aria-label='Close ingredients drawer']").ClickAsync();
        await Expect(cookChip).ToHaveTextAsync("473 ml Starter Flour");
        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "Cook mode must fit a 360px viewport."
        );
        await Page.Locator("button.exit-cook-btn").ClickAsync();
        await Page.Locator("button[aria-label='More recipe actions']").ClickAsync();
        await Page.Locator("[aria-label='Edit recipe']").ClickAsync();
        await Expect(alternative.Locator("input[formcontrolname='quantity']"))
            .ToHaveValueAsync("25");
        await Expect(taggedChips).ToHaveCountAsync(2);
        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "Editor must fit a 360px viewport."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LlmSettingsAndUrlIngestion_ConfigureOllamaScrapeUrlReviewSideBySideAndPublish_CreatesRecipeAndNewFoodItem()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();

        await RegisterAndLoginAsync();
        await EnsureFoodItemExistsViaApiAsync("Garlic", isPantryStaple: false);

        // 1. Open LLM Provider Settings dialog via user menu
        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button", new() { HasText = "LLM Provider Settings" }).ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        // A fresh household starts on the Connections tab. Save the mock Ollama host after testing it.
        await AddLlmConnectionInDialogAsync(
            dialog,
            mockServer.BaseUrl,
            tune: async editor =>
            {
                await editor.GetByTestId("connection-form-test-btn").ClickAsync();
                var statusBanner = editor.Locator(".connection-status-banner.status-success");
                await Expect(statusBanner).ToBeVisibleAsync();
                await Expect(statusBanner).ToContainTextAsync("Connected in");
            }
        );

        // Save a model for each workflow, picking the text model from the discovered list.
        await OpenLlmSettingsTabAsync(dialog, "Models");
        await dialog.GetByTestId("add-model-config-btn").ClickAsync();
        var modelEditor = Page.GetByTestId("model-config-editor-form");
        await modelEditor.GetByTestId("model-config-model").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "qwen2.5:14b" }).ClickAsync();
        await Page.RunAndWaitForResponseAsync(
            () => modelEditor.GetByTestId("save-model-config-btn").ClickAsync(),
            resp =>
                resp.Url.EndsWith("/api/llm-settings/model-configurations")
                && resp.Request.Method == "POST"
                && resp.Ok
        );
        await Expect(modelEditor).Not.ToBeVisibleAsync();
        await AddLlmModelInDialogAsync(dialog, "qwen2.5vl:7b");
        await AssignLlmWorkflowAsync(dialog, "text", "qwen2.5:14b");
        await AssignLlmWorkflowAsync(dialog, "vision", "qwen2.5vl:7b");
        await Expect(dialog.GetByTestId("workflow-vision-detail"))
            .ToContainTextAsync($"qwen2.5vl:7b on {E2ELlmConnectionName}");
        await SaveLlmWorkflowsAsync(dialog);

        // 2. Navigate to /ingest and submit mock blog URL
        await Page.Locator("a.nav-link", new() { HasText = "Ingest" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/ingest.*"));

        var recipeUrl = $"{mockServer.BaseUrl}/blog/crispy-sesame-tofu";
        await Page.Locator("textarea[formcontrolname='urlsText']").FillAsync(recipeUrl);

        var queuedResponse = await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button[aria-label='Queue recipe URLs']").ClickAsync(),
            response =>
                response.Url.EndsWith("/api/ingestion/jobs/urls", StringComparison.Ordinal)
                && response.Request.Method == "POST"
        );
        Assert.IsTrue(queuedResponse.Ok);
        using var queuedJobsDoc = JsonDocument.Parse(await queuedResponse.TextAsync());
        var jobId = queuedJobsDoc.RootElement[0].GetProperty("id").GetGuid();

        // 3. Wait for THIS job to process and reach ReadyForReview
        var reviewButton = Page.Locator($"a.review-action-btn[href*='{jobId}']");
        await WaitForLocatorWithRefreshAsync(reviewButton);

        // Shell Ingest badge should display at least "1"
        var navBadge = Page.Locator("nav.desktop-nav .inbox-count-badge");
        await Expect(navBadge).ToBeVisibleAsync();

        // 4. Click "Review Side-by-Side"
        await reviewButton.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/ingest/review/.*"));

        // Verify Left Source Inspector displays scraped info
        var sourcePane = Page.Locator(".source-inspector-pane");
        await Expect(sourcePane).ToBeVisibleAsync();
        await Expect(sourcePane.Locator(".meta-link")).ToContainTextAsync("crispy-sesame-tofu");
        await Expect(sourcePane.Locator(".raw-lines-list"))
            .ToContainTextAsync("2 cloves garlic, minced");

        // Verify Right Draft Editor highlights new vs matched food items
        var draftPane = Page.Locator(".draft-editor-pane");
        await Expect(draftPane).ToBeVisibleAsync();
        await Expect(draftPane.Locator(".matched-food-pill")).ToContainTextAsync("Linked: Garlic");
        await Expect(draftPane.Locator(".new-food-item-banner"))
            .ToContainTextAsync("New Food Item");

        var proposedNameInput = draftPane.Locator("input[formcontrolname='proposedFoodItemName']");
        await Expect(proposedNameInput).ToHaveValueAsync("Toasted Sesame Oil");
        await Expect(draftPane.Locator(".proposed-tag-toggle"))
            .ToContainTextAsync("+ Quick & Easy");

        // 5. Approve & Publish
        await Page.Locator("button[aria-label='Approve and publish recipe']").ClickAsync();

        // Should navigate to published recipe view
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));
        await Expect(Page.Locator(".recipe-title")).ToContainTextAsync("Crispy Sesame Tofu");
        await Expect(Page.Locator(".hero-tag-badge")).ToContainTextAsync("Quick & Easy");
        await Expect(Page.Locator(".ingredients-column")).ToContainTextAsync("Toasted Sesame Oil");

        // 6. Navigate back to /ingest and verify published job can be removed from the ingestion list
        await Page.Locator("a.nav-link", new() { HasText = "Ingest" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/ingest.*"));

        var publishedJobCard = Page.Locator(".job-card", new() { HasText = "Crispy Sesame Tofu" });
        await Expect(publishedJobCard).ToBeVisibleAsync();
        await Expect(publishedJobCard.Locator(".status-badge")).ToContainTextAsync("Published");

        await publishedJobCard.Locator(".job-actions-menu-btn").ClickAsync();
        await Page.Locator("button.discard-btn").ClickAsync();
        await Expect(publishedJobCard).Not.ToBeVisibleAsync();

        // 7. Navigate to /catalog and verify "Toasted Sesame Oil" was created in the food catalog
        await Page.Locator("a.nav-link", new() { HasText = "Food Catalog" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/catalog.*"));
        await Expect(Page.Locator(".food-item-card", new() { HasText = "Toasted Sesame Oil" }))
            .ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task OfflineLlmHostResilience_RawTextQueuesAsWaitingForHost_ThenRetryAllWaitingCompletesWhenHostOnline()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();

        await RegisterAndLoginAsync();

        // 1. Configure settings pointing to mock server
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await ConfigureLlmInDialogAsync(dialog, mockServer.BaseUrl, "qwen2.5:14b");
        await Expect(dialog).Not.ToBeVisibleAsync();

        // 2. Simulate offline host
        mockServer.SimulateOffline = true;

        // 3. Queue a Raw Text recipe
        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("input[formcontrolname='titleHint']").FillAsync("Spicy Peanut Noodles");
        await Page.Locator("textarea[formcontrolname='rawText']")
            .FillAsync("1 lb noodles\n3 tbsp peanut butter\nMix together and serve.");
        await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();

        // 4. Verify job enters WaitingForLlmHost and banner appears
        var waitingBanner = Page.Locator(".waiting-host-banner");
        await WaitForLocatorWithRefreshAsync(waitingBanner);
        await Expect(waitingBanner.Locator(".banner-title"))
            .ToContainTextAsync("waiting for local LLM host");

        var jobCard = Page.Locator(".job-card", new() { HasText = "Spicy Peanut Noodles" });
        await Expect(jobCard.Locator(".status-badge")).ToContainTextAsync("Waiting for LLM Host");

        // 5. Bring host back online and retry
        mockServer.SimulateOffline = false;

        await Page.RunAndWaitForResponseAsync(
            async () =>
            {
                await waitingBanner
                    .Locator("button[aria-label='Retry all waiting jobs']")
                    .ClickAsync();
            },
            resp => resp.Url.Contains("/api/ingestion/jobs/retry-waiting") && resp.Ok
        );

        // 6. Job should complete and transition to ReadyForReview
        var reviewBtn = Page.Locator("a.review-action-btn").First;
        await WaitForLocatorWithRefreshAsync(reviewBtn);

        // Open review and discard cleanly
        await reviewBtn.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/ingest/review/.*"));

        await Page.Locator("button.review-actions-menu-btn").ClickAsync();
        await Page.Locator("button[aria-label='Discard ingestion job']").ClickAsync();
        var confirmDialog = Page.Locator("app-confirm-dialog");
        await Expect(confirmDialog).ToBeVisibleAsync();
        await confirmDialog.Locator("button", new() { HasText = "Discard Job" }).ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(@".*/ingest(\?.*)?$"));
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionAndReviewInbox_MobileViewport_360px_SwitchesSourceAndDraftPanesCleanly()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();

        await RegisterAndLoginAsync();

        // 1. Set mobile viewport size to 360x640
        await Page.SetViewportSizeAsync(360, 640);

        // Verify bottom navigation bar has all 4 tabs and doesn't exceed 360px
        var bottomNav = Page.Locator(".mobile-bottom-nav");
        await Expect(bottomNav).ToBeVisibleAsync();

        var navScrollWidth = await bottomNav.EvaluateAsync<int>("el => el.scrollWidth");
        Assert.IsLessThanOrEqualTo(
            navScrollWidth,
            360,
            $"Mobile bottom nav width {navScrollWidth} must fit in 360px without overflow."
        );

        // Verify 4 tabs exist
        await Expect(bottomNav.Locator("a.mobile-tab", new() { HasText = "Cookbook" }))
            .ToBeVisibleAsync();
        await Expect(bottomNav.Locator("a.mobile-tab", new() { HasText = "Ingest" }))
            .ToBeVisibleAsync();
        await Expect(bottomNav.Locator("a.mobile-tab", new() { HasText = "Matcher" }))
            .ToBeVisibleAsync();
        await Expect(bottomNav.Locator("a.mobile-tab", new() { HasText = "Catalog" }))
            .ToBeVisibleAsync();

        // 2. Configure LLM settings pointing to mock server
        await bottomNav.Locator("a.mobile-tab", new() { HasText = "Ingest" }).ClickAsync();
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await ConfigureLlmInDialogAsync(dialog, mockServer.BaseUrl, "qwen2.5:14b");
        await Expect(dialog).Not.ToBeVisibleAsync();

        // 3. Submit a raw text recipe
        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']").FillAsync(TofuSourceText);
        await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();

        var reviewBtn = Page.Locator("a.review-action-btn").First;
        await WaitForLocatorWithRefreshAsync(reviewBtn);
        await reviewBtn.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/ingest/review/.*"));

        // Review header actions render as a tidy grid without text wrapping
        var headerButtons = Page.Locator(".review-header .header-actions > button");
        await Expect(headerButtons.First).ToBeVisibleAsync();
        var headerButtonHeights = await headerButtons.EvaluateAllAsync<double[]>(
            "els => els.map(el => el.getBoundingClientRect().height)"
        );
        foreach (var height in headerButtonHeights)
        {
            Assert.IsLessThanOrEqualTo(48.0, height, "Review action buttons must not wrap text.");
        }

        // 4. Verify mobile pane switcher
        var switcher = Page.Locator(".mobile-pane-switcher");
        await Expect(switcher).ToBeVisibleAsync();

        var sourcePane = Page.Locator(".source-inspector-pane");
        var draftPane = Page.Locator(".draft-editor-pane");

        // By default on mobile, draft is active
        await Expect(draftPane).ToBeVisibleAsync();
        await Expect(sourcePane).Not.ToBeVisibleAsync();

        // Switch to Recipe Preview on mobile
        await switcher.Locator("button", new() { HasText = "Preview" }).ClickAsync();
        await Expect(draftPane).ToBeVisibleAsync();
        await Expect(Page.Locator("app-recipe-detail-preview")).ToBeVisibleAsync();

        // Switch to Original Source
        await switcher.Locator("button", new() { HasText = "Original Source" }).ClickAsync();
        await Expect(sourcePane).ToBeVisibleAsync();
        await Expect(draftPane).Not.ToBeVisibleAsync();

        // Switch back to Structured Draft
        await switcher.Locator("button", new() { HasText = "Edit Draft" }).ClickAsync();
        await Expect(draftPane).ToBeVisibleAsync();
        await Expect(sourcePane).Not.ToBeVisibleAsync();

        // Switch to Recipe Preview on mobile
        await switcher.Locator("button", new() { HasText = "Preview" }).ClickAsync();
        await Expect(draftPane).ToBeVisibleAsync();
        await Expect(Page.Locator("app-recipe-detail-preview")).ToBeVisibleAsync();

        // Verify document scrollWidth does not exceed 360px (no horizontal overflow)
        var docScrollWidth = await Page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth"
        );
        Assert.IsLessThanOrEqualTo(
            docScrollWidth,
            360,
            $"Mobile document scrollWidth {docScrollWidth} must not exceed 360px viewport."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionHub_AutoRefreshAndCountdownAndRetryAll_WorksAsExpected()
    {
        await RegisterAndLoginAsync();

        // 1. Navigate to /ingest with SignalR Live Sync connected
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Expect(Page).ToHaveURLAsync(new Regex(@".*/ingest(\?.*)?$"));

        var refreshGroup = Page.Locator(".queue-toolbar-actions .unified-refresh-group");
        await Expect(refreshGroup).ToBeVisibleAsync();

        var refreshBtn = refreshGroup.Locator(".refresh-main-btn");
        await Expect(refreshBtn).ToBeVisibleAsync();
        await Expect(refreshBtn).ToContainTextAsync("Refresh");

        var countdownSpinner = refreshGroup.Locator(".countdown-spinner");
        var configBtn = refreshGroup.Locator(".refresh-config-btn");
        await Expect(configBtn).ToBeVisibleAsync();

        // When Live Sync is connected, countdown polling stays on standby
        await Expect(Page.Locator(".sync-status-pill.live")).ToBeVisibleAsync();
        await Expect(countdownSpinner).Not.ToBeVisibleAsync();

        // 2. Simulate SignalR transport unavailable so the countdown polling fallback activates
        await Context.RouteAsync(new Regex("/api/hubs/ingestion"), route => route.AbortAsync());
        await Page.ReloadAsync();
        await Expect(Page.Locator(".sync-status-pill.offline")).ToBeVisibleAsync();

        // Circular countdown spinner should now be visible in fallback polling mode
        await Expect(countdownSpinner).ToBeVisibleAsync();

        // 3. Open menu and switch to Manual (Off)
        await configBtn.ClickAsync();
        var menu = Page.Locator(".refresh-menu-panel");
        await Expect(menu).ToBeVisibleAsync();

        await menu.Locator("button", new() { HasText = "Manual (Off)" }).ClickAsync();
        await Expect(refreshBtn).ToContainTextAsync("Refresh");
        await Expect(countdownSpinner).Not.ToBeVisibleAsync();

        // 4. Click manual refresh button
        await refreshBtn.ClickAsync();

        // 5. Open menu and switch interval to 30 seconds
        await configBtn.ClickAsync();
        await Expect(menu).ToBeVisibleAsync();
        await menu.Locator("button", new() { HasText = "30 seconds" }).ClickAsync();
        await Expect(countdownSpinner).ToBeVisibleAsync();
        await Expect(refreshBtn).ToContainTextAsync("Refresh");

        // 6. Verify Retry All button exists in queue toolbar
        var retryAllBtn = Page.Locator(".queue-toolbar .retry-all-tab-btn");
        await Expect(retryAllBtn).ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionHub_PauseAndResumeIngestion_TogglesStateAndShowsBanner()
    {
        await RegisterAndLoginAsync();

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Expect(Page).ToHaveURLAsync(new Regex(@".*/ingest(\?.*)?$"));

        // 1. Initial state: Pause Ingestion button is shown, no paused banner
        var pauseBtn = Page.Locator(".toggle-ingestion-btn");
        await Expect(pauseBtn).ToBeVisibleAsync();
        await Expect(pauseBtn).ToContainTextAsync("Pause Ingestion");

        var pausedBanner = Page.Locator(".paused-ingestion-banner");
        await Expect(pausedBanner).Not.ToBeVisibleAsync();

        // 2. Click Pause Ingestion
        await pauseBtn.ClickAsync();

        // Button switches to Resume Ingestion
        await Expect(pauseBtn).ToContainTextAsync("Resume Ingestion");

        // Paused banner appears
        await Expect(pausedBanner).ToBeVisibleAsync();
        await Expect(pausedBanner.Locator(".banner-content"))
            .ToContainTextAsync("LLM Ingestion is Paused");

        // 3. Click Resume button in banner
        var resumeBannerBtn = pausedBanner.Locator(".banner-resume-btn");
        await resumeBannerBtn.ClickAsync();

        // Banner disappears and header button switches back to Pause Ingestion
        await Expect(pausedBanner).Not.ToBeVisibleAsync();
        await Expect(pauseBtn).ToContainTextAsync("Pause Ingestion");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionHub_RunNowWhilePaused_ProcessesOnlyTheChosenJob()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();

        await RegisterAndLoginAsync();

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await ConfigureLlmInDialogAsync(dialog, mockServer.BaseUrl, "qwen2.5:14b");
        await Expect(dialog).Not.ToBeVisibleAsync();

        var pauseBtn = Page.Locator(".toggle-ingestion-btn");
        await pauseBtn.ClickAsync();
        try
        {
            await Expect(pauseBtn).ToContainTextAsync("Resume Ingestion");
            await Expect(Page.Locator(".paused-ingestion-banner")).ToContainTextAsync("Run now");

            async Task QueueAsync(string title)
            {
                await Page.Locator("input[formcontrolname='titleHint']").FillAsync(title);
                await Page.Locator("textarea[formcontrolname='rawText']")
                    .FillAsync("1 lb noodles\n3 tbsp peanut butter\nMix together and serve.");
                await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();
                await Expect(Page.Locator(".job-card", new() { HasText = title }))
                    .ToBeVisibleAsync();
            }

            await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" })
                .ClickAsync();
            // Jobs are shared across tests, so start from an empty list.
            await DiscardAllJobCardsAsync();
            await QueueAsync("Held Peanut Noodles");
            await QueueAsync("Chosen Peanut Noodles");

            var heldCard = Page.Locator(".job-card", new() { HasText = "Held Peanut Noodles" });
            var chosenCard = Page.Locator(".job-card", new() { HasText = "Chosen Peanut Noodles" });
            var runNowBtn = chosenCard.Locator("button.run-now-btn");
            await Expect(runNowBtn).ToContainTextAsync("Run now");

            await Page.RunAndWaitForResponseAsync(
                () => runNowBtn.ClickAsync(),
                resp => resp.Url.Contains("/run-now") && resp.Status == 202
            );

            // Extraction retitles the chosen card with the mock recipe's title.
            var processedCard = Page.Locator(".job-card", new() { HasText = "Crispy Sesame Tofu" });
            await WaitForLocatorWithRefreshAsync(processedCard.Locator("a.review-action-btn"));
            await Expect(chosenCard).ToHaveCountAsync(0);
            await Expect(Page.Locator(".job-card")).ToHaveCountAsync(2);
            await Expect(heldCard.Locator("a.review-action-btn")).Not.ToBeVisibleAsync();
            await Expect(heldCard.Locator("button.run-now-btn")).ToContainTextAsync("Run now");
            await Expect(pauseBtn).ToContainTextAsync("Resume Ingestion");
        }
        finally
        {
            // Household settings and jobs are shared: drop this test's jobs (the held one targets a
            // mock server that is about to stop) and never leave ingestion paused for later tests.
            await DiscardAllJobCardsAsync();
            if ((await pauseBtn.InnerTextAsync()).Contains("Resume Ingestion"))
            {
                await pauseBtn.ClickAsync();
                await Expect(pauseBtn).ToContainTextAsync("Pause Ingestion");
            }
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionHub_MobileViewport_360px_ActionsFitAndJobCardsDoNotOverflow()
    {
        const string longTitle =
            "Sweet and Saucy Grilled Salmon with Lime-Jalapeño Glaze and Extra Long Supercalifragilisticexpialidocious Garnish";
        var longDetail =
            "Attempt 3/3 failed: The LLM host returned an invalid response while extracting the structured recipe. "
            + string.Join(" ", Enumerable.Repeat("Additional diagnostic context.", 8))
            + " END-OF-DETAIL";

        await Context.RouteAsync(
            new Regex(@"/api/ingestion/jobs\?"),
            async route =>
            {
                var response = await route.FetchAsync();
                var body = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
                if (body["items"] is System.Text.Json.Nodes.JsonArray items)
                {
                    foreach (var item in items)
                    {
                        item!["statusDetail"] = longDetail;
                    }
                }
                await route.FulfillAsync(new() { Response = response, Body = body.ToJsonString() });
            }
        );

        await RegisterAndLoginAsync();
        await Page.SetViewportSizeAsync(360, 640);
        await Page.GotoAsync($"{ServerUrl}/ingest");

        // 1. Pause ingestion so the queued job stays put
        var toggleBtn = Page.Locator(".toggle-ingestion-btn");
        try
        {
            await toggleBtn.ClickAsync();
            await Expect(toggleBtn).ToContainTextAsync("Resume Ingestion");

            // 2. Header action buttons share the same full width
            var toggleBox = (await toggleBtn.BoundingBoxAsync())!;
            var settingsBox = (await Page.Locator(".llm-settings-btn").BoundingBoxAsync())!;
            Assert.AreEqual(settingsBox.Width, toggleBox.Width, 1.0);

            // 3. Banner Resume button keeps its horizontal padding around the icon
            var resumeBtn = Page.Locator(".paused-ingestion-banner .banner-resume-btn");
            await Expect(resumeBtn).ToBeVisibleAsync();
            var resumeBox = (await resumeBtn.BoundingBoxAsync())!;
            var resumeIconBox = (await resumeBtn.Locator("mat-icon").BoundingBoxAsync())!;
            Assert.IsGreaterThanOrEqualTo(8.0, resumeIconBox.X - resumeBox.X);
            var resumeOverflows = await resumeBtn.EvaluateAsync<bool>(
                "el => el.scrollWidth > el.clientWidth"
            );
            Assert.IsFalse(resumeOverflows, "Resume button content must not overflow.");

            // 4. Queue a job with a very long title
            await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" })
                .ClickAsync();
            await Page.Locator("input[formcontrolname='titleHint']").FillAsync(longTitle);
            await Page.Locator("textarea[formcontrolname='rawText']").FillAsync("1 salmon fillet");
            await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();

            var jobCard = Page.Locator(".job-card", new() { HasText = "Sweet and Saucy" });
            await WaitForLocatorWithRefreshAsync(jobCard);

            // 5. Card content stays within the card and the page does not scroll horizontally
            var cardOverflow = await jobCard.EvaluateAsync<double>(
                @"card => {
                const right = card.getBoundingClientRect().right;
                return Math.max(...[...card.querySelectorAll('.job-title, .job-detail-text, .job-badges, .job-actions')]
                    .map(el => el.getBoundingClientRect().right - right));
            }"
            );
            Assert.IsLessThanOrEqualTo(
                0.5,
                cardOverflow,
                "Job card content must not overflow the card."
            );
            var pageOverflows = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > document.documentElement.clientWidth"
            );
            Assert.IsFalse(pageOverflows, "Ingestion page must not scroll horizontally at 360px.");

            // 6. Long status detail can be expanded to reveal the full text without adding leading whitespace
            var detail = jobCard.Locator(".job-detail-text");
            var toggleDetail = jobCard.Locator(".detail-toggle-btn");
            await Expect(toggleDetail).ToContainTextAsync("Show full details");
            var collapsedHeight = (await detail.BoundingBoxAsync())!.Height;
            var collapsedTextCheck = await detail.EvaluateAsync<double[]>(
                """
                el => {
                    const text = el.innerText;
                    if (/^\s/.test(text)) throw new Error(`Collapsed detail starts with whitespace: ${JSON.stringify(text)}`);
                    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
                    const node = walker.nextNode();
                    const range = document.createRange();
                    range.setStart(node, 0);
                    range.setEnd(node, 1);
                    const charRect = range.getBoundingClientRect();
                    const boxRect = el.getBoundingClientRect();
                    return [charRect.left - boxRect.left, charRect.top - boxRect.top];
                }
                """
            );

            await toggleDetail.ClickAsync();
            await Expect(toggleDetail).ToContainTextAsync("Show less");
            await Expect(detail).ToHaveClassAsync(new Regex("expanded"));
            var expandedHeight = (await detail.BoundingBoxAsync())!.Height;
            Assert.IsGreaterThan(collapsedHeight, expandedHeight);
            var expandedTextCheck = await detail.EvaluateAsync<double[]>(
                """
                el => {
                    const text = el.innerText;
                    if (/^\s/.test(text)) throw new Error(`Expanded detail starts with whitespace: ${JSON.stringify(text)}`);
                    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
                    const node = walker.nextNode();
                    const range = document.createRange();
                    range.setStart(node, 0);
                    range.setEnd(node, 1);
                    const charRect = range.getBoundingClientRect();
                    const boxRect = el.getBoundingClientRect();
                    return [charRect.left - boxRect.left, charRect.top - boxRect.top];
                }
                """
            );
            Assert.IsLessThanOrEqualTo(
                1,
                Math.Abs(expandedTextCheck[0] - collapsedTextCheck[0]),
                $"Expanded description shifted horizontally (collapsed={collapsedTextCheck[0]}, expanded={expandedTextCheck[0]})."
            );
            Assert.IsLessThanOrEqualTo(
                1,
                Math.Abs(expandedTextCheck[1] - collapsedTextCheck[1]),
                $"Expanded description shifted vertically (collapsed={collapsedTextCheck[1]}, expanded={expandedTextCheck[1]})."
            );

            await toggleDetail.ClickAsync();
            await Expect(toggleDetail).ToContainTextAsync("Show full details");
        }
        finally
        {
            await Page.UnrouteAllAsync();
            if ((await toggleBtn.InnerTextAsync()).Contains("Resume Ingestion"))
            {
                await toggleBtn.ClickAsync();
                await Expect(toggleBtn).ToContainTextAsync("Pause Ingestion");
            }
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LlmSettingsDialog_AutoDiscoversModelsAndTogglesThinkingAndRetries()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();

        await RegisterAndLoginAsync();

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        await AddLlmConnectionInDialogAsync(
            dialog,
            mockServer.BaseUrl,
            tune: async editor =>
            {
                await editor.GetByTestId("connection-form-test-btn").ClickAsync();
                var statusBanner = editor.Locator(".connection-status-banner.status-success");
                await Expect(statusBanner).ToBeVisibleAsync();
                await Expect(statusBanner).ToContainTextAsync("model(s) available");
            }
        );

        await AddLlmModelInDialogAsync(
            dialog,
            "qwen2.5:14b",
            tune: async editor =>
            {
                await Expect(editor).ToContainTextAsync("model(s) found on this connection");
            }
        );

        // Enable thinking on qwen2.5:14b's Defaults profile
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        var defaultsCard = GetLlmProfileCard(dialog, "qwen2.5:14b");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        var profileEditor = Page.GetByTestId("profile-editor-form");
        var thinkingToggle = profileEditor.Locator("[data-testid='profile-form-thinking'] button");
        if (await thinkingToggle.GetAttributeAsync("aria-checked") != "true")
        {
            await thinkingToggle.ClickAsync();
        }
        await Page.RunAndWaitForResponseAsync(
            () => profileEditor.GetByTestId("save-profile-btn").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles/")
                && resp.Request.Method == "PUT"
                && resp.Ok
        );
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await Expect(defaultsCard).ToContainTextAsync("Thinking: On");

        await AssignLlmWorkflowAsync(dialog, "text", "qwen2.5:14b", profileName: "Defaults");
        var retriesInput = dialog.Locator("input[formcontrolname='maxIngestionRetries']");
        await Expect(retriesInput).ToBeVisibleAsync();
        await retriesInput.FillAsync("4");
        await Expect(dialog.Locator("mat-slide-toggle[formcontrolname='enableIngestion'] button"))
            .ToBeVisibleAsync();
        await SaveLlmWorkflowsAsync(dialog);

        // Re-open to verify persisted values
        await Page.Locator(".llm-settings-btn").ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator("input[formcontrolname='maxIngestionRetries']"))
            .ToHaveValueAsync("4");
        await Expect(dialog.GetByTestId("workflow-text-select"))
            .ToContainTextAsync(LlmConfigName("qwen2.5:14b"));
        await Expect(dialog.GetByTestId("workflow-text-select")).ToContainTextAsync("Defaults");
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        await Expect(profileEditor.Locator("[data-testid='profile-form-thinking'] button"))
            .ToHaveAttributeAsync("aria-checked", "true");
        await profileEditor.GetByTestId("cancel-profile-btn").ClickAsync();
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LlmSettingsDialog_ContextWindowCanBeAdjustedAndPersists()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        await RegisterAndLoginAsync();
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await AddLlmConnectionInDialogAsync(dialog, mockServer.BaseUrl);
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");

        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        var defaultsCard = GetLlmProfileCard(dialog, "qwen2.5:14b");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        var profileEditor = Page.GetByTestId("profile-editor-form");
        await profileEditor.GetByTestId("profile-form-context").FillAsync("16384");
        await Page.RunAndWaitForResponseAsync(
            () => profileEditor.GetByTestId("save-profile-btn").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles/")
                && resp.Request.Method == "PUT"
                && resp.Ok
        );
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await Expect(defaultsCard).ToContainTextAsync("Context: 16384");
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        await Page.Locator(".llm-settings-btn").ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        await Expect(profileEditor.GetByTestId("profile-form-context")).ToHaveValueAsync("16384");
        await Expect(profileEditor.Locator("#profileContextSlider")).ToHaveValueAsync("16384");
        await profileEditor.GetByTestId("cancel-profile-btn").ClickAsync();
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LlmSettingsDialog_LongTimeoutPersistsAndFitsMobile()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        await RegisterAndLoginAsync();
        await Page.SetViewportSizeAsync(360, 740);
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog.Locator("input[formcontrolname='extractionRepairRounds']"))
            .ToHaveCountAsync(0);
        await AddLlmConnectionInDialogAsync(dialog, mockServer.BaseUrl);
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");

        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        var defaultsCard = GetLlmProfileCard(dialog, "qwen2.5:14b");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        var profileEditor = Page.GetByTestId("profile-editor-form");
        var timeout = profileEditor.GetByTestId("profile-form-timeout");
        var save = profileEditor.GetByTestId("save-profile-btn");
        await timeout.FillAsync("1801");
        await Expect(save).ToBeDisabledAsync();
        await timeout.FillAsync("1800");
        await Expect(save).ToBeEnabledAsync();

        await timeout.ScrollIntoViewIfNeededAsync();
        Assert.IsTrue(
            await timeout.EvaluateAsync<bool>(
                """
                input => {
                  const field = input.closest('mat-form-field').getBoundingClientRect();
                  const content = input.closest('mat-dialog-content').getBoundingClientRect();
                  return field.left >= content.left && field.right <= content.right;
                }
                """
            ),
            "Request Timeout must fit inside the dialog at 360px."
        );
        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "LLM settings must fit a 360px viewport."
        );

        await Page.RunAndWaitForResponseAsync(
            () => save.ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles/")
                && resp.Request.Method == "PUT"
                && resp.Ok
        );
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await Expect(defaultsCard).ToContainTextAsync("Timeout: 1800s");
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        await Page.Locator(".llm-settings-btn").ClickAsync();
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        await Expect(profileEditor.GetByTestId("profile-form-timeout")).ToHaveValueAsync("1800");
        await profileEditor.GetByTestId("cancel-profile-btn").ClickAsync();
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LlmSettingsDialog_SamplingOverridesPersistReachOllamaAndFitMobile()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        await RegisterAndLoginAsync();
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await AddLlmConnectionInDialogAsync(dialog, mockServer.BaseUrl);
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");

        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        var defaultsCard = GetLlmProfileCard(dialog, "qwen2.5:14b");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        var profileEditor = Page.GetByTestId("profile-editor-form");
        var temperature = profileEditor.GetByTestId("profile-form-temperature");
        var topP = profileEditor.GetByTestId("profile-form-top-p");
        var topK = profileEditor.GetByTestId("profile-form-top-k");

        await Expect(temperature).ToHaveValueAsync("");
        await temperature.FillAsync("1");
        await topP.FillAsync("0.95");
        await topK.FillAsync("12.5");
        await Expect(profileEditor.GetByTestId("save-profile-btn")).ToBeDisabledAsync();
        await topK.FillAsync("64");

        await Page.SetViewportSizeAsync(360, 740);
        await temperature.ScrollIntoViewIfNeededAsync();
        Assert.IsTrue(
            await profileEditor.EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth"),
            "Sampling fields must fit inside the profile dialog at 360px."
        );
        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "LLM settings must fit a 360px viewport."
        );

        await Page.RunAndWaitForResponseAsync(
            () => profileEditor.GetByTestId("save-profile-btn").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles/")
                && resp.Request.Method == "PUT"
                && resp.Ok
        );
        await Expect(profileEditor).Not.ToBeVisibleAsync();

        await AssignLlmWorkflowAsync(dialog, "text", "qwen2.5:14b", profileName: "Defaults");
        await SaveLlmWorkflowsAsync(dialog);
        await Page.SetViewportSizeAsync(1280, 720);

        await Page.Locator(".llm-settings-btn").ClickAsync();
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        await Expect(temperature).ToHaveValueAsync("1");
        await Expect(topP).ToHaveValueAsync("0.95");
        await Expect(topK).ToHaveValueAsync("64");
        await profileEditor.GetByTestId("cancel-profile-btn").ClickAsync();
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']").FillAsync(TofuSourceText);
        await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();
        await WaitForLocatorWithRefreshAsync(Page.Locator("a.review-action-btn").First);
        Assert.AreEqual(1.0, mockServer.LastTemperature);
        Assert.AreEqual(0.95, mockServer.LastTopP);
        Assert.AreEqual(64, mockServer.LastTopK);

        await Page.Locator(".llm-settings-btn").ClickAsync();
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        await Expect(temperature).ToHaveValueAsync("1");
        await temperature.FillAsync("");
        await topP.FillAsync("");
        await topK.FillAsync("");
        await Page.RunAndWaitForResponseAsync(
            () => profileEditor.GetByTestId("save-profile-btn").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles/")
                && resp.Request.Method == "PUT"
                && resp.Ok
        );
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        await Page.Locator(".llm-settings-btn").ClickAsync();
        await OpenLlmSettingsTabAsync(dialog, "Connections");
        await Expect(dialog.Locator(".connection-card")).ToContainTextAsync(mockServer.BaseUrl);
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        await Expect(temperature).ToHaveValueAsync("");
        await Expect(topP).ToHaveValueAsync("");
        await Expect(topK).ToHaveValueAsync("");
        await profileEditor.GetByTestId("cancel-profile-btn").ClickAsync();
        await Expect(profileEditor).Not.ToBeVisibleAsync();
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionReview_RecipeDetailPreview_InlineToggleAndDialogPreview_WorksAsExpected()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();

        await RegisterAndLoginAsync();

        // 1. Configure LLM settings pointing to mock server
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await ConfigureLlmInDialogAsync(dialog, mockServer.BaseUrl, "qwen2.5:14b");
        await Expect(dialog).Not.ToBeVisibleAsync();

        // 2. Submit a raw text recipe
        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']").FillAsync(TofuSourceText);
        await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();

        var reviewBtn = Page.Locator("a.review-action-btn").First;
        await WaitForLocatorWithRefreshAsync(reviewBtn);
        await reviewBtn.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/ingest/review/.*"));

        // 3. Verify Preview action exists in review header overflow menu
        await Page.Locator(".review-header button.review-actions-menu-btn").ClickAsync();
        var headerPreviewBtn = Page.Locator("button.preview-btn");
        await Expect(headerPreviewBtn).ToBeVisibleAsync();
        await Expect(headerPreviewBtn).ToContainTextAsync("Preview");
        await Page.Keyboard.PressAsync("Escape");

        // 4. Verify segmented view toggle in draft pane toolbar
        var paneToolbar = Page.Locator(".draft-pane-toolbar");
        await Expect(paneToolbar).ToBeVisibleAsync();

        var editToggle = paneToolbar.Locator("button", new() { HasText = "Edit Draft" });
        var previewToggle = paneToolbar.Locator("button", new() { HasText = "Recipe Preview" });
        await Expect(editToggle).ToBeVisibleAsync();
        await Expect(previewToggle).ToBeVisibleAsync();

        // Initially in Edit Draft mode
        await Expect(Page.Locator(".draft-form")).ToBeVisibleAsync();
        await Expect(Page.Locator("app-recipe-detail-preview")).Not.ToBeVisibleAsync();

        // 5. Click "Recipe Preview" in pane toolbar
        await previewToggle.ClickAsync();

        var inlinePreview = Page.Locator(".inline-preview-pane app-recipe-detail-preview");
        await Expect(inlinePreview).ToBeVisibleAsync();
        await Expect(Page.Locator(".draft-form")).Not.ToBeVisibleAsync();

        // Verify recipe details in preview
        await Expect(inlinePreview.Locator(".recipe-title"))
            .ToContainTextAsync("Crispy Sesame Tofu");
        await Expect(inlinePreview.Locator(".recipe-stats-strip")).ToContainTextAsync("15 min");
        await Expect(inlinePreview.Locator(".ingredients-column")).ToContainTextAsync("Garlic");
        await Expect(inlinePreview.Locator(".instructions-column"))
            .ToContainTextAsync("oil and sauté");

        // Verify expand button in pane toolbar
        var expandBtn = paneToolbar.Locator(".open-modal-preview-btn");
        await Expect(expandBtn).ToBeVisibleAsync();

        // 6. Switch back to Edit Draft
        await editToggle.ClickAsync();
        await Expect(Page.Locator(".draft-form")).ToBeVisibleAsync();
        await Expect(inlinePreview).Not.ToBeVisibleAsync();

        // 7. Open full modal preview via header overflow menu
        await Page.Locator(".review-header button.review-actions-menu-btn").ClickAsync();
        await headerPreviewBtn.ClickAsync();
        var previewModal = Page.Locator("app-recipe-detail-preview-dialog");
        await Expect(previewModal).ToBeVisibleAsync();
        await Expect(previewModal.Locator(".dialog-title"))
            .ToContainTextAsync("Recipe Detail Preview");
        await Expect(previewModal.Locator(".recipe-title"))
            .ToContainTextAsync("Crispy Sesame Tofu");

        // Close modal via "Back to Edit"
        await previewModal.Locator("button.back-btn").ClickAsync();
        await Expect(previewModal).Not.ToBeVisibleAsync();
        await Expect(Page.Locator(".draft-form")).ToBeVisibleAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionReview_DisplaysInlineIssuesOnIngredientAndStepCards()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        mockServer.ResponsePayload = """
            {
              "title": "Inline Diagnostics Recipe",
              "baseServings": 4,
              "ingredients": [
                {"displayName":"unknown","canonicalFoodName":"unknown","quantity":1,"unit":"Tbsp","originalRawText":"1 tbsp unknown"},
                {"displayName":"salt","canonicalFoodName":"salt","quantity":null,"unit":null,"originalRawText":"Salt"}
              ],
              "steps": [
                {"instruction":"Melt unknown and add salt.","ingredientIndices":[0],
                 "timers":[{"durationSeconds":60,"label":"Cook"}]}
              ]
            }
            """;
        await RegisterAndLoginAsync();
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var settings = Page.Locator("app-llm-settings-dialog");
        await ConfigureLlmInDialogAsync(settings, mockServer.BaseUrl, "qwen2.5:14b");

        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']")
            .FillAsync(
                "Inline Diagnostics Recipe\nIngredients:\n- 1 tbsp unknown\n- Salt\nInstructions:\nMelt unknown and add salt, about 1 minute."
            );

        var queuedResponse = await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync(),
            response =>
                response.Url.EndsWith("/api/ingestion/jobs/text", StringComparison.Ordinal)
                && response.Request.Method == "POST"
        );
        Assert.IsTrue(queuedResponse.Ok);
        using var queuedJob = JsonDocument.Parse(await queuedResponse.TextAsync());
        var jobId = queuedJob.RootElement.GetProperty("id").GetGuid();

        var reviewButton = Page.Locator($"a.review-action-btn[href*='{jobId}']");
        await WaitForLocatorWithRefreshAsync(reviewButton);
        await reviewButton.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/ingest/review/.*"));

        // Verify review diagnostics card lists each targeted issue with its message
        var reviewCard = Page.Locator(".review-diagnostics-card");
        await Expect(reviewCard).ToBeVisibleAsync();
        var jumpTargets = reviewCard.Locator(".diagnostic-targets .diagnostic-target");
        await Expect(jumpTargets.First).ToBeVisibleAsync();
        await Expect(jumpTargets).ToHaveCountAsync(2);
        await Expect(jumpTargets.First).ToContainTextAsync("meaningful food name");

        // Verify inline diagnostic banner inside ingredient card 0
        var ingredientCard = Page.Locator("#ingredient-card-0");
        await Expect(ingredientCard).ToBeVisibleAsync();
        var ingredientBanner = ingredientCard.Locator(".inline-diagnostic-banner");
        await Expect(ingredientBanner).ToBeVisibleAsync();
        await Expect(ingredientBanner).ToContainTextAsync("meaningful food name");

        // Verify inline diagnostic banner inside step card 1
        var stepCard = Page.Locator("#step-card-1");
        await Expect(stepCard).ToBeVisibleAsync();
        var stepBanner = stepCard.Locator(".inline-diagnostic-banner");
        await Expect(stepBanner).ToBeVisibleAsync();
        await Expect(stepBanner).ToContainTextAsync("vague label");

        // Clicking an issue scrolls to its card and highlights it in the issue's color
        var firstTargetClass = await jumpTargets.First.GetAttributeAsync("class") ?? "";
        var expectedHighlight = firstTargetClass.Contains(
            "severity-error",
            StringComparison.Ordinal
        )
            ? "highlight-error"
            : "highlight-warning";
        await jumpTargets.First.ClickAsync();
        await Expect(ingredientCard).ToBeInViewportAsync();
        await Expect(ingredientCard).ToHaveClassAsync(new Regex($@"\b{expectedHighlight}\b"));
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionReview_PublishedJob_CanOpenReviewAndUpdatePublishedRecipe()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        await RegisterAndLoginAsync();

        // 1. Configure LLM settings pointing to mock server
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await ConfigureLlmInDialogAsync(dialog, mockServer.BaseUrl, "qwen2.5:14b");

        // 2. Queue raw text recipe and wait for review
        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']").FillAsync(TofuSourceText);

        var queuedResponse = await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync(),
            response =>
                response.Url.EndsWith("/api/ingestion/jobs/text", StringComparison.Ordinal)
                && response.Request.Method == "POST"
        );
        Assert.IsTrue(queuedResponse.Ok);
        using var queuedJob = JsonDocument.Parse(await queuedResponse.TextAsync());
        var jobId = queuedJob.RootElement.GetProperty("id").GetGuid();

        var reviewBtn = Page.Locator($"a.review-action-btn[href*='{jobId}']");
        await WaitForLocatorWithRefreshAsync(reviewBtn);
        await reviewBtn.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($".*/ingest/review/{jobId}"));

        // 3. Publish initial recipe
        var publishBtn = Page.Locator(".publish-btn");
        await Expect(publishBtn).ToContainTextAsync("Approve & Publish");
        await publishBtn.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-zA-Z0-9-]+"));
        await Expect(Page.Locator("h1.recipe-title")).ToContainTextAsync("Crispy Sesame Tofu");

        // 4. Return to Ingest Hub and check Published tab
        await Page.GotoAsync($"{ServerUrl}/ingest");
        var publishedFilterTab = Page.Locator(
            "button.filter-pill",
            new() { HasText = "Published" }
        );
        await publishedFilterTab.ClickAsync();

        var jobCard = Page.Locator(
            ".job-card",
            new() { Has = Page.Locator($"a.review-action-btn[href*='{jobId}']") }
        );
        await Expect(jobCard).ToBeVisibleAsync();

        // Published job card has Review Side-by-Side directly visible and Open Recipe inside overflow menu
        var reviewSideBySideBtn = jobCard.Locator("a.review-action-btn");
        await Expect(reviewSideBySideBtn).ToBeVisibleAsync();
        await jobCard.Locator(".job-actions-menu-btn").ClickAsync();
        await Expect(Page.Locator("a.open-recipe-btn")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");

        // 5. Open Review Side-by-Side from the Published job card
        await reviewSideBySideBtn.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($".*/ingest/review/{jobId}"));

        // Verify "Open Published Recipe" link in header overflow menu and "Update Published Recipe" button
        await Page.Locator(".review-header button.review-actions-menu-btn").ClickAsync();
        await Expect(Page.Locator("a.open-recipe-btn")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");

        var updateBtn = Page.Locator(".publish-btn");
        await Expect(updateBtn).ToContainTextAsync("Update Published Recipe");

        // 6. Edit recipe title
        var titleInput = Page.Locator("input[formcontrolname='title']");
        await titleInput.FillAsync("Crispy Sesame Tofu Deluxe");

        // Click "Update Published Recipe"
        await updateBtn.ClickAsync();

        // 7. Verify redirected to published recipe and title updated in place
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-zA-Z0-9-]+"));
        await Expect(Page.Locator("h1.recipe-title"))
            .ToContainTextAsync("Crispy Sesame Tofu Deluxe");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionHub_RetryAll_RetriesAllMatchingFilterAcrossPages()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        await RegisterAndLoginAsync();

        // 1. Configure LLM settings pointing to mock server
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await ConfigureLlmInDialogAsync(dialog, mockServer.BaseUrl, "qwen2.5:14b");

        // 2. Queue raw text recipe
        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']").FillAsync(TofuSourceText);
        await Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync();

        // 3. On the default All tab, verify Retry All reflects total count and is clickable
        var retryAllBtn = Page.Locator(".queue-toolbar button.retry-all-tab-btn");
        await Expect(retryAllBtn).ToBeVisibleAsync();
        await Expect(retryAllBtn).ToBeEnabledAsync();
        await Expect(retryAllBtn).ToContainTextAsync("Retry All (");

        // Click Retry All and verify feedback banner
        await retryAllBtn.ClickAsync();
        var feedback = Page.Locator(".alert-banner.info-banner");
        await Expect(feedback).ToBeVisibleAsync();
        await Expect(feedback).ToContainTextAsync("Requeued");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LlmSettingsDialog_TabsAndModelProfileCrud_WorksEndToEnd()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        await RegisterAndLoginAsync();

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        // 1. Verify the four tabs. A household without connections starts on Connections.
        foreach (var tabName in new[] { "Workflows", "Connections", "Models", "Profiles" })
        {
            await Expect(dialog.Locator(".mdc-tab", new() { HasText = tabName }))
                .ToBeVisibleAsync();
        }
        await Expect(dialog.Locator(".mdc-tab", new() { HasText = "Connections" }))
            .ToHaveAttributeAsync("aria-selected", "true");
        await Expect(dialog.GetByTestId("add-connection-btn")).ToBeVisibleAsync();

        await OpenLlmSettingsTabAsync(dialog, "Workflows");
        await Expect(dialog.GetByTestId("workflows-go-connections-btn")).ToBeVisibleAsync();

        await OpenLlmSettingsTabAsync(dialog, "Models");
        await Expect(dialog.GetByTestId("go-to-connections-btn")).ToBeVisibleAsync();

        // Fresh household starts with zero profiles and no Restore Defaults button
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        var addProfileBtn = dialog.Locator("[data-testid='add-profile-btn']");
        await Expect(addProfileBtn).ToBeVisibleAsync();
        await Expect(addProfileBtn).ToBeDisabledAsync();
        await Expect(dialog.GetByTestId("profiles-empty-state")).ToBeVisibleAsync();
        await Expect(dialog.Locator("[data-testid='restore-defaults-btn']")).ToHaveCountAsync(0);

        // 2. Add a connection and saved model -> auto-creates its undeletable Defaults profile
        await AddLlmConnectionInDialogAsync(dialog, mockServer.BaseUrl);
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");

        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await Expect(addProfileBtn).ToBeEnabledAsync();
        var defaultsCard = GetLlmProfileCard(dialog, "qwen2.5:14b", "Defaults");
        await Expect(defaultsCard).ToBeVisibleAsync();
        await Expect(defaultsCard).ToContainTextAsync("Default");

        // Editing Defaults locks Model and Display Name, and Defaults cannot be deleted
        await defaultsCard.Locator(".card-menu-btn").ClickAsync();
        await Expect(Page.Locator("button.delete-card-btn")).ToHaveCountAsync(0);
        await Page.Locator("button.edit-card-btn").ClickAsync();
        var editorForm = Page.GetByTestId("profile-editor-form");
        await Expect(editorForm).ToBeVisibleAsync();
        await Expect(editorForm.GetByTestId("profile-form-name")).ToBeDisabledAsync();
        await Expect(editorForm.GetByTestId("profile-form-model"))
            .ToHaveAttributeAsync("aria-disabled", "true");
        await editorForm.GetByTestId("cancel-profile-btn").ClickAsync();
        await Expect(editorForm).Not.ToBeVisibleAsync();

        // 3. Add a custom profile scoped to qwen2.5:14b
        await addProfileBtn.ClickAsync();
        await Expect(editorForm).ToBeVisibleAsync();

        await editorForm.Locator("[data-testid='profile-form-name']").FillAsync("Thinking");
        await editorForm
            .Locator("[data-testid='profile-form-summary']")
            .FillAsync("Fast and accurate extraction profile.");
        await editorForm.Locator("[data-testid='profile-form-context']").FillAsync("16384");
        await editorForm.Locator("[data-testid='profile-form-timeout']").FillAsync("450");
        await editorForm.Locator("[data-testid='profile-form-temperature']").FillAsync("0.7");
        await editorForm.Locator("[data-testid='profile-form-top-p']").FillAsync("0.9");
        await editorForm.Locator("[data-testid='profile-form-top-k']").FillAsync("40");
        await editorForm
            .Locator("[data-testid='profile-form-notes']")
            .FillAsync("Custom profile note");

        await Page.RunAndWaitForResponseAsync(
            () => editorForm.Locator("[data-testid='save-profile-btn']").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles")
                && resp.Request.Method == "POST"
                && resp.Ok
        );
        await Expect(editorForm).Not.ToBeVisibleAsync();

        // Verify custom card appears under the qwen2.5:14b model group
        var customCard = GetLlmProfileCard(dialog, "qwen2.5:14b", "Thinking");
        await Expect(customCard).ToBeVisibleAsync();
        await Expect(customCard.Locator(".profile-card-summary"))
            .ToContainTextAsync("Fast and accurate extraction profile.");

        // 4. Verify the single Workflows select groups both Defaults and Thinking under qwen2.5:14b @ Test LLM
        await OpenLlmSettingsTabAsync(dialog, "Workflows");
        var workflowSelect = dialog.GetByTestId("workflow-text-select");
        await Expect(workflowSelect).ToBeVisibleAsync();
        await workflowSelect.ClickAsync();
        var modelOptgroup = Page.Locator(
            "mat-optgroup",
            new()
            {
                Has = Page.Locator(
                    ".mat-mdc-optgroup-label",
                    new() { HasText = LlmConfigName("qwen2.5:14b") }
                ),
            }
        );
        await Expect(modelOptgroup.Locator("mat-option", new() { HasText = "Defaults" }))
            .ToBeVisibleAsync();
        var customOption = modelOptgroup.Locator("mat-option", new() { HasText = "Thinking" });
        await Expect(customOption).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(customOption).Not.ToBeVisibleAsync();

        // 5. Switch back to Profiles tab, edit custom profile, then delete it
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await Expect(customCard).ToBeVisibleAsync();
        await customCard.Locator(".card-menu-btn").ClickAsync();
        await Page.Locator("button.edit-card-btn").ClickAsync();
        await Expect(editorForm).ToBeVisibleAsync();

        await editorForm
            .Locator("[data-testid='profile-form-summary']")
            .FillAsync("Updated summary for testing.");
        await Page.RunAndWaitForResponseAsync(
            () => editorForm.Locator("[data-testid='save-profile-btn']").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles")
                && resp.Request.Method == "PUT"
                && resp.Ok
        );
        await Expect(editorForm).Not.ToBeVisibleAsync();
        await Expect(customCard.Locator(".profile-card-summary"))
            .ToContainTextAsync("Updated summary for testing.");

        await customCard.Locator(".card-menu-btn").ClickAsync();
        await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button.delete-card-btn").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-profiles")
                && resp.Request.Method == "DELETE"
                && resp.Ok
        );
        await Expect(customCard).Not.ToBeVisibleAsync();

        // 6. Deleting the unassigned model removes its Defaults profile too
        await OpenLlmSettingsTabAsync(dialog, "Models");
        var modelCard = dialog.Locator(
            ".model-config-card",
            new() { HasText = LlmConfigName("qwen2.5:14b") }
        );
        await modelCard.GetByTestId("model-config-actions-menu-btn").ClickAsync();
        await Page.RunAndWaitForResponseAsync(
            () => Page.GetByTestId("delete-model-config-btn").ClickAsync(),
            resp =>
                resp.Url.Contains("/api/llm-settings/model-configurations/")
                && resp.Request.Method == "DELETE"
                && resp.Ok
        );
        await OpenLlmSettingsTabAsync(dialog, "Profiles");
        await Expect(dialog.GetByTestId("profiles-empty-state")).ToBeVisibleAsync();

        // 7. Close dialog
        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LlmSettingsDialog_MobileViewport_360px_RendersTabsWithoutOverflow()
    {
        await Page.SetViewportSizeAsync(360, 640);
        await RegisterAndLoginAsync();

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();

        var dialog = Page.Locator("app-llm-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        async Task AssertNoOverflowAsync(string context) =>
            Assert.IsTrue(
                await Page.EvaluateAsync<bool>(
                    "document.documentElement.scrollWidth <= window.innerWidth"
                ),
                $"Viewport horizontal overflow detected on {context}."
            );

        foreach (var tabName in new[] { "Workflows", "Connections", "Models", "Profiles" })
        {
            await OpenLlmSettingsTabAsync(dialog, tabName);
            await AssertNoOverflowAsync($"tab '{tabName}'");
        }

        await OpenLlmSettingsTabAsync(dialog, "Connections");
        await dialog.GetByTestId("add-connection-btn").ClickAsync();
        var connectionEditor = Page.GetByTestId("connection-editor-form");
        await Expect(connectionEditor).ToBeVisibleAsync();
        await AssertNoOverflowAsync("the connection editor");
        await connectionEditor.GetByTestId("cancel-connection-btn").ClickAsync();
        await Expect(connectionEditor).Not.ToBeVisibleAsync();

        await dialog
            .GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true })
            .ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionHub_SortJobsByNameCreatedAndUpdated_WorksOnDesktopAndMobile()
    {
        await RegisterAndLoginAsync();

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Expect(Page).ToHaveURLAsync(new Regex(@".*/ingest(\?.*)?$"));

        // Pause ingestion so queued jobs remain in deterministic order
        var toggleBtn = Page.Locator(".toggle-ingestion-btn");
        if ((await toggleBtn.InnerTextAsync()).Contains("Pause Ingestion"))
        {
            await toggleBtn.ClickAsync();
            await Expect(Page.Locator(".paused-ingestion-banner")).ToBeVisibleAsync();
        }

        // Enqueue 3 jobs with distinct titles and creation times via the authenticated browser context
        var createdIds = await Page.EvaluateAsync<string[]>(
            @"async () => {
                const tokenKey = Object.keys(localStorage).find(k => k.endsWith('-token'));
                const token = tokenKey ? localStorage.getItem(tokenKey) : null;
                if (!token) throw new Error('Missing auth token in localStorage');
                const headers = {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${token}`
                };

                const titles = ['Beta Soup', 'Gamma Salad', 'Alpha Bread'];
                const ids = [];
                for (const title of titles) {
                    const res = await fetch('/api/ingestion/jobs/text', {
                        method: 'POST',
                        headers,
                        body: JSON.stringify({ rawText: title + ' recipe ingredients and steps', titleHint: title })
                    });
                    if (!res.ok) throw new Error('Failed to enqueue ' + title + ': ' + res.status);
                    const data = await res.json();
                    ids.push(data.id);
                    await new Promise(r => setTimeout(r, 30));
                }

                // Touch Beta Soup's draft so its ModifiedAt is newest
                await new Promise(r => setTimeout(r, 30));
                const draftRes = await fetch(`/api/ingestion/jobs/${ids[0]}/draft`, {
                    method: 'PUT',
                    headers,
                    body: JSON.stringify({
                        title: 'Beta Soup',
                        description: 'Updated',
                        prepTimeMinutes: 10,
                        cookTimeMinutes: 20,
                        servings: 2,
                        difficulty: 'Easy',
                        ingredients: [],
                        steps: [],
                        tags: [],
                        confidenceScore: 0.9
                    })
                });
                if (!draftRes.ok) throw new Error('Failed to update draft: ' + draftRes.status);
                return ids;
            }"
        );
        Assert.HasCount(3, createdIds);

        await Page.Locator(".refresh-main-btn").ClickAsync();
        await Expect(Page.Locator(".job-card .job-title").First).ToBeVisibleAsync();

        var searchRow = Page.Locator(".queue-search-row");
        var sortSelect = searchRow.Locator(".sort-form-field mat-select");
        var sortDirectionBtn = searchRow.Locator(".sort-direction-btn");
        await Expect(sortSelect).ToBeVisibleAsync();
        await Expect(sortDirectionBtn).ToBeVisibleAsync();

        async Task SelectSortByAsync(string optionText)
        {
            await sortSelect.ClickAsync();
            var option = Page.Locator("mat-option", new() { HasText = optionText });
            var response = await Page.RunAndWaitForResponseAsync(
                () => option.ClickAsync(),
                r => r.Url.Contains("/api/ingestion/jobs?", StringComparison.Ordinal) && r.Ok
            );
            Assert.IsTrue(response.Ok);
        }

        async Task ToggleSortDirectionAsync()
        {
            var response = await Page.RunAndWaitForResponseAsync(
                () => sortDirectionBtn.ClickAsync(),
                r => r.Url.Contains("/api/ingestion/jobs?", StringComparison.Ordinal) && r.Ok
            );
            Assert.IsTrue(response.Ok);
        }

        var targetTitles = Page.Locator(".job-card .job-title")
            .Filter(new() { HasTextRegex = new Regex("^(Alpha Bread|Beta Soup|Gamma Salad)$") });

        async Task AssertOrderAsync(params string[] expectedTitles)
        {
            await Expect(targetTitles).ToHaveTextAsync(expectedTitles);
        }

        // Default: Created (Desc) -> Alpha Bread, Gamma Salad, Beta Soup
        await AssertOrderAsync("Alpha Bread", "Gamma Salad", "Beta Soup");

        // Toggle to Created (Asc)
        await ToggleSortDirectionAsync();
        await AssertOrderAsync("Beta Soup", "Gamma Salad", "Alpha Bread");

        // Switch to Name (still Asc) -> Alpha Bread, Beta Soup, Gamma Salad
        await SelectSortByAsync("Name");
        await AssertOrderAsync("Alpha Bread", "Beta Soup", "Gamma Salad");

        // Toggle to Name (Desc) -> Gamma Salad, Beta Soup, Alpha Bread
        await ToggleSortDirectionAsync();
        await AssertOrderAsync("Gamma Salad", "Beta Soup", "Alpha Bread");

        // Switch to Updated (still Desc) -> Beta Soup was updated last
        await SelectSortByAsync("Updated");
        await AssertOrderAsync("Beta Soup", "Alpha Bread", "Gamma Salad");

        // Toggle to Updated (Asc) -> Gamma Salad, Alpha Bread, Beta Soup
        await ToggleSortDirectionAsync();
        await AssertOrderAsync("Gamma Salad", "Alpha Bread", "Beta Soup");

        // Verify 360px mobile viewport renders search & sort controls cleanly without horizontal overflow
        await Page.SetViewportSizeAsync(360, 800);
        await Expect(sortSelect).ToBeVisibleAsync();
        await Expect(sortDirectionBtn).ToBeVisibleAsync();
        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "Viewport horizontal overflow detected at 360px on ingestion hub with sort selector."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MultiStageIngestion_RichTokensAndReplacements_ScalesAndTogglesUnitsCleanly()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        mockServer.ExtraModels.Add("embeddinggemma");
        mockServer.ResponsePayload = """
            {
              "title": "Baked Meatloaf",
              "description": "Classic loaf baked in a pan.",
              "baseServings": 4,
              "prepTimeMinutes": 10,
              "cookTimeMinutes": 40,
              "totalTimeMinutes": 50,
              "ingredients": [
                {
                  "displayName": "ground beef",
                  "canonicalFoodName": "ground beef",
                  "quantity": 1,
                  "unit": "Lb",
                  "originalRawText": "1 lb ground beef",
                  "replacements": [
                    {
                      "name": "ground turkey",
                      "quantity": 1.25,
                      "unit": "lb",
                      "prepNote": "lean"
                    }
                  ]
                }
              ],
              "steps": [
                {
                  "instruction": "Sear ||{\"type\":\"ingredient\",\"ingredient\":\"ground beef\",\"amount\":1,\"unit\":\"lb\"}|| with ||{\"type\":\"mixture\",\"name\":\"spice rub\",\"amount\":2,\"unit\":\"tbsp\"}|| in a ||{\"type\":\"dimension\",\"value\":9,\"unit\":\"inch\",\"hyphenated\":true}|| pan and a ||{\"type\":\"fixed\",\"amount\":1,\"unit\":\"cup\",\"name\":\"water bath\",\"hyphenated\":true}|| at ||{\"type\":\"temperature\",\"fahrenheit\":350}|| for ||{\"type\":\"timer\",\"seconds\":300,\"maxSeconds\":420,\"label\":\"Roast\"}||.",
                  "ingredientIndices": [0]
                }
              ],
              "suggestedTagNames": ["Dinner"]
            }
            """;

        await RegisterAndLoginAsync();
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var dialog = Page.Locator("app-llm-settings-dialog");
        await AddLlmConnectionInDialogAsync(dialog, mockServer.BaseUrl);
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");
        await AddLlmModelInDialogAsync(dialog, "embeddinggemma");
        await AssignLlmWorkflowAsync(dialog, "text", "qwen2.5:14b");
        await AssignLlmWorkflowAsync(dialog, "embedding", "embeddinggemma");
        await SaveLlmWorkflowsAsync(dialog);

        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']")
            .FillAsync(
                "Baked Meatloaf\nIngredients:\n- 1 lb ground beef (or 1.25 lb lean ground turkey)\nInstructions:\n1. Sear 1 lb ground beef with 2 tbsp spice rub in a 9-inch pan and a 1-cup water bath at 350°F for 5 to 7 minutes."
            );

        var queuedRes = await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync(),
            r => r.Url.EndsWith("/api/ingestion/jobs/text", StringComparison.Ordinal) && r.Ok
        );
        using var queuedDoc = JsonDocument.Parse(await queuedRes.TextAsync());
        var jobId = queuedDoc.RootElement.GetProperty("id").GetGuid();

        var reviewButton = Page.Locator($"a.review-action-btn[href*='{jobId}']");
        await WaitForLocatorWithRefreshAsync(reviewButton);
        Assert.IsGreaterThanOrEqualTo(1, mockServer.EmbeddingCallCount);
        await reviewButton.ClickAsync();

        await Expect(Page.Locator(".replacement-sub-row input[formcontrolname='displayName']"))
            .ToHaveValueAsync("ground turkey");

        await Page.Locator("button[aria-label='Approve and publish recipe']").ClickAsync();
        await Expect(Page.Locator(".recipe-title")).ToHaveTextAsync("Baked Meatloaf");

        var pageText = Page.Locator(".recipe-detail-page");
        await Expect(pageText).ToContainTextAsync("or 1 1/4 lb ground turkey (lean)");
        await Expect(pageText).ToContainTextAsync("1 lb ground beef");
        await Expect(pageText).ToContainTextAsync("2 tbsp spice rub");
        await Expect(pageText).ToContainTextAsync("9-inch");
        await Expect(pageText).ToContainTextAsync("1-cup water bath");
        await Expect(pageText).ToContainTextAsync("350°F");
        await Expect(pageText).ToContainTextAsync("5–7m (Roast)");

        // Scale to 2x: ingredient, mixture, and replacement scale; fixed & dimension stay unscaled.
        await Page.GetByRole(AriaRole.Button, new() { Name = "2x", Exact = true }).ClickAsync();
        await Expect(pageText).ToContainTextAsync("2 1/2 lb ground turkey (lean)");
        await Expect(pageText).ToContainTextAsync("2 lb ground beef");
        await Expect(pageText).ToContainTextAsync("1/4 cup spice rub");
        await Expect(pageText).ToContainTextAsync("9-inch");
        await Expect(pageText).ToContainTextAsync("1-cup water bath");

        // Toggle to Metric: dimension converts 9-inch -> 23-cm and temp converts 350°F -> 177°C.
        await Page.Locator("mat-button-toggle[value='Metric']").ClickAsync();
        await Expect(pageText).ToContainTextAsync("23-cm");
        await Expect(pageText).ToContainTextAsync("177°C");

        Assert.IsTrue(
            await Page.EvaluateAsync<bool>(
                "document.documentElement.scrollWidth <= window.innerWidth"
            ),
            "Viewport horizontal overflow detected at 360px on Recipe Detail."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionReview_RecipeReferenceAutofill_FiltersAndLinksCookbookRecipe()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var existingSubRecipeTitle = $"Foolproof Herb Pesto {suffix}";

        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        mockServer.ResponsePayload = """
            {
              "title": "Roasted Gnocchi Bowl",
              "description": "Crispy gnocchi tossed with pesto.",
              "baseServings": 4,
              "prepTimeMinutes": 10,
              "cookTimeMinutes": 20,
              "totalTimeMinutes": 30,
              "ingredients": [
                {
                  "displayName": "herb pesto",
                  "canonicalFoodName": "herb pesto",
                  "quantity": 1,
                  "unit": "Cup",
                  "originalRawText": "1 cup herb pesto"
                }
              ],
              "steps": [
                {
                  "instruction": "Toss warm gnocchi with pesto."
                }
              ],
              "suggestedTagNames": ["Dinner"]
            }
            """;

        await RegisterAndLoginAsync();

        // Seed existing cookbook recipe to autofill
        await Page.EvaluateAsync(
            """
            async (title) => {
              const tokenKey = Object.keys(localStorage).find((key) => key.endsWith('-token'));
              const token = tokenKey ? localStorage.getItem(tokenKey) : null;
              const response = await fetch('/api/recipes', {
                method: 'POST',
                headers: {
                  'Content-Type': 'application/json',
                  Authorization: `Bearer ${token}`,
                },
                body: JSON.stringify({
                  title,
                  status: 'Published',
                  baseServings: 4,
                  yieldDisplay: '1 cup',
                  ingredients: [{ quantity: 2, unit: 'Cup', displayName: 'Fresh Basil' }],
                  steps: [{ instruction: 'Blend until smooth.' }],
                }),
              });
              if (!response.ok) {
                throw new Error(`Failed to seed cookbook recipe: ${await response.text()}`);
              }
            }
            """,
            existingSubRecipeTitle
        );

        await Page.GotoAsync($"{ServerUrl}/ingest");
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var dialog = Page.Locator("app-llm-settings-dialog");
        await AddLlmConnectionInDialogAsync(dialog, mockServer.BaseUrl);
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");
        await AssignLlmWorkflowAsync(dialog, "text", "qwen2.5:14b");
        await SaveLlmWorkflowsAsync(dialog);

        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']")
            .FillAsync("Roasted Gnocchi Bowl\nIngredients:\n- 1 cup herb pesto\nSteps:\n1. Toss.");

        var queuedRes = await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync(),
            r => r.Url.EndsWith("/api/ingestion/jobs/text", StringComparison.Ordinal) && r.Ok
        );
        using var queuedDoc = JsonDocument.Parse(await queuedRes.TextAsync());
        var jobId = queuedDoc.RootElement.GetProperty("id").GetGuid();

        var reviewButton = Page.Locator($"a.review-action-btn[href*='{jobId}']");
        await WaitForLocatorWithRefreshAsync(reviewButton);
        await reviewButton.ClickAsync();

        var ingredientCard = Page.Locator(".ingredient-row-card").First;
        await ingredientCard
            .Locator("mat-checkbox[formcontrolname='isRecipeReference'] input[type='checkbox']")
            .CheckAsync();

        var refAutoInput = ingredientCard.Locator("app-recipe-autocomplete input");
        await Expect(refAutoInput).ToBeVisibleAsync();
        await refAutoInput.FillAsync($"herb pesto {suffix}");

        var option = Page.Locator("mat-option", new() { HasText = existingSubRecipeTitle }).First;
        await Expect(option).ToBeVisibleAsync();
        await option.ClickAsync();

        await Expect(refAutoInput).ToHaveValueAsync(existingSubRecipeTitle);
        await Expect(ingredientCard.Locator(".recipe-reference-pill"))
            .ToContainTextAsync($"Linked Recipe: {existingSubRecipeTitle}");

        await Page.Locator("button[aria-label='Approve and publish recipe']").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes/[a-f0-9-]+$"));
        await Expect(Page.Locator(".sub-recipe-inline-panel"))
            .ToContainTextAsync(existingSubRecipeTitle);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IngestionHub_LiveMonitor_StreamsThinkingAndAutoUpdatesQueueWithoutRefreshAsync()
    {
        await using var mockServer = await MockLanLlmAndBlogServer.StartAsync();
        var holdGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        mockServer.StreamThinkingChunks =
        [
            "\n\nAnalyzing recipe structure for Crispy Sesame Tofu.\n",
            "Checking garlic cloves, toasted sesame oil measurements, and cooking method.\n",
            "Verifying ingredient quantities, canonical food names, and unit conversions for accuracy.\n",
            "Inspecting every instruction step to preserve verbatim prose while tokenizing measurements.",
        ];
        mockServer.StreamHoldGate = holdGate;

        await RegisterAndLoginAsync();
        await Page.GotoAsync($"{ServerUrl}/ingest");

        // 1. Live Sync pill should connect automatically on the Ingestion Hub
        await Expect(Page.Locator(".sync-status-pill.live")).ToContainTextAsync("Live Sync");

        // Configure LLM settings pointing to our streaming mock server
        await Page.Locator(".llm-settings-btn").ClickAsync();
        var dialog = Page.Locator("app-llm-settings-dialog");
        await AddLlmConnectionInDialogAsync(dialog, mockServer.BaseUrl);
        await AddLlmModelInDialogAsync(dialog, "qwen2.5:14b");
        await AssignLlmWorkflowAsync(dialog, "text", "qwen2.5:14b");
        await SaveLlmWorkflowsAsync(dialog);

        // 2. Submit a raw text recipe and watch the live monitor appear automatically
        await Page.Locator("button.tab-pill", new() { HasText = "Paste Raw Text" }).ClickAsync();
        await Page.Locator("textarea[formcontrolname='rawText']")
            .FillAsync(
                "Crispy Sesame Tofu\nIngredients:\n- 2 cloves garlic, minced\n- 2 tbsp toasted sesame oil\nSteps:\n1. Heat oil and sauté garlic for 2 minutes."
            );

        var queuedRes = await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button[aria-label='Queue raw text recipe']").ClickAsync(),
            r => r.Url.EndsWith("/api/ingestion/jobs/text", StringComparison.Ordinal) && r.Ok
        );
        using var queuedDoc = JsonDocument.Parse(await queuedRes.TextAsync());
        var jobId = queuedDoc.RootElement.GetProperty("id").GetGuid();

        // 3. Assert live monitor card, segmented workflow bar, and streamed thinking prose appear mid-flight
        var monitor = Page.Locator("app-ingestion-live-monitor .live-monitor-card");
        await Expect(monitor).ToBeVisibleAsync(new() { Timeout = 15000 });
        await Expect(monitor.Locator(".workflow-segment").First).ToBeVisibleAsync();

        // Verify workflow segment labels do not embed conflicting step numbers (e.g. "3. Match" next to "Step 4 of 7")
        var segmentLabels = await monitor
            .Locator(".workflow-segment .segment-label")
            .AllTextContentsAsync();
        Assert.IsGreaterThanOrEqualTo(
            6,
            segmentLabels.Count,
            $"Expected workflow segments to be rendered, found: {string.Join(", ", segmentLabels)}"
        );
        foreach (var label in segmentLabels)
        {
            Assert.IsFalse(
                Regex.IsMatch(label.Trim(), @"^\d+\.\s"),
                $"Workflow segment label '{label}' should not contain a hardcoded leading step number."
            );
        }

        await Expect(monitor.Locator(".thinking-prose-content").First)
            .ToContainTextAsync(
                "Analyzing recipe structure for Crispy Sesame Tofu.",
                new() { Timeout = 15000 }
            );

        // 3b. Verify stream viewport uses a fixed height from the start (compact 300px, expanded 540px)
        //     so content below the monitor does not shift downward as tokens and sections stream in.
        var streamViewport = monitor.Locator(".stream-viewport");
        var heightToggleBtn = monitor.Locator("button.height-toggle-btn");
        var midFlightCompactHeight = await streamViewport.EvaluateAsync<double>(
            "el => Math.round(el.getBoundingClientRect().height)"
        );
        Assert.AreEqual(
            300.0,
            midFlightCompactHeight,
            "Stream viewport should render at a fixed 300px compact height even with short content."
        );

        await heightToggleBtn.ClickAsync();
        var midFlightExpandedHeight = await streamViewport.EvaluateAsync<double>(
            "el => Math.round(el.getBoundingClientRect().height)"
        );
        Assert.AreEqual(
            540.0,
            midFlightExpandedHeight,
            "Stream viewport should render at a fixed 540px expanded height when toggled tall."
        );

        await heightToggleBtn.ClickAsync();
        var restoredCompactHeight = await streamViewport.EvaluateAsync<double>(
            "el => Math.round(el.getBoundingClientRect().height)"
        );
        Assert.AreEqual(
            300.0,
            restoredCompactHeight,
            "Stream viewport should return to a fixed 300px compact height when toggled back."
        );

        // 4. Verify responsive rendering on 360px mobile viewport while active
        await Page.SetViewportSizeAsync(360, 800);
        await Expect(monitor).ToBeVisibleAsync();
        var hasHorizontalOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 2"
        );
        Assert.IsFalse(
            hasHorizontalOverflow,
            "Live monitor should fit cleanly within a 360px mobile viewport without horizontal overflow."
        );
        await Page.SetViewportSizeAsync(1280, 900);

        // 5. Release mock stream gate so extraction completes
        mockServer.StreamHoldGate = null;
        holdGate.TrySetResult();

        // 6. Toggle Show JSON Output and verify the structured output appears in the history
        var showJsonBtn = monitor.Locator("button.json-toggle-pill");
        await showJsonBtn.ClickAsync();
        await Expect(monitor.Locator(".output-json-pre").First)
            .ToBeVisibleAsync(new() { Timeout = 15000 });

        // 7. Job card MUST transition to Ready for Review automatically via SignalR without clicking Refresh!
        var reviewButton = Page.Locator($"a.review-action-btn[href*='{jobId}']");
        await Expect(reviewButton).ToBeVisibleAsync(new() { Timeout = 20000 });

        // 8. Verify multiple call trace cards never squish inside the scrollable stream viewport
        var streamMetrics = await monitor
            .Locator(".stream-viewport")
            .EvaluateAsync<JsonElement>(
                """
                viewport => {
                  const cards = [...viewport.querySelectorAll('.call-trace-card')];
                  const cardHeights = cards.map(c => c.getBoundingClientRect().height);
                  const flexShrinks = cards.map(c => getComputedStyle(c).flexShrink);
                  const firstProse = viewport.querySelector('.thinking-prose-text')?.textContent ?? '';
                  const initialScrollHeight = viewport.scrollHeight;
                  const clientHeight = viewport.clientHeight;
                  const canScroll = initialScrollHeight > clientHeight;
                  viewport.scrollTop = 0;
                  const topAfterScrollUp = viewport.scrollTop;
                  viewport.scrollTop = initialScrollHeight;
                  const topAfterScrollDown = viewport.scrollTop;
                  return {
                    viewportHeight: Math.round(viewport.getBoundingClientRect().height),
                    cardCount: cards.length,
                    minCardHeight: cardHeights.length > 0 ? Math.min(...cardHeights) : 0,
                    allFlexShrinkZero: flexShrinks.every(v => v === '0'),
                    hasLeadingNewline: firstProse.startsWith('\n'),
                    canScroll,
                    topAfterScrollUp,
                    topAfterScrollDown,
                  };
                }
                """
            );
        Assert.AreEqual(
            300.0,
            streamMetrics.GetProperty("viewportHeight").GetDouble(),
            "Stream viewport must remain at a fixed 300px compact height after multiple calls complete."
        );
        Assert.IsGreaterThanOrEqualTo(
            2,
            streamMetrics.GetProperty("cardCount").GetInt32(),
            "Expected multiple LLM call trace cards across pipeline stages."
        );
        Assert.IsGreaterThanOrEqualTo(
            32.0,
            streamMetrics.GetProperty("minCardHeight").GetDouble(),
            "Call trace cards must retain full non-squished height inside the stream viewport."
        );
        Assert.IsTrue(
            streamMetrics.GetProperty("allFlexShrinkZero").GetBoolean(),
            "Call trace cards must set flex-shrink: 0 so Flexbox does not flatten earlier calls."
        );
        Assert.IsFalse(
            streamMetrics.GetProperty("hasLeadingNewline").GetBoolean(),
            "Thinking prose must trim leading blank newlines."
        );
        Assert.IsTrue(
            streamMetrics.GetProperty("canScroll").GetBoolean(),
            "Stream viewport must overflow vertically when multiple calls exceed max-height."
        );
        Assert.AreEqual(0, streamMetrics.GetProperty("topAfterScrollUp").GetInt32());
        Assert.IsGreaterThan(
            0,
            streamMetrics.GetProperty("topAfterScrollDown").GetInt32(),
            "Stream viewport must actually scroll vertically to inspect call history."
        );
    }
}
