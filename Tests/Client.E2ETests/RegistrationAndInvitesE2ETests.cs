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

        // 3. Admin opens User Invites via user menu and creates an invite link
        await Page.Locator("button.user-profile-btn").ClickAsync();
        var invitesMenuItem = Page.GetByTestId("user-invites-menu-item");
        await Expect(invitesMenuItem).ToBeVisibleAsync();
        await invitesMenuItem.ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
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

        // Invited user must NOT see Admin-only User Invites menu item or Invites tab
        await strangerPage.Locator("button.user-profile-btn").ClickAsync();
        await Expect(strangerPage.GetByTestId("user-invites-menu-item")).ToHaveCountAsync(0);
        await strangerPage
            .Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();
        var memberDialog = strangerPage.Locator("app-account-settings-dialog");
        await Expect(memberDialog).ToBeVisibleAsync();
        await Expect(memberDialog.Locator(".mat-mdc-tab", new() { HasText = "Invites" }))
            .ToHaveCountAsync(0);

        // 5. Third visitor attempting to reuse the same invite link sees error banner and blocked signup
        var (_, thirdPage) = await CreateIsolatedPageAsync("third-visitor");
        await thirdPage.GotoAsync(inviteUrl);
        await Expect(thirdPage.Locator(".error-banner"))
            .ToContainTextAsync("invalid, expired, or has already been used");
        await Expect(thirdPage.Locator("form[aria-label='Create account form']"))
            .ToHaveCountAsync(0);
    }
}
