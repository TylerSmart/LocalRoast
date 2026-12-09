using App.Core.Exceptions;
using App.Core.Ingestion;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class UrlSecurityValidatorTests
{
    [DataTestMethod]
    [DataRow("http://127.0.0.1/recipe")]
    [DataRow("http://169.254.169.254/latest/meta-data")]
    [DataRow("http://10.0.0.5/recipe")]
    [DataRow("http://192.168.1.50/recipe")]
    [DataRow("http://localhost:11434/api/tags")]
    [DataRow("http://[::1]:5000/secret")]
    [DataRow("https://user:pass@example.com/recipe")]
    [DataRow("file:///etc/passwd")]
    public void ValidateHttpUrlSyntaxAndHost_RejectsPrivateAndUnsafeUrls(string unsafeUrl)
    {
        Assert.ThrowsExactly<DomainValidationException>(() =>
            UrlSecurityValidator.ValidateHttpUrlSyntaxAndHost(
                unsafeUrl,
                allowPrivateNetworks: false
            )
        );
    }

    [TestMethod]
    public void ValidateHttpUrlSyntaxAndHost_AllowsPublicHttpsUrl()
    {
        var uri = UrlSecurityValidator.ValidateHttpUrlSyntaxAndHost(
            "https://www.seriouseats.com/classic-roast-chicken",
            allowPrivateNetworks: false
        );

        Assert.AreEqual("www.seriouseats.com", uri.DnsSafeHost);
    }

    [TestMethod]
    public void ValidateHttpUrlSyntaxAndHost_AllowsLoopbackWhenExplicitlyPermitted()
    {
        var uri = UrlSecurityValidator.ValidateHttpUrlSyntaxAndHost(
            "http://127.0.0.1:8080/recipe.html",
            allowPrivateNetworks: true
        );

        Assert.AreEqual("127.0.0.1", uri.DnsSafeHost);
    }
}
