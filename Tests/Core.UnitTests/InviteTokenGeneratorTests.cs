using System.Text.RegularExpressions;
using App.Core.Authentication;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class InviteTokenGeneratorTests
{
    [TestMethod]
    public void GenerateToken_ReturnsPrefixedTokenWithSha256Hash()
    {
        var generated = InviteTokenGenerator.GenerateToken();

        Assert.IsFalse(string.IsNullOrWhiteSpace(generated.PlaintextToken));
        Assert.IsTrue(
            generated.PlaintextToken.StartsWith(
                InviteTokenGenerator.Prefix,
                StringComparison.Ordinal
            )
        );
        Assert.AreEqual(InviteTokenGenerator.Prefix.Length + 43, generated.PlaintextToken.Length);
        Assert.AreEqual(InviteTokenGenerator.DisplayPrefixLength, generated.TokenPrefix.Length);
        Assert.AreEqual(64, generated.TokenHash.Length);
        Assert.IsTrue(InviteTokenGenerator.IsWellFormedToken(generated.PlaintextToken));
        StringAssert.DoesNotMatch(generated.PlaintextToken, new Regex(@"[+/=]"));
    }

    [TestMethod]
    public void GenerateToken_GeneratesDistinctTokensAndHashes()
    {
        var tokens = new HashSet<string>();
        var hashes = new HashSet<string>();

        for (var i = 0; i < 50; i++)
        {
            var generated = InviteTokenGenerator.GenerateToken();
            Assert.IsTrue(tokens.Add(generated.PlaintextToken));
            Assert.IsTrue(hashes.Add(generated.TokenHash));
        }
    }

    [TestMethod]
    public void ComputeSha256Hex_MatchesExpectedDeterministicLowercaseHex()
    {
        const string token = "inv_TestInviteSecret1234567890abcdefghijklmnopqr";
        var hash1 = InviteTokenGenerator.ComputeSha256Hex(token);
        var hash2 = InviteTokenGenerator.ComputeSha256Hex(token);

        Assert.AreEqual(hash1, hash2);
        Assert.AreEqual(64, hash1.Length);
        StringAssert.Matches(hash1, new Regex("^[0-9a-f]{64}$"));
    }

    [TestMethod]
    [DataRow(null, false)]
    [DataRow("", false)]
    [DataRow("   ", false)]
    [DataRow("inv_", false)]
    [DataRow("inv_short", false)]
    [DataRow("inv_1234567890123456789012345678", true)]
    [DataRow("inv_1234567890123456789012345678901234567890123", true)]
    [DataRow("pat_1234567890123456789012345678901234567890123", false)]
    [DataRow("inv_with+plus12345678901234567890", false)]
    [DataRow("inv_with/slash1234567890123456789", false)]
    [DataRow("inv_with=equal1234567890123456789", false)]
    [DataRow("inv_with space1234567890123456789", false)]
    public void IsWellFormedToken_ValidatesCorrectly(string? token, bool expected)
    {
        Assert.AreEqual(expected, InviteTokenGenerator.IsWellFormedToken(token));
    }

    [TestMethod]
    public void FixedTimeHashEquals_ComparesHashesSafely()
    {
        const string hashA = "a1b2c3d4e5f67890123456789012345678901234567890123456789012345678";
        const string hashB = "A1B2C3D4E5F67890123456789012345678901234567890123456789012345678";
        const string hashC = "b1b2c3d4e5f67890123456789012345678901234567890123456789012345678";

        Assert.IsTrue(InviteTokenGenerator.FixedTimeHashEquals(hashA, hashB));
        Assert.IsFalse(InviteTokenGenerator.FixedTimeHashEquals(hashA, hashC));
        Assert.IsFalse(InviteTokenGenerator.FixedTimeHashEquals(hashA, string.Empty));
    }
}
