using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using App.Core.Authentication;
using App.Core.Push;
using App.Infrastructure.Push;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class PushNotificationsIntegrationTests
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

    [TestMethod]
    public async Task PushEndpoints_RequireAuthentication()
    {
        var configResp = await _client.GetAsync("/api/push/config");
        Assert.AreEqual(HttpStatusCode.Unauthorized, configResp.StatusCode);

        var subsResp = await _client.GetAsync("/api/push/subscriptions");
        Assert.AreEqual(HttpStatusCode.Unauthorized, subsResp.StatusCode);
    }

    [TestMethod]
    public async Task Config_Subscribe_Update_Test_ExpiredCleanup_AndOwnershipIsolation_WorkEndToEnd()
    {
        await RegisterAndAuthorizeAsync(_client, "push1@example.com", "pushuser1");

        // 1. Config auto-generates and persists a stable VAPID public key
        var cfg1 = await _client.GetFromJsonAsync<PushConfigDto>("/api/push/config");
        var cfg2 = await _client.GetFromJsonAsync<PushConfigDto>("/api/push/config");
        Assert.IsNotNull(cfg1);
        Assert.IsNotNull(cfg2);
        Assert.IsTrue(cfg1.Enabled);
        Assert.IsFalse(string.IsNullOrWhiteSpace(cfg1.PublicKey));
        Assert.AreEqual(cfg1.PublicKey, cfg2.PublicKey);

        // 2. Reject invalid subscription key
        var invalidResp = await _client.PostAsJsonAsync(
            "/api/push/subscriptions",
            new RegisterPushSubscriptionRequest("https://push.example.com/1", "bad-key", "bad-auth")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, invalidResp.StatusCode);

        // 3. Register valid simulated subscription
        var (p256dh, auth) = GenerateSubscriberKeys();
        var subResp = await _client.PostAsJsonAsync(
            "/api/push/subscriptions",
            new RegisterPushSubscriptionRequest(
                "https://push.example.com/device-a",
                p256dh,
                auth,
                "Pixel Phone",
                "Mozilla/5.0"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, subResp.StatusCode);
        var sub = await subResp.Content.ReadFromJsonAsync<PushSubscriptionDto>();
        Assert.IsNotNull(sub);
        Assert.AreEqual("Pixel Phone", sub.DeviceName);
        Assert.AreEqual("push.example.com", sub.EndpointHost);
        Assert.IsTrue(sub.IsEnabled);

        // 4. Rename device
        var updateResp = await _client.PutAsJsonAsync(
            $"/api/push/subscriptions/{sub.Id}",
            new UpdatePushSubscriptionRequest("Work Laptop", true)
        );
        Assert.AreEqual(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = await updateResp.Content.ReadFromJsonAsync<PushSubscriptionDto>();
        Assert.IsNotNull(updated);
        Assert.AreEqual("Work Laptop", updated.DeviceName);

        // 5. Send test notification -> Simulated 201 Created updates delivery status
        var testResp = await _client.PostAsync($"/api/push/test?subscriptionId={sub.Id}", null);
        Assert.AreEqual(HttpStatusCode.OK, testResp.StatusCode);
        var dispatch = await testResp.Content.ReadFromJsonAsync<PushDispatchResultDto>();
        Assert.IsNotNull(dispatch);
        Assert.AreEqual(1, dispatch.SubscriptionsTargeted);
        Assert.AreEqual(1, dispatch.SuccessCount);
        Assert.AreEqual(0, dispatch.ExpiredRemovedCount);

        var subsAfterTest = await _client.GetFromJsonAsync<List<PushSubscriptionDto>>(
            "/api/push/subscriptions"
        );
        Assert.IsNotNull(subsAfterTest);
        Assert.HasCount(1, subsAfterTest);
        Assert.IsNotNull(subsAfterTest[0].LastDeliveredAt);
        StringAssert.Contains(subsAfterTest[0].LastDeliveryStatus, "Simulated 201 Created");

        // 6. Cross-user isolation: another user gets 403 Forbidden trying to rename, test, or delete sub
        using var user2Client = _factory.CreateClient();
        await RegisterAndAuthorizeAsync(user2Client, "push2@example.com", "pushuser2");

        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await user2Client.PutAsJsonAsync(
                    $"/api/push/subscriptions/{sub.Id}",
                    new UpdatePushSubscriptionRequest("Hijacked", true)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await user2Client.PostAsync($"/api/push/test?subscriptionId={sub.Id}", null)
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await user2Client.DeleteAsync($"/api/push/subscriptions/{sub.Id}")).StatusCode
        );

        // 7. Register an expired simulated subscription (/410) -> test removes it automatically
        var (p256dh2, auth2) = GenerateSubscriberKeys();
        var expiredSubResp = await _client.PostAsJsonAsync(
            "/api/push/subscriptions",
            new RegisterPushSubscriptionRequest(
                "https://push.example.com/410",
                p256dh2,
                auth2,
                "Old Browser"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, expiredSubResp.StatusCode);
        var expiredSub = await expiredSubResp.Content.ReadFromJsonAsync<PushSubscriptionDto>();
        Assert.IsNotNull(expiredSub);

        var expiredTestResp = await _client.PostAsync(
            $"/api/push/test?subscriptionId={expiredSub.Id}",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, expiredTestResp.StatusCode);
        var expiredDispatch =
            await expiredTestResp.Content.ReadFromJsonAsync<PushDispatchResultDto>();
        Assert.IsNotNull(expiredDispatch);
        Assert.AreEqual(1, expiredDispatch.ExpiredRemovedCount);
        Assert.AreEqual(0, expiredDispatch.SuccessCount);

        var subsAfterCleanup = await _client.GetFromJsonAsync<List<PushSubscriptionDto>>(
            "/api/push/subscriptions"
        );
        Assert.IsNotNull(subsAfterCleanup);
        Assert.HasCount(1, subsAfterCleanup);
        Assert.AreEqual(sub.Id, subsAfterCleanup[0].Id);

        // 8. Unsubscribe by endpoint deletes remaining subscription
        var unsubResp = await _client.PostAsJsonAsync(
            "/api/push/subscriptions/unsubscribe",
            new UnsubscribePushRequest("https://push.example.com/device-a")
        );
        Assert.AreEqual(HttpStatusCode.NoContent, unsubResp.StatusCode);

        var finalSubs = await _client.GetFromJsonAsync<List<PushSubscriptionDto>>(
            "/api/push/subscriptions"
        );
        Assert.IsNotNull(finalSubs);
        Assert.IsEmpty(finalSubs);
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
