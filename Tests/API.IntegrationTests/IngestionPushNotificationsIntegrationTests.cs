using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Push;
using App.Core.Recipes;
using App.Data;
using App.Infrastructure.Push;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class IngestionPushNotificationsIntegrationTests
{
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

    private sealed class FakeRecipePipeline(string title) : IIngestionRecipePipeline
    {
        public bool ShouldThrow { get; set; }

        public Task<IngestionPipelineResult> RunAsync(
            IngestionPipelineRequest request,
            CancellationToken cancellationToken = default
        )
        {
            if (ShouldThrow)
            {
                throw new InvalidOperationException("Simulated extraction boom");
            }

            var draft = new IngestionExtractedDraftDto(
                Title: title,
                Description: "Golden garlic bread.",
                BaseServings: 4m,
                PrepTimeMinutes: 5,
                CookTimeMinutes: 10,
                TotalTimeMinutes: 15,
                Difficulty: RecipeDifficulty.Easy,
                Ingredients:
                [
                    new IngestionDraftIngredientDto(
                        Quantity: 1m,
                        Unit: MeasurementUnit.Cup,
                        DisplayName: "Flour",
                        CreateNewFoodItem: true,
                        OriginalRawText: "1 cup flour"
                    ),
                ],
                Steps: [new IngestionDraftStepDto(Instruction: "Mix and bake.")],
                ConfidenceScore: 0.95m
            );

            return Task.FromResult(
                new IngestionPipelineResult(
                    draft,
                    IsPlausibleRecipe: true,
                    ExtractedModel: "test-model"
                )
            );
        }

        public Task<IngestionPipelineResult> CompileExternalExtractionAsync(
            ExternalExtractionPipelineRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }

    private sealed class RecordingPushNotificationService : IPushNotificationService
    {
        public List<PushNotificationMessage> BroadcastMessages { get; } = [];
        public bool ThrowOnBroadcast { get; set; }

        public Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PushConfigDto(true, "pub"));

        public Task<IReadOnlyList<PushSubscriptionDto>> GetUserSubscriptionsAsync(
            Guid userId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<IReadOnlyList<PushSubscriptionDto>>([]);

        public Task<PushSubscriptionDto> SubscribeAsync(
            Guid userId,
            RegisterPushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<PushSubscriptionDto?> UpdateSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            UpdatePushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<PushSubscriptionDto?>(null);

        public Task<bool> UnsubscribeByEndpointAsync(
            Guid userId,
            string endpoint,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(false);

        public Task<bool> DeleteSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(false);

        public Task<PushDispatchResultDto> SendTestToUserAsync(
            Guid userId,
            Guid? subscriptionId = null,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new PushDispatchResultDto(0, 0, 0, 0, []));

        public Task<PushDispatchResultDto> SendToUserAsync(
            Guid userId,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new PushDispatchResultDto(0, 0, 0, 0, []));

        public Task<PushDispatchResultDto> SendToUsersAsync(
            IEnumerable<Guid> userIds,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new PushDispatchResultDto(0, 0, 0, 0, []));

        public Task<PushDispatchResultDto> SendToAllSubscribedUsersAsync(
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            BroadcastMessages.Add(message);
            if (ThrowOnBroadcast)
            {
                throw new InvalidOperationException("Simulated push service outage");
            }

            return Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));
        }
    }

    [TestMethod]
    public async Task IngestionProcessor_DispatchesPushNotificationsForPublishedReviewAndTerminalFailure()
    {
        var fakePipeline = new FakeRecipePipeline("Garlic Focaccia");
        var recorder = new RecordingPushNotificationService();

        await using var customFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Llm:TextModel", "test-model");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IIngestionRecipePipeline>();
                services.AddSingleton<IIngestionRecipePipeline>(fakePipeline);
                services.RemoveAll<IPushNotificationService>();
                services.AddSingleton<IPushNotificationService>(recorder);
            });
        });

        using var client = customFactory.CreateClient();
        await RegisterAndAuthorizeAsync(client, "ingestpush@example.com", "ingestpush");

        // 1. Published (AutoPublish = true) -> /recipes/{id}
        var pubResp = await client.PostAsJsonAsync(
            "/api/ingestion/jobs/text",
            new EnqueueRawTextIngestionRequest(
                "Garlic Focaccia\n1 cup flour\nBake.",
                AutoPublish: true
            )
        );
        pubResp.EnsureSuccessStatusCode();
        var pubSummary = await pubResp.Content.ReadFromJsonAsync<IngestionJobSummaryDto>();
        Assert.IsNotNull(pubSummary);

        using (var scope = customFactory.Services.CreateScope())
        {
            var processor = scope.ServiceProvider.GetRequiredService<IIngestionProcessor>();
            Assert.IsTrue(await processor.ProcessJobByIdAsync(pubSummary.Id));
        }

        var pubJob = await client.GetFromJsonAsync<IngestionJobDetailDto>(
            $"/api/ingestion/jobs/{pubSummary.Id}"
        );
        Assert.IsNotNull(pubJob);
        Assert.AreEqual(IngestionJobStatus.Published, pubJob.Status);
        Assert.IsNotNull(pubJob.ResultingRecipeId);

        Assert.HasCount(1, recorder.BroadcastMessages);
        Assert.AreEqual("Recipe Imported", recorder.BroadcastMessages[0].Title);
        Assert.AreEqual($"/recipes/{pubJob.ResultingRecipeId}", recorder.BroadcastMessages[0].Url);

        // 2. ReadyForReview (AutoPublish = false) -> /ingest
        var revResp = await client.PostAsJsonAsync(
            "/api/ingestion/jobs/text",
            new EnqueueRawTextIngestionRequest(
                "Garlic Focaccia Review\n1 cup flour\nBake.",
                AutoPublish: false
            )
        );
        revResp.EnsureSuccessStatusCode();
        var revSummary = await revResp.Content.ReadFromJsonAsync<IngestionJobSummaryDto>();
        Assert.IsNotNull(revSummary);

        using (var scope = customFactory.Services.CreateScope())
        {
            var processor = scope.ServiceProvider.GetRequiredService<IIngestionProcessor>();
            Assert.IsTrue(await processor.ProcessJobByIdAsync(revSummary.Id));
        }

        var revJob = await client.GetFromJsonAsync<IngestionJobDetailDto>(
            $"/api/ingestion/jobs/{revSummary.Id}"
        );
        Assert.IsNotNull(revJob);
        Assert.AreEqual(IngestionJobStatus.ReadyForReview, revJob.Status);
        Assert.HasCount(2, recorder.BroadcastMessages);
        Assert.AreEqual("Recipe Ready for Review", recorder.BroadcastMessages[1].Title);
        Assert.AreEqual("/ingest", recorder.BroadcastMessages[1].Url);

        // 3. Terminal Failed -> /ingest
        var failResp = await client.PostAsJsonAsync(
            "/api/ingestion/jobs/text",
            new EnqueueRawTextIngestionRequest("Broken Recipe\nbad", AutoPublish: false)
        );
        failResp.EnsureSuccessStatusCode();
        var failSummary = await failResp.Content.ReadFromJsonAsync<IngestionJobSummaryDto>();
        Assert.IsNotNull(failSummary);

        using (var scope = customFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var jobRow = await db.IngestionJobs.FirstAsync(j => j.Id == failSummary.Id);
            jobRow.AttemptCount = 10;
            await db.SaveChangesAsync();

            fakePipeline.ShouldThrow = true;
            var processor = scope.ServiceProvider.GetRequiredService<IIngestionProcessor>();
            Assert.IsFalse(await processor.ProcessJobByIdAsync(failSummary.Id));
        }

        var failJob = await client.GetFromJsonAsync<IngestionJobDetailDto>(
            $"/api/ingestion/jobs/{failSummary.Id}"
        );
        Assert.IsNotNull(failJob);
        Assert.AreEqual(IngestionJobStatus.Failed, failJob.Status);
        Assert.HasCount(3, recorder.BroadcastMessages);
        Assert.AreEqual("Recipe Import Failed", recorder.BroadcastMessages[2].Title);
        Assert.AreEqual("/ingest", recorder.BroadcastMessages[2].Url);
        StringAssert.Contains(recorder.BroadcastMessages[2].Body, "Simulated extraction boom");
    }

    [TestMethod]
    public async Task IngestionProcessor_WhenPushServiceThrows_CompletesJobAndDeliversToMockWebPushEndToEnd()
    {
        var fakePipeline = new FakeRecipePipeline("Sourdough Loaf");
        var throwingRecorder = new RecordingPushNotificationService { ThrowOnBroadcast = true };

        await using var throwingFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Llm:TextModel", "test-model");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IIngestionRecipePipeline>();
                services.AddSingleton<IIngestionRecipePipeline>(fakePipeline);
                services.RemoveAll<IPushNotificationService>();
                services.AddSingleton<IPushNotificationService>(throwingRecorder);
            });
        });

        using var client = throwingFactory.CreateClient();
        await RegisterAndAuthorizeAsync(client, "ingestnonfatal@example.com", "ingestnf");

        var resp = await client.PostAsJsonAsync(
            "/api/ingestion/jobs/text",
            new EnqueueRawTextIngestionRequest("Sourdough\n1 cup flour\nBake.", AutoPublish: true)
        );
        resp.EnsureSuccessStatusCode();
        var queued = await resp.Content.ReadFromJsonAsync<IngestionJobSummaryDto>();
        Assert.IsNotNull(queued);

        using (var scope = throwingFactory.Services.CreateScope())
        {
            var processor = scope.ServiceProvider.GetRequiredService<IIngestionProcessor>();
            Assert.IsTrue(await processor.ProcessJobByIdAsync(queued.Id));
        }

        var job = await client.GetFromJsonAsync<IngestionJobDetailDto>(
            $"/api/ingestion/jobs/{queued.Id}"
        );
        Assert.IsNotNull(job);
        Assert.AreEqual(IngestionJobStatus.Published, job.Status);
        Assert.HasCount(1, throwingRecorder.BroadcastMessages);

        // Also verify real PushNotificationService end-to-end delivery from IngestionProcessor
        await using var e2eFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Llm:TextModel", "test-model");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IIngestionRecipePipeline>();
                services.AddSingleton<IIngestionRecipePipeline>(fakePipeline);
            });
        });

        using var e2eClient = e2eFactory.CreateClient();
        await RegisterAndAuthorizeAsync(e2eClient, "ingeste2epush@example.com", "ingeste2e");
        var (p256dh, auth) = GenerateSubscriberKeys();
        var subResp = await e2eClient.PostAsJsonAsync(
            "/api/push/subscriptions",
            new RegisterPushSubscriptionRequest(
                "https://push.example.com/localroast-kitchen-tablet",
                p256dh,
                auth,
                "Kitchen Tablet"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, subResp.StatusCode);

        var e2eJobResp = await e2eClient.PostAsJsonAsync(
            "/api/ingestion/jobs/text",
            new EnqueueRawTextIngestionRequest("Sourdough\n1 cup flour\nBake.", AutoPublish: true)
        );
        e2eJobResp.EnsureSuccessStatusCode();
        var e2eQueued = await e2eJobResp.Content.ReadFromJsonAsync<IngestionJobSummaryDto>();
        Assert.IsNotNull(e2eQueued);

        using (var scope = e2eFactory.Services.CreateScope())
        {
            var processor = scope.ServiceProvider.GetRequiredService<IIngestionProcessor>();
            Assert.IsTrue(await processor.ProcessJobByIdAsync(e2eQueued.Id));
        }

        var subs = await e2eClient.GetFromJsonAsync<List<PushSubscriptionDto>>(
            "/api/push/subscriptions"
        );
        Assert.IsNotNull(subs);
        Assert.HasCount(1, subs);
        Assert.IsNotNull(subs[0].LastDeliveredAt);
        StringAssert.Contains(subs[0].LastDeliveryStatus ?? "", "201");
    }

    private static (string P256dh, string Auth) GenerateSubscriberKeys()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = ecdh.ExportParameters(false);
        var pub = new byte[65];
        pub[0] = 0x04;
        Buffer.BlockCopy(p.Q.X!, 0, pub, 33 - p.Q.X!.Length, p.Q.X!.Length);
        Buffer.BlockCopy(p.Q.Y!, 0, pub, 65 - p.Q.Y!.Length, p.Q.Y!.Length);
        return (
            WebPushCrypto.Base64UrlEncode(pub),
            WebPushCrypto.Base64UrlEncode(RandomNumberGenerator.GetBytes(16))
        );
    }

    private static async Task RegisterAndAuthorizeAsync(
        HttpClient client,
        string email,
        string username
    )
    {
        var resp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, "Password123!")
        );
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
    }
}
