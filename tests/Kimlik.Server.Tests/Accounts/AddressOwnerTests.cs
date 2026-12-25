using System.Net;
using System.Text.RegularExpressions;
using Kimlik.Contracts.Management;
using Kimlik.Domain.Auditing;
using Kimlik.Domain.Users;
using Kimlik.Server.Tests.Api;
using Kimlik.Server.Tests.Mfa;
using Kimlik.Server.Tests.Oidc;
using Kimlik.Server.Tests.Organizations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kimlik.Server.Tests.Accounts;

/// <summary>
/// The first proof that somebody owns the address of an account hands them the account, without the ways to sign in
/// that whoever registered the address had set.
/// </summary>
public sealed partial class AddressOwnerTests(KimlikServerFixture server)
{
    private const string NewPassword = "a brand new passphrase";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EmailCode_LeavesNoEarlierWayToSignIn_OnAnUnverifiedAccount()
    {
        var user = await server.CreateUserAsync(emailConfirmed: false);
        var apiKeyId = await GiveEveryCredentialAsync(user.Id);
        using var owner = new Browser(server);

        using var signedIn = await SignInWithCodeAsync(owner, user.Email);

        signedIn.Headers.Location!.OriginalString.ShouldBe("/signin/new-password?returnUrl=%2F");
        var left = await CredentialsAsync(user.Id);
        left.ShouldBe(new Credentials(EmailConfirmed: true, Password: false, Logins: 0, Passkeys: 0, TwoFactor: false, PhoneNumber: null));
        (await server.QueryDatabaseAsync(context => context.ApiKeys.Where(key => key.Id == apiKeyId).Select(key => key.RevokedAt).SingleAsync(CancellationToken)))
            .ShouldNotBeNull();

        using var earlier = new Browser(server);
        (await Browser.ReadPageAsync(await earlier.SignInAsync(user.Email, user.Password))).Text.ShouldContain("Invalid email or password.");
        var recorded = await server.QueryDatabaseAsync(context => context.AuditEvents
            .Where(entry => entry.SubjectId == user.Id.ToString()).Select(entry => entry.Action).ToListAsync(CancellationToken));
        recorded.ShouldContain(AuditActions.UserPasswordRemoved);
        recorded.ShouldContain(AuditActions.UserEmailVerified);
    }

