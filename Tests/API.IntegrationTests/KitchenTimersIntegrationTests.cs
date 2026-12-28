using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Timers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class KitchenTimersIntegrationTests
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

    private sealed record ClearCompletedResponse(int RemovedCount);

    private async Task AuthenticateAsync()
    {
        var register = new RegisterRequest(
            $"timers_{Guid.NewGuid():N}@example.com",
            $"timerchef_{Guid.NewGuid():N}"[..16],
            "Password123!"
        );
        var response = await _client.PostAsJsonAsync("/api/auth/register", register);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
    }

    [TestMethod]
    public async Task KitchenTimers_RequiresAuth_AndSupportsCrudAndClearCompleted()
    {
        var unauthRes = await _client.GetAsync("/api/kitchen-timers");
        Assert.AreEqual(HttpStatusCode.Unauthorized, unauthRes.StatusCode);

        await AuthenticateAsync();

        var timerId = Guid.NewGuid();
        var endsAt = DateTimeOffset.UtcNow.AddMinutes(10);
        var putRes = await _client.PutAsJsonAsync(
            "/api/kitchen-timers",
            new UpsertKitchenTimerRequest(
                timerId,
                null,
                "Roast Beef",
                1,
                "Sear Roast",
                600,
                endsAt,
                null,
                false,
                null
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, putRes.StatusCode);
        var created = await putRes.Content.ReadFromJsonAsync<KitchenTimerDto>();
        Assert.IsNotNull(created);
        Assert.AreEqual("Sear Roast", created.Label);

        // Second already-completed timer
        var completedId = Guid.NewGuid();
        var putCompletedRes = await _client.PutAsJsonAsync(
            "/api/kitchen-timers",
            new UpsertKitchenTimerRequest(
                completedId,
                null,
                "Eggs",
                1,
                "Soft Boil",
                360,
                DateTimeOffset.UtcNow.AddSeconds(-30),
                null,
                false,
                DateTimeOffset.UtcNow.AddSeconds(-30)
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, putCompletedRes.StatusCode);

        var listRes = await _client.GetAsync("/api/kitchen-timers");
        Assert.AreEqual(HttpStatusCode.OK, listRes.StatusCode);
        var timers = await listRes.Content.ReadFromJsonAsync<List<KitchenTimerDto>>();
        Assert.IsNotNull(timers);
        Assert.AreEqual(2, timers.Count);

        var clearRes = await _client.DeleteAsync("/api/kitchen-timers/completed");
        Assert.AreEqual(HttpStatusCode.OK, clearRes.StatusCode);
        var clearBody = await clearRes.Content.ReadFromJsonAsync<ClearCompletedResponse>();
        Assert.IsNotNull(clearBody);
        Assert.AreEqual(1, clearBody.RemovedCount);

        var deleteRes = await _client.DeleteAsync($"/api/kitchen-timers/{timerId}");
        Assert.AreEqual(HttpStatusCode.NoContent, deleteRes.StatusCode);

        var missingDeleteRes = await _client.DeleteAsync($"/api/kitchen-timers/{timerId}");
        Assert.AreEqual(HttpStatusCode.NotFound, missingDeleteRes.StatusCode);
    }
}
