using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using App.Core.Push;
using App.Infrastructure.Push;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class PushNotificationsE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task NotificationsTab_DisplaysRegisteredDevices_SendsTestPush_AndDeletesDevice()
    {
        await RegisterAndLoginAsync();
        var token = await GetAccessTokenAsync();

        // First verify the empty state renders without a stuck loading spinner when 0 devices exist.
        await Page.Locator("button.user-profile-btn").ClickAsync();
        var notificationsMenuItem = Page.GetByTestId("notifications-menu-item");
        await Expect(notificationsMenuItem).ToBeVisibleAsync();
        await notificationsMenuItem.ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();

        var pushPanel = accountDialog.Locator("app-push-notifications-panel");
        await Expect(pushPanel).ToBeVisibleAsync();
        await Expect(pushPanel).ToContainTextAsync("No push notification devices registered yet");
        await Expect(pushPanel.Locator(".inventory-header mat-spinner")).ToHaveCountAsync(0);

        await accountDialog.Locator("button[aria-label='Close account settings']").ClickAsync();
        await Expect(accountDialog).ToHaveCountAsync(0);

        var (p256dh, auth) = GenerateSubscriberKeys();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var regResp = await httpClient.PostAsJsonAsync(
            "/api/push/subscriptions",
            new RegisterPushSubscriptionRequest(
                "https://push.example.com/e2e-device",
                p256dh,
                auth,
                "E2E Test Device",
                "Playwright/Chromium"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, regResp.StatusCode);

        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Expect(notificationsMenuItem).ToBeVisibleAsync();
        await notificationsMenuItem.ClickAsync();

        await Expect(accountDialog).ToBeVisibleAsync();
        await Expect(pushPanel).ToBeVisibleAsync();

        var deviceRow = pushPanel.GetByTestId("push-device-row").First;
        await Expect(deviceRow).ToBeVisibleAsync();
        await Expect(deviceRow).ToContainTextAsync("E2E Test Device");

        await deviceRow.GetByTestId("test-device-push-btn").ClickAsync();
        await Expect(
                Page.Locator("mat-snack-bar-container")
                    .Filter(new() { HasText = "Sent test push to 1 device" })
            )
            .ToBeVisibleAsync();
        await Expect(deviceRow).ToContainTextAsync("Simulated 201 Created");

        await deviceRow.GetByTestId("delete-device-push-btn").ClickAsync();
        await Expect(pushPanel.GetByTestId("push-device-row")).ToHaveCountAsync(0);
        await Expect(pushPanel).ToContainTextAsync("No push notification devices registered yet");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task NotificationsTab_360pxMobileViewport_RendersWithoutHorizontalOverflow()
    {
        await RegisterAndLoginAsync();
        var token = await GetAccessTokenAsync();

        var (p256dh, auth) = GenerateSubscriberKeys();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var regResp = await httpClient.PostAsJsonAsync(
            "/api/push/subscriptions",
            new RegisterPushSubscriptionRequest(
                "https://push.example.com/mobile-e2e",
                p256dh,
                auth,
                "Mobile Browser",
                "Playwright/Mobile"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, regResp.StatusCode);

        await Page.SetViewportSizeAsync(360, 640);
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.GetByTestId("notifications-menu-item").ClickAsync();

        var pushPanel = Page.Locator("app-account-settings-dialog app-push-notifications-panel");
        await Expect(pushPanel).ToBeVisibleAsync();
        await Expect(pushPanel.GetByTestId("push-device-row").First)
            .ToContainTextAsync("Mobile Browser");

        var docOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(docOverflow, "Document overflowed horizontally at 360px viewport.");

        var panelOverflow = await pushPanel.EvaluateAsync<bool>(
            "el => el.scrollWidth > el.clientWidth + 1"
        );
        Assert.IsFalse(panelOverflow, "Push notifications panel overflowed horizontally at 360px.");
    }

    private async Task<string> GetAccessTokenAsync()
    {
        var token = await Page.EvaluateAsync<string?>(
            """
            () => {
                for (let i = 0; i < window.localStorage.length; i++) {
                    const k = window.localStorage.key(i);
                    if (k && k.endsWith('-token')) return window.localStorage.getItem(k);
                }
                return null;
            }
            """
        );
        Assert.IsFalse(string.IsNullOrWhiteSpace(token), "Expected auth JWT in localStorage.");
        return token!;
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
}