    [Fact]
    public async Task OwnerOfTheAddress_LearnsWhatWasRemoved_AndChoosesANewPassword()
    {
        var user = await server.CreateUserAsync(emailConfirmed: false);
        var client = await server.CreateWebClientAsync();
        var request = new AuthorizationRequest(client.ClientId);
        using var owner = new Browser(server);
        using var signedIn = await SignInWithCodeAsync(owner, user.Email, request.Url);

        var page = await owner.GetPageAsync(signedIn.Headers.Location!.OriginalString);
        page.Text.ShouldContain("we removed the password");
        page.Document.QuerySelector("#skip")!.GetAttribute("href").ShouldBe(request.Url);
        using var chosen = await owner.SubmitAsync(page, new Dictionary<string, string>
        {
            ["Input.Password"] = NewPassword,
            ["Input.ConfirmPassword"] = NewPassword,
        });

        chosen.Headers.Location!.OriginalString.ShouldBe(request.Url);
        using var callback = await owner.FollowAsync(chosen);
        AuthorizationRequest.ReadCallback(callback).ShouldContainKey("code");
        using var again = new Browser(server);
        (await again.SignInAsync(user.Email, NewPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        // With a password, there is nothing left to choose.
        using var done = await owner.GetAsync("/signin/new-password?returnUrl=%2Faccount");
        done.Headers.Location!.OriginalString.ShouldBe("/account");
    }

    /// <summary>The offer speaks of the password, which is gone, and a passkey added first would seem to be removed with it.</summary>
    [Fact]
    public async Task OwnerOfTheAddress_LearnsWhatWasRemoved_BeforeAPasskeyIsOffered()
    {
        var user = await server.CreateUserAsync(emailConfirmed: false, passkeyOffered: false);
        using var owner = new Browser(server);

        using var signedIn = await SignInWithCodeAsync(owner, user.Email);
        signedIn.Headers.Location!.OriginalString.ShouldBe("/signin/new-password?returnUrl=%2F");
        using var chosen = await owner.SubmitAsync(await owner.GetPageAsync(signedIn.Headers.Location.OriginalString), new Dictionary<string, string>
        {
            ["Input.Password"] = NewPassword,
            ["Input.ConfirmPassword"] = NewPassword,
        });

        chosen.Headers.Location!.OriginalString.ShouldBe("/signin/passkey?returnUrl=%2F");
    }

    [Fact]
    public async Task PasswordReset_LeavesOnlyTheNewPassword_OnAnUnverifiedAccount()
    {
        var user = await server.CreateUserAsync(emailConfirmed: false);
        await GiveEveryCredentialAsync(user.Id);

        await ResetPasswordAsync(user.Email);

        (await CredentialsAsync(user.Id)).ShouldBe(
            new Credentials(EmailConfirmed: true, Password: true, Logins: 0, Passkeys: 0, TwoFactor: false, PhoneNumber: null));
        using var owner = new Browser(server);
        (await owner.SignInAsync(user.Email, NewPassword)).Headers.Location!.OriginalString.ShouldBe("/");
    }

    [Fact]
    public async Task VerifiedAccount_KeepsItsCredentials_ThroughACodeAndAReset()
    {
        var user = await server.CreateUserAsync();
        await GiveEveryCredentialAsync(user.Id);
        var before = await CredentialsAsync(user.Id);
        using var browser = new Browser(server);

        // The second factor still follows, or whoever reads the inbox could take the account without it.
        using var signedIn = await SignInWithCodeAsync(browser, user.Email);
        signedIn.Headers.Location!.OriginalString.ShouldStartWith("/signin/two-factor");
        await ResetPasswordAsync(user.Email);

        (await CredentialsAsync(user.Id)).ShouldBe(before);
    }

    [Fact]
    public async Task EarlierSession_GetsNoTokens_AndAddsNoCredential_OnceTheOwnerSignedIn()
    {
        await using var kimlik = await WithUnverifiedSignInAsync();
        var user = await server.CreateUserAsync(emailConfirmed: false);
        var client = await server.CreateWebClientAsync();
        using var earlier = new Browser(kimlik);
        using var earlierSignIn = await earlier.SignInAsync(user.Email, user.Password);
        var password = await earlier.GetPageAsync("/account/password");

        using var owner = new Browser(kimlik);
        using var signedIn = await SignInWithCodeAsync(owner, user.Email);
        signedIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        // The session cookie is only checked every few minutes, which is long enough to plant a credential.
        using var planted = await earlier.SubmitAsync(password, new Dictionary<string, string>
        {
            ["Input.Password"] = NewPassword,
            ["Input.ConfirmPassword"] = NewPassword,
        });
        (await CredentialsAsync(user.Id)).Password.ShouldBeFalse();
        planted.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        planted.Headers.Location!.AbsolutePath.ShouldBe("/signin");
        using var tokens = await earlier.GetAsync(new AuthorizationRequest(client.ClientId).Url);
        tokens.Headers.Location!.AbsolutePath.ShouldBe("/signin");
    }

    [Fact]
    public async Task ResetPassword_EndsBrowserSessions_BeforeTheyGetMoreTokens()
    {
        var user = await server.CreateUserAsync();
        var client = await server.CreateWebClientAsync();
        using var elsewhere = new Browser(server);
        using var signIn = await elsewhere.SignInAsync(user.Email, user.Password);

        await ResetPasswordAsync(user.Email);

        using var refused = await elsewhere.GetAsync(new AuthorizationRequest(client.ClientId).Url);
        refused.Headers.Location!.AbsolutePath.ShouldBe("/signin");
    }

    [Fact]
    public async Task EarlierSignIn_WaitingForItsSecondFactor_DoesNotOutlastTheOwnersSignIn()
    {
        await using var kimlik = await WithUnverifiedSignInAsync(new() { ["Kimlik:Mfa:RequireForEveryone"] = "true" });
        var user = await server.CreateUserAsync(emailConfirmed: false);
        using var earlier = new Browser(kimlik);
        using var waiting = await earlier.SignInAsync(user.Email, user.Password);
        waiting.Headers.Location!.OriginalString.ShouldStartWith("/signin/set-up-two-factor");
        var setUp = await earlier.GetPageAsync(waiting.Headers.Location.OriginalString);

        // Showing the key again goes on with the same sign-in.
        (await earlier.GetPageAsync(waiting.Headers.Location.OriginalString)).Document.QuerySelector("#secret")!.TextContent
            .ShouldBe(setUp.Document.QuerySelector("#secret")!.TextContent);

        using var owner = new Browser(kimlik);
        using var signedIn = await SignInWithCodeAsync(owner, user.Email);
        signedIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        using var refused = await earlier.GetAsync(waiting.Headers.Location.OriginalString);
        refused.Headers.Location!.OriginalString.ShouldStartWith("/signin?");
    }

    [Fact]
    public async Task Invitation_KeepsThePasswordOfThePersonWhoSignedInWithIt()
    {
        await using var kimlik = await WithUnverifiedSignInAsync();
        var user = await server.CreateUserAsync(emailConfirmed: false);
        var organization = await server.CreateOrganizationAsync();
        using var api = await server.CreateApiClientAsync();
        using var invited = await api.Http.PostJsonAsync(
            $"/api/v1/organizations/{organization.Id}/invitations", new CreateInvitationRequest { Email = user.Email });
        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        var link = CapturingEmailSender.LinkIn(await server.Emails.WaitForAsync(user.Email, "invited to join"));
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);

        using var accepted = await browser.SubmitAsync(await browser.GetPageAsync(link));
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);

        var credentials = await CredentialsAsync(user.Id);
        credentials.EmailConfirmed.ShouldBeTrue();
        credentials.Password.ShouldBeTrue();
    }

