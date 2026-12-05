using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TylerSmart.Lenser.AspNetCore;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class LenserIntegrationTests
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
    public async Task BrowserRelay_WhenUnconfigured_Returns202AcceptedAndIsExcludedFromOpenApi()
    {
        using var content = new StringContent("{\"spans\":[]}", Encoding.UTF8, "application/json");
        var relayResponse = await _client.PostAsync("/api/_lenser/ingest", content);

        Assert.AreEqual(HttpStatusCode.Accepted, relayResponse.StatusCode);

        var openApiResponse = await _client.GetAsync("/api/openapi/v1.json");
        Assert.AreEqual(HttpStatusCode.OK, openApiResponse.StatusCode);

        var openApiJson = await openApiResponse.Content.ReadAsStringAsync();
        Assert.IsFalse(openApiJson.Contains("_lenser", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task AddLenser_WhenConfigured_RegistersSdkAndHandlesBrowserRelay()
    {
        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Lenser:Endpoint", "http://lenser.invalid");
            builder.UseSetting("Lenser:IngestionKey", "lns_in_test_key");
        });
        using var configuredClient = configuredFactory.CreateClient();

        using (var scope = configuredFactory.Services.CreateScope())
        {
            var queue = scope.ServiceProvider.GetService<LenserTelemetryQueue>();
            Assert.IsNotNull(queue);
        }

        var versionResponse = await configuredClient.GetAsync("/version");
        Assert.AreEqual(HttpStatusCode.OK, versionResponse.StatusCode);

        using var content = new StringContent("{\"spans\":[]}", Encoding.UTF8, "application/json");
        var relayResponse = await configuredClient.PostAsync("/api/_lenser/ingest", content);

        Assert.AreEqual(HttpStatusCode.Accepted, relayResponse.StatusCode);
        var body = await relayResponse.Content.ReadAsStringAsync();
        StringAssert.Contains(body, "accepted");
    }
}
