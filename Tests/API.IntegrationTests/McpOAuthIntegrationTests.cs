using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Core.Authentication;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class McpOAuthIntegrationTests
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
    public async Task DiscoveryAndChallengeHeaders_ReturnExpectedRfc9728AndRfc8414Metadata()
    {
        var unauthResponse = await _client.PostAsync(
            "/api/mcp",
            new StringContent("{}", Encoding.UTF8, "application/json")
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);
        var wwwAuth = string.Join(" ", unauthResponse.Headers.GetValues("WWW-Authenticate"));
        Assert.Contains("resource_metadata=", wwwAuth);
        Assert.DoesNotContain("error=\"invalid_token\"", wwwAuth);

        var badAuthReq = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        badAuthReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid_tok");
        var badAuthResp = await _client.SendAsync(badAuthReq);
        Assert.AreEqual(HttpStatusCode.Unauthorized, badAuthResp.StatusCode);
        var badWwwAuth = string.Join(" ", badAuthResp.Headers.GetValues("WWW-Authenticate"));
        Assert.Contains("resource_metadata=", badWwwAuth);
        Assert.Contains("error=\"invalid_token\"", badWwwAuth);

        foreach (
            var path in new[]
            {
                "/.well-known/oauth-protected-resource",
                "/.well-known/oauth-protected-resource/api/mcp",
            }
        )
        {
            var prmResp = await _client.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.OK, prmResp.StatusCode);
            using var prmDoc = JsonDocument.Parse(await prmResp.Content.ReadAsStringAsync());
            Assert.EndsWith(
                "/api/mcp",
                prmDoc.RootElement.GetProperty("resource").GetString() ?? string.Empty,
                StringComparison.Ordinal
            );
            Assert.IsGreaterThan(
                0,
                prmDoc.RootElement.GetProperty("authorization_servers").GetArrayLength()
            );
        }

        foreach (
            var path in new[]
            {
                "/.well-known/oauth-authorization-server",
                "/.well-known/openid-configuration",
            }
        )
        {
            var asResp = await _client.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.OK, asResp.StatusCode);
            using var asDoc = JsonDocument.Parse(await asResp.Content.ReadAsStringAsync());
            Assert.EndsWith(
                "/oauth/authorize",
                asDoc.RootElement.GetProperty("authorization_endpoint").GetString() ?? string.Empty,
                StringComparison.Ordinal
            );
            Assert.EndsWith(
                "/api/oauth/token",
                asDoc.RootElement.GetProperty("token_endpoint").GetString() ?? string.Empty,
                StringComparison.Ordinal
            );
            Assert.EndsWith(
                "/api/oauth/register",
                asDoc.RootElement.GetProperty("registration_endpoint").GetString() ?? string.Empty,
                StringComparison.Ordinal
            );
        }

        var unknownWellKnown = await _client.GetAsync("/.well-known/nonexistent-probe");
        Assert.AreEqual(HttpStatusCode.NotFound, unknownWellKnown.StatusCode);
    }

    [TestMethod]
    public async Task OAuth21AuthorizationCodePkceHandshake_ConnectsMcpRefreshesAndRevokes()
    {
        await RegisterAndAuthorizeAsync("geminitester@example.com", "geminitester", "Password123!");

        var createClientResp = await _client.PostAsJsonAsync(
            "/api/account/oauth-clients",
            new CreateMcpOAuthClientRequest(
                "Google Gemini Web",
                ["https://vertexaisearch.cloud.google.com/oauth-redirect"]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createClientResp.StatusCode);
        var createdClient =
            await createClientResp.Content.ReadFromJsonAsync<CreatedMcpOAuthClientDto>();
        Assert.IsNotNull(createdClient);

        const string redirectUri = "https://vertexaisearch.cloud.google.com/oauth-redirect";
        const string state = "gemini_state_xyz";
        const string codeVerifier = "integration_test_pkce_verifier_with_more_than_43_chars_12345";
        var codeChallenge = ComputeS256Challenge(codeVerifier);

        var contextResp = await _client.GetAsync(
            $"/api/oauth/authorize/context?client_id={Uri.EscapeDataString(createdClient.Client.ClientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope=mcp:tools&state={Uri.EscapeDataString(state)}&code_challenge={Uri.EscapeDataString(codeChallenge)}&code_challenge_method=S256"
        );
        Assert.AreEqual(HttpStatusCode.OK, contextResp.StatusCode);
        var consentCtx = await contextResp.Content.ReadFromJsonAsync<McpOAuthConsentContextDto>();
        Assert.IsNotNull(consentCtx);
        Assert.AreEqual("Google Gemini Web", consentCtx.ClientName);

        var decisionResp = await _client.PostAsJsonAsync(
            "/api/oauth/authorize/decision",
            new McpOAuthAuthorizeDecisionRequest(
                createdClient.Client.ClientId,
                redirectUri,
                "code",
                "mcp:tools",
                state,
                codeChallenge,
                "S256",
                null,
                Approve: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, decisionResp.StatusCode);
        var decision =
            await decisionResp.Content.ReadFromJsonAsync<McpOAuthAuthorizeDecisionResponse>();
        Assert.IsNotNull(decision);

        var code = ExtractQueryParam(decision.RedirectUrl, "code");
        Assert.AreEqual(state, ExtractQueryParam(decision.RedirectUrl, "state"));

        // Exchange code using Basic authentication (RFC 6749 client_secret_basic)
        var basicAuthBytes = Encoding.UTF8.GetBytes(
            $"{Uri.EscapeDataString(createdClient.Client.ClientId)}:{Uri.EscapeDataString(createdClient.ClientSecret)}"
        );
        var tokenReq = new HttpRequestMessage(HttpMethod.Post, "/api/oauth/token")
        {
            Content = new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["code"] = code,
                    ["redirect_uri"] = redirectUri,
                    ["code_verifier"] = codeVerifier,
                }
            ),
        };
        tokenReq.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(basicAuthBytes)
        );

        var tokenResp = await _client.SendAsync(tokenReq);
        Assert.AreEqual(HttpStatusCode.OK, tokenResp.StatusCode);
        var tokens = await tokenResp.Content.ReadFromJsonAsync<McpOAuthTokenResponse>();
        Assert.IsNotNull(tokens);
        Assert.StartsWith("mcpoa_", tokens.AccessToken, StringComparison.Ordinal);
        Assert.StartsWith("mcpor_", tokens.RefreshToken, StringComparison.Ordinal);

        // MCP access token must NOT be accepted on regular SPA endpoints
        var spaClient = _factory.CreateClient();
        spaClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            tokens.AccessToken
        );
        var spaResp = await spaClient.GetAsync("/api/account/tokens");
        Assert.AreEqual(HttpStatusCode.Unauthorized, spaResp.StatusCode);

        // Connect Streamable HTTP MCP client using mcpoa_ access token
        var mcpHttpClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(mcpHttpClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {tokens.AccessToken}",
                },
            },
            httpClient: mcpHttpClient,
            ownsHttpClient: false
        );

        await using (var mcpClient = await McpClient.CreateAsync(transport))
        {
            var tools = await mcpClient.ListToolsAsync();
            Assert.IsNotEmpty(tools);
        }

        // Refresh token exchange via form client_secret_post
        var refreshResp = await _client.PostAsync(
            "/api/oauth/token",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = tokens.RefreshToken,
                    ["client_id"] = createdClient.Client.ClientId,
                    ["client_secret"] = createdClient.ClientSecret,
                }
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, refreshResp.StatusCode);
        var refreshed = await refreshResp.Content.ReadFromJsonAsync<McpOAuthTokenResponse>();
        Assert.IsNotNull(refreshed);
        Assert.AreNotEqual(tokens.AccessToken, refreshed.AccessToken);

        // UserInfo endpoint accepts valid mcpoa_ token
        var userInfoReq = new HttpRequestMessage(HttpMethod.Get, "/api/oauth/userinfo");
        userInfoReq.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            refreshed.AccessToken
        );
        var userInfoResp = await _client.SendAsync(userInfoReq);
        Assert.AreEqual(HttpStatusCode.OK, userInfoResp.StatusCode);

        // Revoking the client in UI/API immediately rejects /api/mcp requests
        var revokeResp = await _client.PostAsync(
            $"/api/account/oauth-clients/{createdClient.Client.Id}/revoke",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, revokeResp.StatusCode);

        var postRevokeReq = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        postRevokeReq.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            refreshed.AccessToken
        );
        var postRevokeResp = await _client.SendAsync(postRevokeReq);
        Assert.AreEqual(HttpStatusCode.Unauthorized, postRevokeResp.StatusCode);
    }

    [TestMethod]
    public async Task DynamicClientRegistration_WithPublicPkceFlow_IssuesUsableMcpToken()
    {
        await RegisterAndAuthorizeAsync("dcrtester@example.com", "dcrtester", "Password123!");

        var regResp = await _client.PostAsJsonAsync(
            "/api/oauth/register",
            new McpOAuthDynamicRegistrationRequest(
                ClientName: "Claude Dynamic Client",
                RedirectUris: ["https://claude.ai/api/mcp/auth_callback"],
                GrantTypes: ["authorization_code", "refresh_token"],
                ResponseTypes: ["code"],
                TokenEndpointAuthMethod: "none",
                Scope: "mcp:tools"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, regResp.StatusCode);
        var registered =
            await regResp.Content.ReadFromJsonAsync<McpOAuthDynamicRegistrationResponse>();
        Assert.IsNotNull(registered);
        Assert.StartsWith("mcpc_", registered.ClientId, StringComparison.Ordinal);
        Assert.IsNull(registered.ClientSecret);

        const string verifier = "dcr_pkce_verifier_secret_string_at_least_43_chars_long_999";
        var challenge = ComputeS256Challenge(verifier);

        var decisionResp = await _client.PostAsJsonAsync(
            "/api/oauth/authorize/decision",
            new McpOAuthAuthorizeDecisionRequest(
                registered.ClientId,
                "https://claude.ai/api/mcp/auth_callback",
                "code",
                "mcp:tools",
                "s-dcr",
                challenge,
                "S256",
                null,
                Approve: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, decisionResp.StatusCode);
        var decision =
            await decisionResp.Content.ReadFromJsonAsync<McpOAuthAuthorizeDecisionResponse>();
        Assert.IsNotNull(decision);

        var code = ExtractQueryParam(decision.RedirectUrl, "code");
        var tokenResp = await _client.PostAsync(
            "/api/oauth/token",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = registered.ClientId,
                    ["code"] = code,
                    ["redirect_uri"] = "https://claude.ai/api/mcp/auth_callback",
                    ["code_verifier"] = verifier,
                }
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, tokenResp.StatusCode);
        var tokens = await tokenResp.Content.ReadFromJsonAsync<McpOAuthTokenResponse>();
        Assert.IsNotNull(tokens);

        var mcpHttpClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(mcpHttpClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {tokens.AccessToken}",
                },
            },
            httpClient: mcpHttpClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);
        var tools = await mcpClient.ListToolsAsync();
        Assert.IsNotEmpty(tools);
    }

    private async Task RegisterAndAuthorizeAsync(string email, string username, string password)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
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
