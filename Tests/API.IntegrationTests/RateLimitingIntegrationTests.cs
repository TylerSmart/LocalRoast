using System.Net;
using System.Net.Http.Json;
using App.Core.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class RateLimitingIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _factory.Dispose();
    }

    [TestMethod]
    public async Task AuthLogin_ExceedingPermitLimit_ReturnsTooManyRequestsWithRetryAfterPerClientIp()
    {
        using var limitedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:Enabled", "true");
            builder.UseSetting("RateLimiting:AuthPermitLimit", "3");
            builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");
        });
        using var client = limitedFactory.CreateClient();

        for (var i = 0; i < 3; i++)
        {
            using var attempt = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest("nobody@example.com", "Wrong123!")),
            };
            attempt.Headers.Add("X-Forwarded-For", "203.0.113.10");

            var response = await client.SendAsync(attempt);
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var fourthAttempt = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("nobody@example.com", "Wrong123!")),
        };
        fourthAttempt.Headers.Add("X-Forwarded-For", "203.0.113.10");

        var throttledResponse = await client.SendAsync(fourthAttempt);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, throttledResponse.StatusCode);
        Assert.IsTrue(throttledResponse.Headers.Contains("Retry-After"));

        var problem = await throttledResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.IsNotNull(problem);
        Assert.AreEqual(StatusCodes.Status429TooManyRequests, problem.Status);

        // Different client IP must not be affected
        using var otherIpAttempt = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("nobody@example.com", "Wrong123!")),
        };
        otherIpAttempt.Headers.Add("X-Forwarded-For", "203.0.113.25");

        var otherIpResponse = await client.SendAsync(otherIpAttempt);
        Assert.AreEqual(HttpStatusCode.Unauthorized, otherIpResponse.StatusCode);
    }
}
