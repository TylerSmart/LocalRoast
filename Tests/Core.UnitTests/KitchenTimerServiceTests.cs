using App.Core.Push;
using App.Core.Timers;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class KitchenTimerServiceTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = initialUtc;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class FakePushNotificationService : IPushNotificationService
    {
        public List<PushNotificationMessage> SentBroadcasts { get; } = [];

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
        ) => throw new NotImplementedException();

        public Task<PushSubscriptionDto?> UpdateSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            UpdatePushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<bool> UnsubscribeByEndpointAsync(
            Guid userId,
            string endpoint,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(true);

        public Task<bool> DeleteSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(true);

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
            SentBroadcasts.Add(message);
            return Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));
        }
    }

    private sealed class FakeTimerNotifier : IKitchenTimerRealtimeNotifier
    {
        public List<KitchenTimersChangedEventDto> Events { get; } = [];

        public Task NotifyTimersChangedAsync(
            KitchenTimersChangedEventDto payload,
            CancellationToken cancellationToken = default
        )
        {
            Events.Add(payload);
            return Task.CompletedTask;
        }
    }

    private AppDbContext _dbContext = null!;
    private MutableTimeProvider _timeProvider = null!;
    private FakePushNotificationService _pushService = null!;
    private FakeTimerNotifier _notifier = null!;
    private KitchenTimerService _service = null!;
    private Guid _userId;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _dbContext = new AppDbContext(options);
        _timeProvider = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero)
        );
        _pushService = new FakePushNotificationService();
        _notifier = new FakeTimerNotifier();
        _userId = Guid.NewGuid();

        _dbContext.Users.Add(
            new User
            {
                Id = _userId,
                Email = "timer@example.com",
                NormalizedEmail = "TIMER@EXAMPLE.COM",
                Username = "Chef",
                NormalizedUsername = "CHEF",
                PasswordHash = "hash",
            }
        );
        _dbContext.PushSubscriptions.Add(
            new PushSubscription
            {
                Id = Guid.NewGuid(),
                UserId = _userId,
                Endpoint = "https://push.example/1",
                EndpointHash = "hash1",
                P256dh = "p256",
                Auth = "auth",
                DeviceName = "Phone",
                IsEnabled = true,
            }
        );
        _dbContext.SaveChanges();

        _service = new KitchenTimerService(_dbContext, _timeProvider, _notifier, _pushService);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    [TestMethod]
    public async Task Upsert_PauseResume_Delete_AndClearCompleted_WorksEndToEnd()
    {
        var id = Guid.NewGuid();
        var endsAt = _timeProvider.UtcNow.AddMinutes(10);

        var created = await _service.UpsertTimerAsync(
            _userId,
            new UpsertKitchenTimerRequest(
                id,
                null,
                "Roast Chicken",
                2,
                "Baste Chicken",
                600,
                endsAt,
                null,
                false,
                null
            )
        );

        Assert.AreEqual(id, created.Id);
        Assert.AreEqual("Baste Chicken", created.Label);
        Assert.IsFalse(created.IsPaused);
        Assert.AreEqual(1, _notifier.Events.Count);

        var paused = await _service.UpsertTimerAsync(
            _userId,
            new UpsertKitchenTimerRequest(
                id,
                null,
                "Roast Chicken",
                2,
                "Baste Chicken",
                600,
                null,
                420,
                true,
                null
            )
        );
        Assert.IsTrue(paused.IsPaused);
        Assert.AreEqual(420, paused.PausedRemainingSeconds);

        // Add second expired timer
        await _service.UpsertTimerAsync(
            _userId,
            new UpsertKitchenTimerRequest(
                null,
                null,
                "Pasta",
                1,
                "Boil Pasta",
                300,
                _timeProvider.UtcNow.AddSeconds(-5),
                null,
                false,
                null
            )
        );

        var cleared = await _service.ClearCompletedAsync();
        Assert.AreEqual(1, cleared);

        var remaining = await _service.GetActiveTimersAsync();
        Assert.AreEqual(1, remaining.Count);
        Assert.AreEqual(id, remaining[0].Id);

        Assert.IsTrue(await _service.DeleteTimerAsync(id));
        Assert.IsFalse(await _service.DeleteTimerAsync(id));
    }

    [TestMethod]
    public async Task ProcessDueTimerPushNotifications_DispatchesOnceAndResetsWhenBumped()
    {
        var dueId = Guid.NewGuid();
        var futureId = Guid.NewGuid();
        var pausedId = Guid.NewGuid();

        await _service.UpsertTimerAsync(
            _userId,
            new UpsertKitchenTimerRequest(
                dueId,
                null,
                "Pizza Dough",
                1,
                "Rise Dough",
                600,
                _timeProvider.UtcNow.AddMinutes(-1),
                null,
                false,
                null
            )
        );
        await _service.UpsertTimerAsync(
            _userId,
            new UpsertKitchenTimerRequest(
                futureId,
                null,
                "Sauce",
                2,
                "Simmer Sauce",
                600,
                _timeProvider.UtcNow.AddMinutes(5),
                null,
                false,
                null
            )
        );
        await _service.UpsertTimerAsync(
            _userId,
            new UpsertKitchenTimerRequest(
                pausedId,
                null,
                "Paused Soup",
                1,
                "Paused",
                600,
                null,
                300,
                true,
                null
            )
        );

        var firstCount = await _service.ProcessDueTimerPushNotificationsAsync();
        Assert.AreEqual(1, firstCount);
        Assert.AreEqual(1, _pushService.SentBroadcasts.Count);
        Assert.AreEqual(PushNotificationUrgency.High, _pushService.SentBroadcasts[0].Urgency);
        StringAssert.Contains(_pushService.SentBroadcasts[0].Title, "Rise Dough");

        // Second pass does not re-dispatch already notified timer
        var secondCount = await _service.ProcessDueTimerPushNotificationsAsync();
        Assert.AreEqual(0, secondCount);
        Assert.AreEqual(1, _pushService.SentBroadcasts.Count);

        // Bumping the completed timer into the future clears PushDispatchedAtUtc so it fires again once due
        await _service.UpsertTimerAsync(
            _userId,
            new UpsertKitchenTimerRequest(
                dueId,
                null,
                "Pizza Dough",
                1,
                "Rise Dough",
                600,
                _timeProvider.UtcNow.AddMinutes(2),
                null,
                false,
                null
            )
        );

        _timeProvider.UtcNow = _timeProvider.UtcNow.AddMinutes(3);
        var thirdCount = await _service.ProcessDueTimerPushNotificationsAsync();
        Assert.AreEqual(1, thirdCount);
        Assert.AreEqual(2, _pushService.SentBroadcasts.Count);
    }
}
