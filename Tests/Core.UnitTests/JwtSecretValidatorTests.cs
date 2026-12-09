using App.Core.Authentication;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class JwtSecretValidatorTests
{
    [TestMethod]
    [DataRow(null, false)]
    [DataRow("", false)]
    [DataRow("   ", false)]
    [DataRow("short_secret", false)]
    [DataRow("REPLACE_ME", false)]
    [DataRow(
        "FullStackTemplate_Default_Production_Secret_Must_Be_Overridden_Via_Env_Var!#$",
        false
    )]
    [DataRow("FullStackTemplate_Development_Super_Secret_Jwt_Key_2026!#*$", false)]
    [DataRow("K9vP2mX8qR4tW7zN1bC5fJ0hL3yD6gS9uA4eM8rT2wQ=", true)]
    public void IsSafeProductionSecret_ValidatesSecretStrengthAndPlaceholders(
        string? secret,
        bool expected
    )
    {
        Assert.AreEqual(expected, JwtSecretValidator.IsSafeProductionSecret(secret));
    }

    [TestMethod]
    public void EnsureValidProductionSecret_WhenUnsafe_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() =>
            JwtSecretValidator.EnsureValidProductionSecret(
                "FullStackTemplate_Default_Production_Secret_Must_Be_Overridden_Via_Env_Var!#$"
            )
        );
    }

    [TestMethod]
    public void EnsureValidProductionSecret_WhenSafe_DoesNotThrow()
    {
        JwtSecretValidator.EnsureValidProductionSecret(
            "K9vP2mX8qR4tW7zN1bC5fJ0hL3yD6gS9uA4eM8rT2wQ="
        );
    }
}