    private sealed record Credentials(bool EmailConfirmed, bool Password, int Logins, int Passkeys, bool TwoFactor, string? PhoneNumber);

    /// <summary>Gives the account every way to sign in there is besides its password, and an API key; returns the key's ID.</summary>
    private async Task<Guid> GiveEveryCredentialAsync(Guid userId)
    {
        await server.EnableMfaAsync(userId);
        await server.WithServicesAsync(async services =>
        {
            var users = services.GetRequiredService<UserManager<User>>();
            var user = (await users.FindByIdAsync(userId.ToString()))!;
            (await users.AddLoginAsync(user, new UserLoginInfo("GitHub", $"{Guid.NewGuid():N}", "GitHub"))).Succeeded.ShouldBeTrue();
            var passkey = new UserPasskeyInfo(Guid.NewGuid().ToByteArray(), [1], DateTimeOffset.UtcNow, 0, [], true, false, false, [1], [1]);
            (await users.AddOrUpdatePasskeyAsync(user, passkey)).Succeeded.ShouldBeTrue();
            user.SetVerifiedPhoneNumber($"+90{Random.Shared.NextInt64(100_000_000, 999_999_999)}", DateTimeOffset.UtcNow);
            (await users.UpdateAsync(user)).Succeeded.ShouldBeTrue();
        });
        return await server.QueryDatabaseAsync(async context =>
        {
            var key = Domain.ApiKeys.ApiKey.Create(
                Domain.ApiKeys.ApiKeyOwner.User(userId), "Earlier", [], null, "kmk_earlier", $"{Guid.NewGuid():N}{Guid.NewGuid():N}", userId, DateTimeOffset.UtcNow).Value;
            context.ApiKeys.Add(key);
            await context.SaveChangesAsync(CancellationToken);
            return key.Id;
        });
    }

    private Task<Credentials> CredentialsAsync(Guid userId) => server.WithServicesAsync(async services =>
    {
        var users = services.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(userId.ToString()))!;
        return new Credentials(
            user.EmailConfirmed, await users.HasPasswordAsync(user), (await users.GetLoginsAsync(user)).Count, (await users.GetPasskeysAsync(user)).Count,
            user.TwoFactorEnabled, user.PhoneNumber);
    });

    private async Task<HttpResponseMessage> SignInWithCodeAsync(Browser browser, string email, string returnUrl = "/")
    {
        var page = await browser.GetPageAsync($"/signin?ReturnUrl={Uri.EscapeDataString(returnUrl)}");
        using var asked = await browser.SubmitAsync(
            page, new Dictionary<string, string> { ["Input.Email"] = email }, action: page.Document.QuerySelector("#email-code")!.GetAttribute("formaction"));
        var codePage = await browser.GetPageAsync(asked.Headers.Location!.OriginalString);
        var code = Code().Match((await server.Emails.WaitForAsync(email, "sign-in code")).Subject).Value;
        return await browser.SubmitAsync(codePage, new Dictionary<string, string> { ["Input.Code"] = code });
    }

    private async Task ResetPasswordAsync(string email)
    {
        using var browser = new Browser(server);
        using var sent = await browser.SubmitAsync(await browser.GetPageAsync("/forgot-password"), new Dictionary<string, string> { ["Input.Email"] = email });
        var page = await browser.GetPageAsync(CapturingEmailSender.LinkIn(await server.Emails.WaitForAsync(email, "Reset your Kimlik password")));
        using var reset = await browser.SubmitAsync(page, new Dictionary<string, string>
        {
            ["Input.Password"] = NewPassword,
            ["Input.ConfirmPassword"] = NewPassword,
        });
        (await Browser.ReadPageAsync(reset)).Text.ShouldContain("Your password has been changed.");
    }

    /// <summary>A host that lets people sign in before they verify their address.</summary>
    private async Task<WebApplicationFactory<Program>> WithUnverifiedSignInAsync(Dictionary<string, string>? settings = null)
    {
        var kimlik = server.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Kimlik:Accounts:RequireVerifiedEmail", "false");
            foreach (var (name, value) in settings ?? [])
            {
                builder.UseSetting(name, value);
            }
        });
        await KimlikServerFixture.WaitUntilReadyAsync(kimlik);
        return kimlik;
    }

    [GeneratedRegex(@"\d{6}")]
    private static partial Regex Code();
}
