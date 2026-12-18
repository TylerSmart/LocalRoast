using System.Net;
using App.API.Http;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class CorsOriginIntegrationTests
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
    [DataRow("http://localhost:4200", true)]
    [DataRow("http://127.0.0.1:4200", true)]
    [DataRow("http://[::1]:4200", true)]
    [DataRow("http://192.168.1.50:4200", true)]
    [DataRow("http://10.0.0.15:4200", true)]
    [DataRow("http://172.16.0.5:4200", true)]
    [DataRow("http://100.100.10.5:4200", true)]
    [DataRow("http://[fd7a:115c:a1e0::1]:4200", true)]
    [DataRow("http://homeserver:4200", true)]
    [DataRow("http://homeserver.local:4200", true)]
    [DataRow("http://homeserver.tail1234.ts.net:4200", true)]
    [DataRow("https://evil.example.com", false)]
    [DataRow("http://8.8.8.8:4200", false)]
    [DataRow("http://172.32.0.1:4200", false)]
    [DataRow("http://100.128.0.1:4200", false)]
    [DataRow("ftp://192.168.1.50:4200", false)]
    public void IsAllowedDevelopmentOrigin_EvaluatesExpectedOrigins(string origin, bool expected)
    {
        var parsed = Uri.TryCreate(origin, UriKind.Absolute, out var uri);
        Assert.IsTrue(parsed);
        Assert.IsNotNull(uri);

        var actual = DevCorsOriginValidator.IsAllowedDevelopmentOrigin(uri);
        Assert.AreEqual(expected, actual, $"Origin '{origin}' returned unexpected result.");
    }

    [TestMethod]
    public async Task GetVersion_WithLanIpOrigin_ReturnsCorsHeaders()
    {
        const string origin = "http://192.168.1.50:4200";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/version");
        request.Headers.Add("Origin", origin);

        var response = await _client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.IsTrue(
            response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins)
        );
        Assert.AreEqual(origin, origins.Single());
        Assert.IsTrue(
            response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var creds)
        );
        Assert.AreEqual("true", creds.Single());
    }

    [TestMethod]
    public async Task OptionsVersion_PreflightWithMdnsLocalOrigin_ReturnsNoContentAndCorsHeaders()
    {
        const string origin = "http://homeserver.local:4200";
        using var request = new HttpRequestMessage(HttpMethod.Options, "/version");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");

        var response = await _client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.IsTrue(
            response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins)
        );
        Assert.AreEqual(origin, origins.Single());
    }

    [TestMethod]
    public async Task GetVersion_WithPublicOrigin_DoesNotReturnAllowOriginHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/version");
        request.Headers.Add("Origin", "https://evil.example.com");

        var response = await _client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.IsFalse(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
