using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class UserManagementIntegrationTests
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
    public async Task AdminCanListUsersPromoteDemoteDeleteAndIssueRoleScopedInvites()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var adminClient = factory.CreateClient();
        var adminAuth = await (
            await adminClient.PostAsJsonAsync(
                "/api/auth/register",
                new RegisterRequest("rootadmin@example.com", "rootadmin", "Password123!")
            )
        ).Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        Assert.AreEqual(AppRoles.Admin, adminAuth.Role);
        Assert.IsTrue(adminAuth.IsAdmin);

        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        // Issue a standard User invite and redeem it
        var userInviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Standard Member", ExpirationDays: 7, Role: AppRoles.User)
        );
        Assert.AreEqual(HttpStatusCode.Created, userInviteResp.StatusCode);
        var userInvite = await userInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(userInvite);
        Assert.AreEqual(AppRoles.User, userInvite.Invite.Role);

        using var anonClient = factory.CreateClient();
        var memberReg = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "member1@example.com",
                "member1",
                "Password123!",
                userInvite.PlaintextToken
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, memberReg.StatusCode);
        var memberAuth = await memberReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(memberAuth);
        Assert.AreEqual(AppRoles.User, memberAuth.Role);
        Assert.IsFalse(memberAuth.IsAdmin);

        using var memberClient = factory.CreateClient();
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            memberAuth.Token
        );

        // Non-admin cannot access /api/account/users
        var nonAdminOverviewResp = await memberClient.GetAsync("/api/account/users");
        Assert.AreEqual(HttpStatusCode.Forbidden, nonAdminOverviewResp.StatusCode);

        // Admin can list users and available roles
        var overview = await adminClient.GetFromJsonAsync<UserManagementOverviewDto>(
            "/api/account/users"
        );
        Assert.IsNotNull(overview);
        Assert.HasCount(2, overview.Users);
        Assert.IsTrue(overview.AvailableRoles.Any(r => r.Name == AppRoles.Admin));
        Assert.IsTrue(overview.AvailableRoles.Any(r => r.Name == AppRoles.User));

        // Self-demotion & self-deletion are blocked
        var selfDemoteResp = await adminClient.PutAsJsonAsync(
            $"/api/account/users/{adminAuth.Id}/role",
            new UpdateUserRoleRequest(AppRoles.User)
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, selfDemoteResp.StatusCode);

        var selfDeleteResp = await adminClient.DeleteAsync($"/api/account/users/{adminAuth.Id}");
        Assert.AreEqual(HttpStatusCode.BadRequest, selfDeleteResp.StatusCode);

        // Invalid role is rejected
        var invalidRoleResp = await adminClient.PutAsJsonAsync(
            $"/api/account/users/{memberAuth.Id}/role",
            new UpdateUserRoleRequest("NonExistentRole")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, invalidRoleResp.StatusCode);

        // Promote member1 -> Admin: immediately gains access without re-login
        var promoteResp = await adminClient.PutAsJsonAsync(
            $"/api/account/users/{memberAuth.Id}/role",
            new UpdateUserRoleRequest(AppRoles.Admin)
        );
        Assert.AreEqual(HttpStatusCode.OK, promoteResp.StatusCode);
        var promoted = await promoteResp.Content.ReadFromJsonAsync<ManagedUserDto>();
        Assert.IsNotNull(promoted);
        Assert.IsTrue(promoted.IsAdmin);
        Assert.AreEqual(AppRoles.Admin, promoted.Role);

        var promotedOverviewResp = await memberClient.GetAsync("/api/account/users");
        Assert.AreEqual(HttpStatusCode.OK, promotedOverviewResp.StatusCode);

        // Demote member1 -> User: immediately loses admin access
        var demoteResp = await adminClient.PutAsJsonAsync(
            $"/api/account/users/{memberAuth.Id}/role",
            new UpdateUserRoleRequest(AppRoles.User)
        );
        Assert.AreEqual(HttpStatusCode.OK, demoteResp.StatusCode);

        var demotedOverviewResp = await memberClient.GetAsync("/api/account/users");
        Assert.AreEqual(HttpStatusCode.Forbidden, demotedOverviewResp.StatusCode);

        // Issue an Admin-role invite and verify redemption grants Admin
        var adminInviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Second Admin", Role: AppRoles.Admin)
        );
        Assert.AreEqual(HttpStatusCode.Created, adminInviteResp.StatusCode);
        var adminInvite = await adminInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(adminInvite);
        Assert.AreEqual(AppRoles.Admin, adminInvite.Invite.Role);

        var secondAdminReg = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "co_admin@example.com",
                "coadmin",
                "Password123!",
                adminInvite.PlaintextToken
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, secondAdminReg.StatusCode);
        var secondAdminAuth = await secondAdminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(secondAdminAuth);
        Assert.IsTrue(secondAdminAuth.IsAdmin);
        Assert.AreEqual(AppRoles.Admin, secondAdminAuth.Role);

        // Delete member1 cleanly (clears RedeemedByUserId FK on UserInvite)
        var deleteResp = await adminClient.DeleteAsync($"/api/account/users/{memberAuth.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, deleteResp.StatusCode);

        var afterDeleteMe = await memberClient.GetAsync("/api/auth/me");
        Assert.AreEqual(HttpStatusCode.Unauthorized, afterDeleteMe.StatusCode);
    }
}
