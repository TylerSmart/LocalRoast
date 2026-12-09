using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class RegistrationAndInvitesE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task FirstUserOnlyMode_GrantsAdminToFirstUser_HidesPublicSignup_AndAllowsSingleUseInvite()
    {
        await using var isolatedServer = await PlaywrightServerFixture.StartAsync([
            "--Authentication:Registration:Mode=FirstUserOnly",
        ]);
        var baseUrl = isolatedServer.ServerUrl;

        // 1. First user registers via UI and becomes Admin
        await Page.GotoAsync($"{baseUrl}/login");
        await Page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();

        var registerForm = Page.Locator("form[aria-label='Create account form']");
        await registerForm.Locator("input[formcontrolname='username']").FillAsync("owneradmin");
        await registerForm.Locator("input[formcontrolname='email']").FillAsync("owner@example.com");
        await registerForm.Locator("input[formcontrolname='password']").FillAsync("AppSecret123!");
        await registerForm
            .Locator("input[formcontrolname='confirmPassword']")
            .FillAsync("AppSecret123!");
        await registerForm.Locator("button[type='submit']").ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/recipes.*"), new() { Timeout = 15000 });

        // 2. Second unauthenticated visitor sees Sign In only (no Create Account tab) and zero overflow at 360px
        var (_, strangerPage) = await CreateIsolatedPageAsync("stranger");
        await strangerPage.SetViewportSizeAsync(360, 800);
        await strangerPage.GotoAsync($"{baseUrl}/login");
        await Expect(strangerPage.Locator("form[aria-label='Sign in form']")).ToBeVisibleAsync();
        await Expect(strangerPage.Locator("form[aria-label='Create account form']"))
            .ToHaveCountAsync(0);
        await Expect(strangerPage.GetByTestId("registration-closed-note"))
            .ToContainTextAsync("Invite-only instance");
        var hasOverflow = await strangerPage.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, "Invite-only login view must not overflow at 360px width.");

        // 3. Admin opens Users via user menu and creates an invite link
        await Page.Locator("button.user-profile-btn").ClickAsync();
        var usersMenuItem = Page.GetByTestId("users-menu-item");
        await Expect(usersMenuItem).ToBeVisibleAsync();
        await usersMenuItem.ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        var usersPanel = accountDialog.Locator("app-users-management-panel");
        await Expect(usersPanel).ToBeVisibleAsync();
        await Expect(usersPanel.GetByTestId("managed-user-row-owneradmin")).ToBeVisibleAsync();

        var invitesPanel = accountDialog.Locator("app-user-invites-panel");
        await Expect(invitesPanel).ToBeVisibleAsync();

        await invitesPanel.Locator("input[formcontrolname='label']").FillAsync("Family Member");
        await invitesPanel
            .Locator("input[formcontrolname='email']")
            .FillAsync("family@example.com");
        await invitesPanel.Locator("button.generate-btn").ClickAsync();

        var inviteLinkLocator = invitesPanel.Locator(".invite-link-value");
        await Expect(inviteLinkLocator).ToBeVisibleAsync();
        var inviteUrl = (await inviteLinkLocator.InnerTextAsync()).Trim();
        StringAssert.Contains(inviteUrl, "/login?invite=inv_");

        // 4. Invited user opens the invite link, gets pre-filled Create Account form, and registers as non-Admin
        await strangerPage.SetViewportSizeAsync(1280, 720);
        await strangerPage.GotoAsync(inviteUrl);
        await Expect(strangerPage.GetByTestId("invite-verified-banner")).ToBeVisibleAsync();

        var invitedForm = strangerPage.Locator("form[aria-label='Create account form']");
        await Expect(invitedForm).ToBeVisibleAsync();
        await Expect(invitedForm.Locator("input[formcontrolname='email']"))
            .ToHaveValueAsync("family@example.com");

        await invitedForm.Locator("input[formcontrolname='username']").FillAsync("familymember");
        await invitedForm.Locator("input[formcontrolname='password']").FillAsync("AppSecret123!");
        await invitedForm
            .Locator("input[formcontrolname='confirmPassword']")
            .FillAsync("AppSecret123!");
        await invitedForm.Locator("button[type='submit']").ClickAsync();

        await Expect(strangerPage)
            .ToHaveURLAsync(new Regex(".*/recipes.*"), new() { Timeout = 15000 });

        // Invited user must NOT see Admin-only Users menu item or Users tab
        await strangerPage.Locator("button.user-profile-btn").ClickAsync();
        await Expect(strangerPage.GetByTestId("users-menu-item")).ToHaveCountAsync(0);
        await strangerPage
            .Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();
        var memberDialog = strangerPage.Locator("app-account-settings-dialog");
        await Expect(memberDialog).ToBeVisibleAsync();
        await Expect(memberDialog.Locator(".mat-mdc-tab", new() { HasText = "Users" }))
            .ToHaveCountAsync(0);

        // 5. Admin refreshes Users panel, sees familymember, promotes role to Admin & back to User, and checks 360px overflow
        await accountDialog.Locator("button.close-btn").ClickAsync();
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.GetByTestId("users-menu-item").ClickAsync();

        await Expect(usersPanel.GetByTestId("managed-user-row-familymember")).ToBeVisibleAsync();
        var memberRoleSelect = usersPanel.GetByTestId("user-role-select-familymember");
        await memberRoleSelect.ClickAsync();
        await Page.Locator(".cdk-overlay-pane mat-option", new() { HasText = "Admin" })
            .ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-pane mat-option")).ToHaveCountAsync(0);
        await Expect(memberRoleSelect).ToHaveAttributeAsync("aria-disabled", "false");
        await Expect(memberRoleSelect).ToContainTextAsync("Admin");
        await Expect(
                Page.Locator(
                    "mat-snack-bar-container",
                    new() { HasText = "Updated familymember role to Admin" }
                )
            )
            .ToBeVisibleAsync();

        // Demote back to User (after overlay has completely closed)
        await memberRoleSelect.ClickAsync();
        var userOption = Page.Locator(".cdk-overlay-pane mat-option", new() { HasText = "User" });
        await Expect(userOption).ToBeVisibleAsync();
        await userOption.ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-pane mat-option")).ToHaveCountAsync(0);
        await Expect(memberRoleSelect).ToContainTextAsync("User");
        await Expect(
                Page.Locator(
                    "mat-snack-bar-container",
                    new() { HasText = "Updated familymember role to User" }
                )
            )
            .ToBeVisibleAsync();

        // Verify Users dialog layout at 360px mobile viewport has zero horizontal overflow
        await Page.SetViewportSizeAsync(360, 800);
        var dialogHasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            dialogHasOverflow,
            "Users management view must not overflow at 360px width."
        );

        // 6. Third visitor attempting to reuse the same invite link sees error banner and blocked signup
        var (_, thirdPage) = await CreateIsolatedPageAsync("third-visitor");
        await thirdPage.GotoAsync(inviteUrl);
        await Expect(thirdPage.Locator(".error-banner"))
            .ToContainTextAsync("invalid, expired, or has already been used");
        await Expect(thirdPage.Locator("form[aria-label='Create account form']"))
            .ToHaveCountAsync(0);
    }
}
