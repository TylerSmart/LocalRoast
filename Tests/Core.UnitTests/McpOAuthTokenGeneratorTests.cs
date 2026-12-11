using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using App.Core.Authentication;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class McpOAuthTokenGeneratorTests
{
    [TestMethod]
    public void GenerateCredentials_ProduceExpectedPrefixesAndLengths()
    {
        var clientId = McpOAuthTokenGenerator.GenerateClientId();
        var secret = McpOAuthTokenGenerator.GenerateClientSecret();
        var code = McpOAuthTokenGenerator.GenerateAuthorizationCode();
        var access = McpOAuthTokenGenerator.GenerateAccessToken();
        var refresh = McpOAuthTokenGenerator.GenerateRefreshToken();

        Assert.StartsWith(
            McpOAuthTokenGenerator.ClientIdPrefix,
            clientId,
            StringComparison.Ordinal
        );
        StringAssert.DoesNotMatch(clientId, new Regex(@"[+/=]"));

        Assert.StartsWith(
            McpOAuthTokenGenerator.ClientSecretPrefix,
            secret.PlaintextSecret,
            StringComparison.Ordinal
        );
        Assert.AreEqual(McpOAuthTokenGenerator.DisplayPrefixLength, secret.SecretPrefix.Length);
        Assert.AreEqual(64, secret.SecretHash.Length);

        Assert.StartsWith(
            McpOAuthTokenGenerator.AuthorizationCodePrefix,
            code.PlaintextToken,
            StringComparison.Ordinal
        );
        Assert.StartsWith(
            McpOAuthTokenGenerator.AccessTokenPrefix,
            access.PlaintextToken,
            StringComparison.Ordinal
        );
        Assert.StartsWith(
            McpOAuthTokenGenerator.RefreshTokenPrefix,
            refresh.PlaintextToken,
            StringComparison.Ordinal
        );

        Assert.IsTrue(
            McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
                code.PlaintextToken,
                McpOAuthTokenGenerator.AuthorizationCodePrefix
            )
        );
        Assert.IsTrue(
            McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
                access.PlaintextToken,
                McpOAuthTokenGenerator.AccessTokenPrefix
            )
        );
        Assert.IsTrue(
            McpOAuthTokenGenerator.IsWellFormedPrefixedToken(
                refresh.PlaintextToken,
                McpOAuthTokenGenerator.RefreshTokenPrefix
            )
        );
    }

    [TestMethod]
    public void VerifyPkceS256_ValidatesCorrectAndRejectsInvalidVerifiers()
    {
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
        var challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        var challenge = Convert
            .ToBase64String(challengeBytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        Assert.IsTrue(McpOAuthTokenGenerator.VerifyPkceS256(verifier, challenge));
        Assert.IsFalse(McpOAuthTokenGenerator.VerifyPkceS256(verifier + "x", challenge));
        Assert.IsFalse(McpOAuthTokenGenerator.VerifyPkceS256("too_short", challenge));
        Assert.IsFalse(
            McpOAuthTokenGenerator.VerifyPkceS256(
                "invalid$character$in$verifier$12345678901234567",
                challenge
            )
        );
    }

    [TestMethod]
    [DataRow("https://vertexaisearch.cloud.google.com/oauth-redirect", true)]
    [DataRow("https://oauth-redirect.googleusercontent.com/r/user_bound_custom", true)]
    [DataRow("http://localhost:5123/callback", true)]
    [DataRow("http://127.0.0.1:8080/oauth/callback", true)]
    [DataRow("http://[::1]:9000/cb", true)]
    [DataRow("http://example.com/callback", false)]
    [DataRow("https://example.com/callback#frag", false)]
    [DataRow("https://user:pass@example.com/callback", false)]
    [DataRow("javascript:alert(1)", false)]
    [DataRow("/relative/path", false)]
    public void IsValidRedirectUriSyntax_EnforcesHttpsOrLoopbackWithoutFragments(
        string uri,
        bool expected
    )
    {
        var valid = McpOAuthTokenGenerator.IsValidRedirectUriSyntax(uri, out _);
        Assert.AreEqual(expected, valid);
    }

    [TestMethod]
    public void IsRedirectUriAllowed_MatchesEmptyAllowlistExactAndDynamicLoopbackPort()
    {
        Assert.IsTrue(
            McpOAuthTokenGenerator.IsRedirectUriAllowed(
                "https://vertexaisearch.cloud.google.com/oauth-redirect",
                []
            )
        );

        Assert.IsTrue(
            McpOAuthTokenGenerator.IsRedirectUriAllowed(
                "http://127.0.0.1:49201/callback",
                ["http://127.0.0.1/callback"]
            )
        );

        Assert.IsFalse(
            McpOAuthTokenGenerator.IsRedirectUriAllowed(
                "https://evil.example.com/callback",
                ["https://vertexaisearch.cloud.google.com/oauth-redirect"]
            )
        );
    }
}
