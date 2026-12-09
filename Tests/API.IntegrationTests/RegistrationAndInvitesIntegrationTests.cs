using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class RegistrationAndInvitesIntegrationTests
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
    public async Task FirstUserOnlyMode_GrantsAdminToFirstUserAndLocksPublicRegistration()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );
        using var client = factory.CreateClient();

        var initialStatus = await client.GetFromJsonAsync<RegistrationStatusDto>(
            "/api/auth/registration-status"
        );
        Assert.IsNotNull(initialStatus);
        Assert.IsTrue(initialStatus.IsRegistrationAllowed);
        Assert.IsTrue(initialStatus.IsPublicRegistrationOpen);

        var firstReg = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("owner@example.com", "owner", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, firstReg.StatusCode);
        var firstAuth = await firstReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(firstAuth);
        Assert.IsTrue(firstAuth.IsAdmin);

        var lockedStatus = await client.GetFromJsonAsync<RegistrationStatusDto>(
            "/api/auth/registration-status"
        );
        Assert.IsNotNull(lockedStatus);
        Assert.IsFalse(lockedStatus.IsRegistrationAllowed);
        Assert.IsFalse(lockedStatus.IsPublicRegistrationOpen);
        Assert.IsTrue(lockedStatus.RequiresInvite);

        var secondReg = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("stranger@example.com", "stranger", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, secondReg.StatusCode);
    }

    [TestMethod]
    public async Task AdminInviteFlow_AllowsSingleUseRegistrationAndBlocksNonAdminInviteManagement()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );
        using var adminClient = factory.CreateClient();

        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("admin@example.com", "admin", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, adminReg.StatusCode);
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        Assert.IsTrue(adminAuth.IsAdmin);

        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        var createInviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Spouse Account", ExpirationDays: 7)
        );
        Assert.AreEqual(HttpStatusCode.Created, createInviteResp.StatusCode);
        var createdInvite =
            await createInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(createdInvite);
        Assert.IsTrue(
            createdInvite.PlaintextToken.StartsWith(
                InviteTokenGenerator.Prefix,
                StringComparison.Ordinal
            )
        );

        using var anonClient = factory.CreateClient();
        var inviteStatus = await anonClient.GetFromJsonAsync<RegistrationStatusDto>(
            $"/api/auth/registration-status?invite={Uri.EscapeDataString(createdInvite.PlaintextToken)}"
        );
        Assert.IsNotNull(inviteStatus);
        Assert.IsTrue(inviteStatus.IsRegistrationAllowed);
        Assert.IsNull(inviteStatus.InviteError);

        // Invited user registers -> 200 OK and IsAdmin = false
        var memberReg = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "member@example.com",
                "member",
                "Password123!",
                createdInvite.PlaintextToken
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, memberReg.StatusCode);
        var memberAuth = await memberReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(memberAuth);
        Assert.IsFalse(memberAuth.IsAdmin);

        // Non-admin cannot list or mint invites -> 403 Forbidden
        using var memberClient = factory.CreateClient();
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            memberAuth.Token
        );
        var nonAdminListResp = await memberClient.GetAsync("/api/account/invites");
        Assert.AreEqual(HttpStatusCode.Forbidden, nonAdminListResp.StatusCode);
        var nonAdminCreateResp = await memberClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Unauthorized Invite")
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, nonAdminCreateResp.StatusCode);

        // Reusing the same invite for a third user -> 403 Forbidden
        var replayReg = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "replay@example.com",
                "replay",
                "Password123!",
                createdInvite.PlaintextToken
            )
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, replayReg.StatusCode);
    }

    [TestMethod]
    public async Task EmailLockedAndRevokedInvites_EnforceRestrictions()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );
        using var adminClient = factory.CreateClient();

        var adminAuth = await (
            await adminClient.PostAsJsonAsync(
                "/api/auth/register",
                new RegisterRequest("admin2@example.com", "admin2", "Password123!")
            )
        ).Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        // Email-locked invite
        var lockedResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Locked Invite", Email: "intended@example.com")
        );
        Assert.AreEqual(HttpStatusCode.Created, lockedResp.StatusCode);
        var lockedInvite = await lockedResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(lockedInvite);

        using var anonClient = factory.CreateClient();
        var wrongEmailReg = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "someoneelse@example.com",
                "someoneelse",
                "Password123!",
                lockedInvite.PlaintextToken
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, wrongEmailReg.StatusCode);

        var rightEmailReg = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "intended@example.com",
                "intended",
                "Password123!",
                lockedInvite.PlaintextToken
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, rightEmailReg.StatusCode);

        // Revoked invite
        var revocableResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Revocable Invite")
        );
        var revocableInvite = await revocableResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(revocableInvite);

        var revokeAction = await adminClient.PostAsync(
            $"/api/account/invites/{revocableInvite.Invite.Id}/revoke",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, revokeAction.StatusCode);

        var revokedReg = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "blocked@example.com",
                "blocked",
                "Password123!",
                revocableInvite.PlaintextToken
            )
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, revokedReg.StatusCode);
    }

    [TestMethod]
    public async Task DisabledMode_BlocksAllRegistrationsEvenWithZeroUsers()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "Disabled")
        );
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<RegistrationStatusDto>(
            "/api/auth/registration-status"
        );
        Assert.IsNotNull(status);
        Assert.IsFalse(status.IsRegistrationAllowed);
        Assert.IsFalse(status.RequiresInvite);

        var regResponse = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("blocked@example.com", "blocked", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, regResponse.StatusCode);
    }
}
