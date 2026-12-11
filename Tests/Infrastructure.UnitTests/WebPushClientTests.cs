using System.Net;
using System.Security.Cryptography;
using System.Text;
using App.Core.Push;
using App.Infrastructure.Push;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Infrastructure.UnitTests;

[TestClass]
public sealed class WebPushClientTests
{
    private sealed class CapturingHttpHandler(
        HttpStatusCode statusCode = HttpStatusCode.Created,
        string? responseBody = null,
        string mediaType = "application/json"
    ) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public byte[]? LastBody { get; private set; }
        public bool HadInternalMarker { get; private set; }
        public bool HadSuppressTraceParentMarker { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            LastRequest = request;
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            HadInternalMarker =
                request.Options.TryGetValue(
                    new HttpRequestOptionsKey<bool>("Lenser.SdkInternalRequest"),
                    out var val
                ) && val;
            HadSuppressTraceParentMarker =
                request.Options.TryGetValue(
                    new HttpRequestOptionsKey<bool>("Lenser.SuppressTraceParent"),
                    out var suppressVal
                ) && suppressVal;

            var response = new HttpResponseMessage(statusCode);
            if (responseBody is not null)
            {
                response.Content = new StringContent(responseBody, Encoding.UTF8, mediaType);
            }
            return response;
        }
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, formatter(state, exception)));
    }

    private static (string P256dh, string Auth) GenerateSubscriberKeys()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = ecdh.ExportParameters(false);
        var pub = new byte[65];
        pub[0] = 0x04;
        Buffer.BlockCopy(p.Q.X!, 0, pub, 33 - p.Q.X!.Length, p.Q.X!.Length);
        Buffer.BlockCopy(p.Q.Y!, 0, pub, 65 - p.Q.Y!.Length, p.Q.Y!.Length);

        var auth = RandomNumberGenerator.GetBytes(16);
        return (WebPushCrypto.Base64UrlEncode(pub), WebPushCrypto.Base64UrlEncode(auth));
    }

    [TestMethod]
    public async Task SendAsync_HandlesSimulatedEndpointsDeterministically()
    {
        using var http = new HttpClient();
        var client = new WebPushClient(http);
        var (vapidPub, vapidPriv) = client.GenerateVapidKeyPair();
        var (p256dh, auth) = GenerateSubscriberKeys();

        var okOutcome = await client.SendAsync(
            new WebPushSendRequest(
                "https://push.example.com/sub/123",
                p256dh,
                auth,
                """{"notification":{"title":"Hi"}}""",
                vapidPub,
                vapidPriv,
                "mailto:test@example.com"
            )
        );
        Assert.IsTrue(okOutcome.Success);
        Assert.IsFalse(okOutcome.IsSubscriptionExpired);
        Assert.AreEqual(201, okOutcome.StatusCode);
        StringAssert.Contains(okOutcome.ResponseSummary, "Simulated 201 Created");

        var expiredOutcome = await client.SendAsync(
            new WebPushSendRequest(
                "https://push.example.com/410",
                p256dh,
                auth,
                """{"notification":{"title":"Hi"}}""",
                vapidPub,
                vapidPriv,
                "mailto:test@example.com"
            )
        );
        Assert.IsFalse(expiredOutcome.Success);
        Assert.IsTrue(expiredOutcome.IsSubscriptionExpired);
        Assert.AreEqual(410, expiredOutcome.StatusCode);

        var failOutcome = await client.SendAsync(
            new WebPushSendRequest(
                "https://push.example.com/500",
                p256dh,
                auth,
                """{"notification":{"title":"Hi"}}""",
                vapidPub,
                vapidPriv,
                "mailto:test@example.com"
            )
        );
        Assert.IsFalse(failOutcome.Success);
        Assert.IsFalse(failOutcome.IsSubscriptionExpired);
        Assert.AreEqual(500, failOutcome.StatusCode);
    }

    [TestMethod]
    public async Task SendAsync_RejectsHttpAndLocalhostPrivateAddressesForSsrf()
    {
        using var handler = new CapturingHttpHandler();
        using var http = new HttpClient(handler);
        var client = new WebPushClient(http);
        var (vapidPub, vapidPriv) = client.GenerateVapidKeyPair();
        var (p256dh, auth) = GenerateSubscriberKeys();

        foreach (
            var blocked in new[]
            {
                "http://push.test/sub/1",
                "https://localhost/sub/1",
                "https://127.0.0.1/sub/1",
                "https://192.168.1.50/sub/1",
            }
        )
        {
            var outcome = await client.SendAsync(
                new WebPushSendRequest(
                    blocked,
                    p256dh,
                    auth,
                    """{"notification":{"title":"Blocked"}}""",
                    vapidPub,
                    vapidPriv,
                    "mailto:test@example.com"
                )
            );
            Assert.IsFalse(outcome.Success, $"Expected {blocked} to be rejected.");
            Assert.IsNull(handler.LastRequest, $"Expected no HTTP call to be made for {blocked}.");
        }
    }

    [TestMethod]
    public async Task SendAsync_RealPushEndpoint_SetsAes128GcmVapidAndAntiRecursionHeaders()
    {
        using var handler = new CapturingHttpHandler(HttpStatusCode.Created);
        using var http = new HttpClient(handler);
        var client = new WebPushClient(http);
        var (vapidPub, vapidPriv) = client.GenerateVapidKeyPair();
        var (p256dh, auth) = GenerateSubscriberKeys();

        var outcome = await client.SendAsync(
            new WebPushSendRequest(
                "https://push-gateway.test/wpush/v2/sub-1",
                p256dh,
                auth,
                """{"notification":{"title":"Alert","body":"Server ready"}}""",
                vapidPub,
                vapidPriv,
                "mailto:ops@example.com",
                PushNotificationUrgency.High,
                TtlSeconds: 3600,
                Topic: "alarm-1"
            )
        );

        Assert.IsTrue(outcome.Success);
        Assert.IsNotNull(handler.LastRequest);
        Assert.IsTrue(handler.HadSuppressTraceParentMarker);
        Assert.IsFalse(handler.HadInternalMarker);
        Assert.AreEqual(HttpVersion.Version20, handler.LastRequest.Version);
        Assert.AreEqual(
            "application/octet-stream",
            handler.LastRequest.Content?.Headers.ContentType?.MediaType
        );
        Assert.IsTrue(handler.LastRequest.Content?.Headers.ContentEncoding.Contains("aes128gcm"));
        Assert.AreEqual("3600", handler.LastRequest.Headers.GetValues("TTL").Single());
        Assert.AreEqual("high", handler.LastRequest.Headers.GetValues("Urgency").Single());
        Assert.AreEqual("alarm-1", handler.LastRequest.Headers.GetValues("Topic").Single());
        StringAssert.StartsWith(
            handler.LastRequest.Headers.GetValues("Authorization").Single(),
            "vapid t="
        );
        Assert.IsNotNull(handler.LastBody);
        Assert.IsGreaterThan(86 + 16, handler.LastBody.Length);
    }

    [TestMethod]
    public async Task SendAsync_WhenEndpointReturns410Gone_MarksSubscriptionExpired()
    {
        using var handler = new CapturingHttpHandler(HttpStatusCode.Gone);
        using var http = new HttpClient(handler);
        var client = new WebPushClient(http);
        var (vapidPub, vapidPriv) = client.GenerateVapidKeyPair();
        var (p256dh, auth) = GenerateSubscriberKeys();

        var outcome = await client.SendAsync(
            new WebPushSendRequest(
                "https://push-gateway.test/wpush/v2/sub-gone",
                p256dh,
                auth,
                """{"notification":{"title":"Gone"}}""",
                vapidPub,
                vapidPriv,
                "mailto:ops@example.com"
            )
        );

        Assert.IsFalse(outcome.Success);
        Assert.IsTrue(outcome.IsSubscriptionExpired);
        Assert.AreEqual(410, outcome.StatusCode);
    }

    [TestMethod]
    public async Task SendAsync_AppleEndpoint_NormalizesNonBase64AlignedTopic_ExtractsReason_AndLogsWarning()
    {
        using var handler = new CapturingHttpHandler(
            HttpStatusCode.BadRequest,
            """{"reason":"BadWebPushTopic"}"""
        );
        using var http = new HttpClient(handler);
        var logger = new ListLogger<WebPushClient>();
        var client = new WebPushClient(http, logger);
        var (vapidPub, vapidPriv) = client.GenerateVapidKeyPair();
        var (p256dh, auth) = GenerateSubscriberKeys();

        var outcome = await client.SendAsync(
            new WebPushSendRequest(
                "https://web.push.apple.com/QsecretDeviceToken123456",
                p256dh,
                auth,
                """{"notification":{"title":"Test"}}""",
                vapidPub,
                vapidPriv,
                "mailto:ops@example.com",
                PushNotificationUrgency.Normal,
                TtlSeconds: 3600,
                Topic: "push-test"
            )
        );

        Assert.IsFalse(outcome.Success);
        Assert.AreEqual(400, outcome.StatusCode);
        Assert.AreEqual("HTTP 400 Bad Request: BadWebPushTopic", outcome.ResponseSummary);

        Assert.IsNotNull(handler.LastRequest);
        var sentTopic = handler.LastRequest.Headers.GetValues("Topic").Single();
        Assert.AreEqual(0, sentTopic.Length % 4);
        Assert.AreNotEqual("push-test", sentTopic);

        Assert.IsTrue(
            logger.Entries.Any(e =>
                e.Level == LogLevel.Warning
                && e.Message.Contains("web.push.apple.com", StringComparison.Ordinal)
                && e.Message.Contains("BadWebPushTopic", StringComparison.Ordinal)
                && !e.Message.Contains("QsecretDeviceToken123456", StringComparison.Ordinal)
            )
        );
    }

    [TestMethod]
    public async Task SendAsync_FcmEndpoint_ClampsVeryLowUrgencyToLow()
    {
        using var handler = new CapturingHttpHandler(HttpStatusCode.Created);
        using var http = new HttpClient(handler);
        var client = new WebPushClient(http);
        var (vapidPub, vapidPriv) = client.GenerateVapidKeyPair();
        var (p256dh, auth) = GenerateSubscriberKeys();

        var outcome = await client.SendAsync(
            new WebPushSendRequest(
                "https://fcm.googleapis.com/fcm/send/token-123",
                p256dh,
                auth,
                """{"notification":{"title":"LowPriority"}}""",
                vapidPub,
                vapidPriv,
                "mailto:ops@example.com",
                PushNotificationUrgency.VeryLow
            )
        );

        Assert.IsTrue(outcome.Success);
        Assert.IsNotNull(handler.LastRequest);
        Assert.AreEqual("low", handler.LastRequest.Headers.GetValues("Urgency").Single());
    }
}
