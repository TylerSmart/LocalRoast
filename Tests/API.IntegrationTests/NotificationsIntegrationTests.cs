using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Notifications;
using App.Core.Push;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class NotificationsIntegrationTests
{
    [TestMethod]
    public async Task Endpoints_RequireAuthentication()
    {
        using var factory = new AppWebApplicationFactory();
        using var client = factory.CreateClient();

        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications/unread-count")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications/preferences")).StatusCode
        );
    }

    [TestMethod]
    public async Task Feed_ReadActions_Preferences_TimeZone_BroadcastPush_AndTestPush_WorkEndToEnd()
    {
        var pushRecorder = new RecordingPushNotificationService();
        using var baseFactory = new AppWebApplicationFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPushNotificationService>();
                services.AddSingleton<IPushNotificationService>(pushRecorder);
            });
        });

        using var client = factory.CreateClient();
        var user = await RegisterAndAuthorizeAsync(client, "lrnotif1@example.com", "lrnotif1");

        // 1. Test push records in-app General notification without double Web Push
        var testPushResp = await client.PostAsync("/api/push/test", null);
        Assert.AreEqual(HttpStatusCode.OK, testPushResp.StatusCode);

        var afterTestFeed = await client.GetFromJsonAsync<NotificationFeedDto>(
            "/api/notifications"
        );
        Assert.IsNotNull(afterTestFeed);
        Assert.AreEqual(1, afterTestFeed.UnreadCount);
        Assert.AreEqual(NotificationType.General, afterTestFeed.Items[0].Type);
        Assert.IsEmpty(pushRecorder.BroadcastMessages);
        Assert.IsEmpty(pushRecorder.SentToUsers);

        // 2. NotifyAllUsersAsync creates feed item and dispatches broadcast Web Push when eligible
        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var count = await svc.NotifyAllUsersAsync(
                new BroadcastNotificationInput(
                    NotificationType.RecipeImported,
                    "Recipe Imported",
                    "\"Classic Focaccia\" is ready in your cookbook.",
                    ActionUrl: "/recipes/123",
                    DeduplicationKey: "recipe-123"
                )
            );
            Assert.AreEqual(1, count);

            var dup = await svc.NotifyAllUsersAsync(
                new BroadcastNotificationInput(
                    NotificationType.RecipeImported,
                    "Recipe Imported",
                    "\"Classic Focaccia\" is ready in your cookbook.",
                    ActionUrl: "/recipes/123",
                    DeduplicationKey: "recipe-123"
                )
            );
            Assert.AreEqual(0, dup);
        }

        Assert.HasCount(1, pushRecorder.BroadcastMessages);

        // 3. Timezone sync sets unset TimeZoneId once
        var tzResp = await client.PostAsJsonAsync(
            "/api/notifications/timezone",
            new SyncTimeZoneRequest("America/Denver")
        );
        Assert.AreEqual(HttpStatusCode.NoContent, tzResp.StatusCode);

        var tzResp2 = await client.PostAsJsonAsync(
            "/api/notifications/timezone",
            new SyncTimeZoneRequest("Europe/London")
        );
        Assert.AreEqual(HttpStatusCode.NoContent, tzResp2.StatusCode);

        var prefs = await client.GetFromJsonAsync<UserNotificationPreferenceDto>(
            "/api/notifications/preferences"
        );
        Assert.IsNotNull(prefs);
        Assert.AreEqual("America/Denver", prefs.TimeZoneId);

        // 4. Mark read & mark all read
        var feed = await client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications");
        Assert.IsNotNull(feed);
        Assert.AreEqual(2, feed.UnreadCount);

        var markOne = await client.PostAsync($"/api/notifications/{feed.Items[0].Id}/read", null);
        Assert.AreEqual(HttpStatusCode.NoContent, markOne.StatusCode);

        var countAfterOne = await client.GetFromJsonAsync<UnreadCountPayload>(
            "/api/notifications/unread-count"
        );
        Assert.AreEqual(1, countAfterOne?.UnreadCount);

        var markAll = await client.PostAsync("/api/notifications/read-all", null);
        Assert.AreEqual(HttpStatusCode.NoContent, markAll.StatusCode);

        var countAfterAll = await client.GetFromJsonAsync<UnreadCountPayload>(
            "/api/notifications/unread-count"
        );
        Assert.AreEqual(0, countAfterAll?.UnreadCount);

        // 5. Preference toggle suppresses category & quiet hours suppress Web Push bridge
        var currentUtcHour = DateTimeOffset.UtcNow.UtcDateTime.Hour;
        var nextUtcHour = (currentUtcHour + 1) % 24;
        var updatePrefResp = await client.PutAsJsonAsync(
            "/api/notifications/preferences",
            new UpdateNotificationPreferencesRequest(
                NotifyOnGeneral: true,
                NotifyOnRecipeImported: false,
                NotifyOnRecipeReviewNeeded: true,
                NotifyOnRecipeImportFailed: true,
                NotifyOnSystem: true,
                EnableWebPush: true,
                QuietHoursStartUtc: currentUtcHour,
                QuietHoursEndUtc: nextUtcHour,
                TimeZoneId: "America/Denver"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updatePrefResp.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<INotificationService>();

            var suppressedImported = await svc.NotifyAsync(
                new CreateNotificationInput(
                    user.Id,
                    NotificationType.RecipeImported,
                    "Suppressed",
                    "Should not be created"
                )
            );
            Assert.IsFalse(suppressedImported);

            var reviewCreated = await svc.NotifyAsync(
                new CreateNotificationInput(
                    user.Id,
                    NotificationType.RecipeReviewNeeded,
                    "Recipe Ready for Review",
                    "Review draft",
                    ActionUrl: "/ingest"
                )
            );
            Assert.IsTrue(reviewCreated);
        }

        // Feed got review notification while quiet hours suppressed Web Push bridge
        Assert.HasCount(1, pushRecorder.BroadcastMessages);
        Assert.IsEmpty(pushRecorder.SentToUsers);
    }

    private sealed record UnreadCountPayload(int UnreadCount);

    private sealed class RecordingPushNotificationService : IPushNotificationService
    {
        public List<PushNotificationMessage> BroadcastMessages { get; } = [];
        public List<(Guid UserId, PushNotificationMessage Message)> SentToUsers { get; } = [];

        public Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PushConfigDto(true, "test-key"));

        public Task<IReadOnlyList<PushSubscriptionDto>> GetUserSubscriptionsAsync(
            Guid userId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<IReadOnlyList<PushSubscriptionDto>>([]);

        public Task<PushSubscriptionDto> SubscribeAsync(
            Guid userId,
            RegisterPushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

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
        ) => Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));

        public Task<PushDispatchResultDto> SendToUserAsync(
            Guid userId,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            SentToUsers.Add((userId, message));
            return Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));
        }

        public Task<PushDispatchResultDto> SendToUsersAsync(
            IEnumerable<Guid> userIds,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            foreach (var id in userIds)
            {
                SentToUsers.Add((id, message));
            }
            return Task.FromResult(
                new PushDispatchResultDto(SentToUsers.Count, SentToUsers.Count, 0, 0, [])
            );
        }

        public Task<PushDispatchResultDto> SendToAllSubscribedUsersAsync(
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            BroadcastMessages.Add(message);
            return Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));
        }
    }

    private static async Task<AuthResponse> RegisterAndAuthorizeAsync(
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
        return auth;
    }
}
