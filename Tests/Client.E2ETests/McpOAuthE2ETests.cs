using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using ModelContextProtocol.Client;

namespace App.Client.E2ETests;

[TestClass]
public sealed class McpOAuthE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task WebPortalOAuth21Flow_CreateClientConsentPkceExchangeAndRevoke()
    {
        var username = $"oauth_{Guid.NewGuid():N}"[..14];
        var email = $"{username}@example.com";
        const string password = "OAuthSecret123!";
        await RegisterAndLoginAsync(username, email, password);

        // 1. Open MCP & API Tokens dialog and switch to Web OAuth Clients mode
        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "MCP & API Tokens" })
            .ClickAsync();

        var dialog = Page.Locator("app-account-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        await dialog.Locator("[data-testid='mcp-mode-oauth']").ClickAsync();
        await Expect(dialog.Locator(".oauth-setup-card")).ToBeVisibleAsync();

        // 2. Create a new OAuth Client for Google Gemini Web
        await dialog.Locator("input[formcontrolname='name']").FillAsync("Google Gemini Web");
        await dialog.Locator("button.create-oauth-client-btn").ClickAsync();

        var clientIdLocator = dialog.Locator(".oauth-client-id-value");
        var clientSecretLocator = dialog.Locator(".oauth-client-secret-value");
        await Expect(clientIdLocator).ToBeVisibleAsync();
        await Expect(clientSecretLocator).ToBeVisibleAsync();

        var clientId = (await clientIdLocator.InnerTextAsync()).Trim();
        var clientSecret = (await clientSecretLocator.InnerTextAsync()).Trim();
        Assert.StartsWith("mcpc_", clientId, StringComparison.Ordinal);
        Assert.StartsWith("mcps_", clientSecret, StringComparison.Ordinal);

        await dialog.Locator("button[aria-label='Close account settings']").ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);

        // 3. Simulate an unauthenticated web portal navigating to /oauth/authorize on a 360px mobile viewport
        const string redirectUri = "https://vertexaisearch.cloud.google.com/oauth-redirect";
        const string state = "gemini_e2e_state";
        const string codeVerifier = "e2e_pkce_code_verifier_string_longer_than_43_chars_123456";
        var codeChallenge = ComputeS256Challenge(codeVerifier);

        var authorizeUrl =
            $"{ServerUrl}/oauth/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope=mcp:tools&state={Uri.EscapeDataString(state)}&code_challenge={Uri.EscapeDataString(codeChallenge)}&code_challenge_method=S256";

        var (_, consentPage) = await CreateIsolatedPageAsync("gemini-oauth-consent");
        await consentPage.SetViewportSizeAsync(360, 720);

        await consentPage.GotoAsync(authorizeUrl);
        await Expect(consentPage)
            .ToHaveURLAsync(new Regex(".*/login\\?returnUrl=.*"), new() { Timeout = 15000 });

        var loginForm = consentPage.Locator("form[aria-label='Sign in form']");
        await loginForm.Locator("input[formcontrolname='email']").FillAsync(email);
        await loginForm.Locator("input[formcontrolname='password']").FillAsync(password);
        await loginForm.Locator("button[type='submit']").ClickAsync();

        await Expect(consentPage)
            .ToHaveURLAsync(new Regex(".*/oauth/authorize\\?.*"), new() { Timeout = 15000 });
        await Expect(consentPage.Locator("[data-testid='oauth-client-name']"))
            .ToContainTextAsync("Google Gemini Web");
        await Expect(consentPage.Locator("[data-testid='oauth-redirect-host']"))
            .ToContainTextAsync("vertexaisearch.cloud.google.com");

        // Verify no horizontal overflow on 360px mobile viewport
        var hasOverflow = await consentPage.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > document.documentElement.clientWidth"
        );
        Assert.IsFalse(hasOverflow, "OAuth consent page overflowed horizontally at 360px width.");

        // 4. Intercept Google Gemini redirect URI and approve consent
        string? capturedCallbackUrl = null;
        await consentPage.RouteAsync(
            "https://vertexaisearch.cloud.google.com/oauth-redirect**",
            async route =>
            {
                capturedCallbackUrl = route.Request.Url;
                await route.FulfillAsync(
                    new RouteFulfillOptions
                    {
                        Status = 200,
                        ContentType = "text/html",
                        Body = "<html><body><h1>Linked</h1></body></html>",
                    }
                );
            }
        );

        await consentPage.Locator("[data-testid='oauth-approve-btn']").ClickAsync();
        await consentPage.WaitForURLAsync(
            new Regex("^https://vertexaisearch\\.cloud\\.google\\.com/oauth-redirect.*"),
            new() { Timeout = 15000 }
        );

        Assert.IsNotNull(capturedCallbackUrl);
        var code = ExtractQueryParam(capturedCallbackUrl, "code");
        Assert.AreEqual(state, ExtractQueryParam(capturedCallbackUrl, "state"));
        Assert.StartsWith("mcpoc_", code, StringComparison.Ordinal);

        // 5. Exchange authorization code + PKCE verifier at /api/oauth/token
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var tokenResp = await httpClient.PostAsync(
            "/api/oauth/token",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                    ["code"] = code,
                    ["redirect_uri"] = redirectUri,
                    ["code_verifier"] = codeVerifier,
                }
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, tokenResp.StatusCode);

        using var tokenDoc = JsonDocument.Parse(await tokenResp.Content.ReadAsStringAsync());
        var accessToken = tokenDoc.RootElement.GetProperty("access_token").GetString()!;
        var refreshToken = tokenDoc.RootElement.GetProperty("refresh_token").GetString()!;
        Assert.StartsWith("mcpoa_", accessToken, StringComparison.Ordinal);
        Assert.StartsWith("mcpor_", refreshToken, StringComparison.Ordinal);

        // 6. Connect Streamable HTTP MCP client and list tools
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(new Uri(ServerUrl), "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {accessToken}",
                },
            },
            httpClient: httpClient,
            ownsHttpClient: false
        );

        await using (var mcpClient = await McpClient.CreateAsync(transport))
        {
            var tools = await mcpClient.ListToolsAsync();
            Assert.IsNotEmpty(tools);
        }

        // 7. Refresh access token
        var refreshResp = await httpClient.PostAsync(
            "/api/oauth/token",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                    ["refresh_token"] = refreshToken,
                }
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, refreshResp.StatusCode);
        using var refreshDoc = JsonDocument.Parse(await refreshResp.Content.ReadAsStringAsync());
        var refreshedAccessToken = refreshDoc.RootElement.GetProperty("access_token").GetString()!;

        // 8. Re-open OAuth Clients UI, verify Last used updated, then revoke client
        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "MCP & API Tokens" })
            .ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await dialog.Locator("[data-testid='mcp-mode-oauth']").ClickAsync();

        var clientRow = dialog.Locator(
            ".oauth-client-item",
            new() { HasText = "Google Gemini Web" }
        );
        await Expect(clientRow).ToBeVisibleAsync();
        await Expect(clientRow).Not.ToContainTextAsync("Never used");

        await clientRow.Locator("button.revoke-btn").ClickAsync();
        await Expect(clientRow.Locator(".badge-revoked")).ToBeVisibleAsync();

        // 9. Verify revoked client immediately blocks /api/mcp access
        var revokedMcpReq = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        revokedMcpReq.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            refreshedAccessToken
        );
        var revokedMcpResp = await httpClient.SendAsync(revokedMcpReq);
        Assert.AreEqual(HttpStatusCode.Unauthorized, revokedMcpResp.StatusCode);
    }

    private static string ComputeS256Challenge(string verifier)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Convert.ToBase64String(hash).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    private static string ExtractQueryParam(string url, string paramName)
    {
        var query = new Uri(url).Query.TrimStart('?');
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx > 0 && pair[..idx] == paramName)
            {
                return Uri.UnescapeDataString(pair[(idx + 1)..]);
            }
        }

        throw new AssertFailedException($"Query param '{paramName}' not found in '{url}'.");
    }
}
