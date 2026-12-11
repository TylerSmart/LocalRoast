using System.Security.Cryptography;
using System.Text;
using App.Core.Authentication;
using App.Core.Exceptions;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class McpOAuthServiceTests
{
    private AppDbContext _dbContext = null!;
    private MutableTimeProvider _timeProvider = null!;
    private McpOAuthService _service = null!;
    private Guid _userId;
    private Guid _otherUserId;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _timeProvider = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero)
        );
        _dbContext = new AppDbContext(options);
        _service = new McpOAuthService(_dbContext, _timeProvider);

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = "OAuthOwner",
            NormalizedUsername = "OAUTHOWNER",
            Email = "owner@example.com",
            NormalizedEmail = "OWNER@EXAMPLE.COM",
            PasswordHash = "hash123",
        };
        var otherUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "OtherUser",
            NormalizedUsername = "OTHERUSER",
            Email = "other@example.com",
            NormalizedEmail = "OTHER@EXAMPLE.COM",
            PasswordHash = "hash456",
        };
        _dbContext.Users.AddRange(user, otherUser);
        _dbContext.SaveChanges();
        _userId = user.Id;
        _otherUserId = otherUser.Id;
    }

    [TestCleanup]
    public void Cleanup()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    [TestMethod]
    public async Task CreateClientAsync_ValidRequest_CreatesClientWithHashedSecret()
    {
        var created = await _service.CreateClientAsync(
            _userId,
            new CreateMcpOAuthClientRequest(
                "Google Gemini Web",
                ["https://vertexaisearch.cloud.google.com/oauth-redirect"]
            )
        );

        Assert.StartsWith("mcpc_", created.Client.ClientId, StringComparison.Ordinal);
        Assert.StartsWith("mcps_", created.ClientSecret, StringComparison.Ordinal);
        Assert.AreEqual("Google Gemini Web", created.Client.Name);
        Assert.IsTrue(created.Client.IsActive);

        var dbClient = await _dbContext.McpOAuthClients.FirstOrDefaultAsync(c =>
            c.Id == created.Client.Id
        );
        Assert.IsNotNull(dbClient);
        Assert.AreEqual(
            PersonalAccessTokenGenerator.ComputeSha256Hex(created.ClientSecret),
            dbClient.ClientSecretHash
        );
    }

    [TestMethod]
    public async Task CreateClientAsync_EnforcesActiveLimitOf25()
    {
        for (var i = 0; i < 25; i++)
        {
            await _service.CreateClientAsync(
                _userId,
                new CreateMcpOAuthClientRequest($"Client {i:D2}")
            );
        }

        await Assert.ThrowsAsync<DomainValidationException>(() =>
            _service.CreateClientAsync(_userId, new CreateMcpOAuthClientRequest("Client 26"))
        );
    }

    [TestMethod]
    public async Task AuthorizeAndExchangeToken_FullPkceFlow_RotatesAndRevokesOnReplay()
    {
        var client = await _service.CreateClientAsync(
            _userId,
            new CreateMcpOAuthClientRequest("Gemini")
        );
        const string redirectUri = "https://vertexaisearch.cloud.google.com/oauth-redirect";
        const string verifier = "pkce_verifier_value_that_is_at_least_forty_three_chars_long_123";
        var challenge = ComputeS256Challenge(verifier);

        // Other user cannot authorize a client owned by _userId
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            _service.GetConsentContextAsync(
                _otherUserId,
                new McpOAuthAuthorizeRequest(
                    client.Client.ClientId,
                    redirectUri,
                    "code",
                    "mcp:tools",
                    "st1",
                    challenge,
                    "S256",
                    null
                )
            )
        );

        var decision = await _service.ProcessAuthorizeDecisionAsync(
            _userId,
            new McpOAuthAuthorizeDecisionRequest(
                client.Client.ClientId,
                redirectUri,
                "code",
                "mcp:tools",
                "st1",
                challenge,
                "S256",
                null,
                Approve: true
            )
        );

        var code = ExtractQueryParam(decision.RedirectUrl, "code");
        Assert.StartsWith("mcpoc_", code, StringComparison.Ordinal);

        var tokenResp = await _service.ExchangeTokenAsync(
            new McpOAuthTokenExchangeRequest(
                GrantType: "authorization_code",
                ClientId: client.Client.ClientId,
                ClientSecret: client.ClientSecret,
                UsedBasicAuth: true,
                Code: code,
                RedirectUri: redirectUri,
                CodeVerifier: verifier,
                RefreshToken: null,
                Scope: null,
                Resource: null
            )
        );

        Assert.StartsWith("mcpoa_", tokenResp.AccessToken, StringComparison.Ordinal);
        Assert.StartsWith("mcpor_", tokenResp.RefreshToken, StringComparison.Ordinal);
        Assert.AreEqual("Bearer", tokenResp.TokenType);

        var validated = await _service.ValidateAndTouchAccessTokenAsync(tokenResp.AccessToken);
        Assert.IsNotNull(validated);
        Assert.AreEqual(_userId, validated.UserId);

        // Replaying the same authorization code must fail AND revoke the previously issued token
        await Assert.ThrowsAsync<McpOAuthProtocolException>(() =>
            _service.ExchangeTokenAsync(
                new McpOAuthTokenExchangeRequest(
                    GrantType: "authorization_code",
                    ClientId: client.Client.ClientId,
                    ClientSecret: client.ClientSecret,
                    UsedBasicAuth: false,
                    Code: code,
                    RedirectUri: redirectUri,
                    CodeVerifier: verifier,
                    RefreshToken: null,
                    Scope: null,
                    Resource: null
                )
            )
        );

        var afterReplay = await _service.ValidateAndTouchAccessTokenAsync(tokenResp.AccessToken);
        Assert.IsNull(afterReplay);
    }

    [TestMethod]
    public async Task RefreshTokenAndRevokeClient_RotatesAndInvalidatesSession()
    {
        var dynamicClient = await _service.RegisterDynamicClientAsync(
            new McpOAuthDynamicRegistrationRequest(
                ClientName: "Dynamic CLI",
                RedirectUris: ["http://127.0.0.1:5000/callback"],
                GrantTypes: null,
                ResponseTypes: null,
                TokenEndpointAuthMethod: "none",
                Scope: null
            )
        );
        Assert.IsNull(dynamicClient.ClientSecret);

        const string verifier = "another_pkce_verifier_string_longer_than_43_characters_abcdef";
        var challenge = ComputeS256Challenge(verifier);

        // Public client without PKCE must fail
        await Assert.ThrowsAsync<DomainValidationException>(() =>
            _service.GetConsentContextAsync(
                _userId,
                new McpOAuthAuthorizeRequest(
                    dynamicClient.ClientId,
                    "http://127.0.0.1:5000/callback",
                    "code",
                    null,
                    null,
                    null,
                    null,
                    null
                )
            )
        );

        var decision = await _service.ProcessAuthorizeDecisionAsync(
            _userId,
            new McpOAuthAuthorizeDecisionRequest(
                dynamicClient.ClientId,
                "http://127.0.0.1:5999/callback",
                "code",
                "mcp:tools",
                "s",
                challenge,
                "S256",
                null,
                Approve: true
            )
        );
        var code = ExtractQueryParam(decision.RedirectUrl, "code");

        var initial = await _service.ExchangeTokenAsync(
            new McpOAuthTokenExchangeRequest(
                "authorization_code",
                dynamicClient.ClientId,
                null,
                false,
                code,
                "http://127.0.0.1:5999/callback",
                verifier,
                null,
                null,
                null
            )
        );

        var refreshed = await _service.ExchangeTokenAsync(
            new McpOAuthTokenExchangeRequest(
                "refresh_token",
                dynamicClient.ClientId,
                null,
                false,
                null,
                null,
                null,
                initial.RefreshToken,
                null,
                null
            )
        );

        Assert.AreNotEqual(initial.AccessToken, refreshed.AccessToken);
        Assert.AreNotEqual(initial.RefreshToken, refreshed.RefreshToken);
        Assert.IsNull(await _service.ValidateAndTouchAccessTokenAsync(initial.AccessToken));
        Assert.IsNotNull(await _service.ValidateAndTouchAccessTokenAsync(refreshed.AccessToken));

        // Expired access token fails validation
        _timeProvider.Advance(TimeSpan.FromHours(2));
        Assert.IsNull(await _service.ValidateAndTouchAccessTokenAsync(refreshed.AccessToken));
    }

    [TestMethod]
    public async Task RevokeClientAsync_RevokesClientAndAllIssuedTokens()
    {
        var created = await _service.CreateClientAsync(
            _userId,
            new CreateMcpOAuthClientRequest("To Revoke")
        );
        const string redirectUri = "https://claude.ai/api/mcp/auth_callback";
        var decision = await _service.ProcessAuthorizeDecisionAsync(
            _userId,
            new McpOAuthAuthorizeDecisionRequest(
                created.Client.ClientId,
                redirectUri,
                "code",
                "mcp:tools",
                "state-1",
                null,
                null,
                null,
                Approve: true
            )
        );
        var code = ExtractQueryParam(decision.RedirectUrl, "code");
        var tokens = await _service.ExchangeTokenAsync(
            new McpOAuthTokenExchangeRequest(
                "authorization_code",
                created.Client.ClientId,
                created.ClientSecret,
                false,
                code,
                redirectUri,
                null,
                null,
                null,
                null
            )
        );

        Assert.IsNotNull(await _service.ValidateAndTouchAccessTokenAsync(tokens.AccessToken));

        var revoked = await _service.RevokeClientAsync(_userId, created.Client.Id);
        Assert.IsNotNull(revoked);
        Assert.IsFalse(revoked.IsActive);

        Assert.IsNull(await _service.ValidateAndTouchAccessTokenAsync(tokens.AccessToken));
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

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
