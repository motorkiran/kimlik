using Kimlik.Domain.Users;
using Kimlik.Server.Oidc;
using Kimlik.Server.Tests.Mfa;
using Kimlik.Server.Tests.Oidc;
using Kimlik.Server.Tests.Passkeys;
using Kimlik.Server.Tests.SocialLogin;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kimlik.Server.Tests.Accounts;

/// <summary>
/// Adding a way to sign in takes a recent sign-in, so that a stolen session cannot turn into lasting access. Each test posts
/// a form that was opened in time, since a page that hides its form stops nobody.
/// </summary>
public sealed class RecentSignInTests(KimlikServerFixture server)
{
    private const string NewPassword = "a password of my own";
    private const string StepUpUrl = "/signin/step-up?returnUrl=%2Faccount%2Fpasskeys";

    private readonly ShiftedTimeProvider _clock = new();

    /// <summary>A first password, from the account page or after the owner of an address took the account over.</summary>
    [Theory]
    [InlineData("/account/password")]
    [InlineData("/signin/new-password?returnUrl=%2Faccount")]
    public async Task FirstPassword_TakesARecentSignIn(string url)
    {
        await using var kimlik = await StartAsync();
        var user = await server.CreateUserAsync();
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);
        using var removed = await browser.SubmitAsync(
            await browser.GetPageAsync("/account/password"), new Dictionary<string, string> { ["RemovePassword"] = user.Password }, "#remove-password form");
        var page = await browser.GetPageAsync("/account/password");
        page.Text.ShouldContain("Set a password");

        LongAfterSigningIn();
        using var refused = await browser.SubmitAsync(page, new Dictionary<string, string> { ["Input.Password"] = NewPassword, ["Input.ConfirmPassword"] = NewPassword });

        ShouldAskToSignInAgain(await Browser.ReadPageAsync(refused), "/account/password", "[name='Input.Password']");
        ShouldAskToSignInAgain(await browser.GetPageAsync("/account/password"), "/account/password", "[name='Input.Password']");
        (await HasPasswordAsync(user.Id)).ShouldBeFalse();
    }

    [Fact]
    public async Task ChangingAPassword_TakesTheCurrentOneInstead()
    {
        await using var kimlik = await StartAsync();
        var user = await server.CreateUserAsync();
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);

        LongAfterSigningIn();
        using var changed = await browser.SubmitAsync(await browser.GetPageAsync("/account/password"), new Dictionary<string, string>
        {
            ["Input.CurrentPassword"] = user.Password,
            ["Input.Password"] = NewPassword,
            ["Input.ConfirmPassword"] = NewPassword,
        });

        (await Browser.ReadPageAsync(changed)).Text.ShouldContain("Your password has been changed.");
    }

    [Fact]
    public async Task Authenticator_TakesARecentSignIn_WhichSigningInAgainIs()
    {
        await using var kimlik = await StartAsync();
        var user = await server.CreateUserAsync();
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);
        var off = await browser.GetPageAsync("/account/two-factor");
        var setUp = await Browser.ReadPageAsync(await browser.SubmitAsync(off, formSelector: "#set-up"));
        var secret = setUp.Document.GetElementById("secret")!.TextContent.Replace(" ", string.Empty, StringComparison.Ordinal);

        LongAfterSigningIn();
        using var refusedCode = await browser.SubmitAsync(setUp, new Dictionary<string, string> { ["Code"] = CodeNow(secret) }, "#confirm");
        ShouldAskToSignInAgain(await Browser.ReadPageAsync(refusedCode), "/account/two-factor", "#secret");
        using var refusedSetUp = await browser.SubmitAsync(off, formSelector: "#set-up");
        ShouldAskToSignInAgain(await Browser.ReadPageAsync(refusedSetUp), "/account/two-factor", "#secret");
        (await IsTwoFactorEnabledAsync(user.Id)).ShouldBeFalse();

        // Signing in again leads back to the page, which goes on.
        var again = await browser.GetPageAsync("/signin?returnUrl=%2Faccount%2Ftwo-factor");
        using var signedIn = await browser.SubmitAsync(again, new Dictionary<string, string> { ["Input.Email"] = user.Email, ["Input.Password"] = user.Password });
        var page = await browser.GetPageAsync(signedIn.Headers.Location!.OriginalString);
        var newSetUp = await Browser.ReadPageAsync(await browser.SubmitAsync(page, formSelector: "#set-up"));
        secret = newSetUp.Document.GetElementById("secret")!.TextContent.Replace(" ", string.Empty, StringComparison.Ordinal);
        using var confirmed = await browser.SubmitAsync(newSetUp, new Dictionary<string, string> { ["Code"] = CodeNow(secret) }, "#confirm");
        (await IsTwoFactorEnabledAsync(user.Id)).ShouldBeTrue();
    }

    [Fact]
    public async Task ConnectingAnAccount_TakesARecentSignIn()
    {
        await using var provider = await TestProvider.StartAsync(server.WithShiftedClock(_clock));
        var user = await server.CreateUserAsync();
        using var browser = new Browser(provider.Kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);
        var logins = await browser.GetPageAsync("/account/logins");

        LongAfterSigningIn();
        using var refused = await browser.SubmitAsync(logins, formSelector: "li[data-provider='test'] form");

        ShouldAskToSignInAgain(await Browser.ReadPageAsync(refused), "/account/logins", "li[data-provider='test'] form");
    }

    [Fact]
    public async Task ConnectingAnAccountDuringSignIn_TakesARecentSignIn()
    {
        await using var provider = await TestProvider.StartAsync(server.WithShiftedClock(_clock));
        var user = await server.CreateUserAsync();
        var profile = TestProfile.New();
        using var browser = new Browser(provider.Kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);

        // The account at the provider waits for ten minutes too, so the person comes to it late in the session.
        _clock.Offset = TimeSpan.FromMinutes(6);
        var signInPage = await browser.GetPageAsync("/signin");
        using var toProvider = await browser.SubmitAsync(signInPage, formSelector: "form[action^='/signin/external']");
        using var offered = await provider.SignInAsync(browser, toProvider, profile);
        var link = await browser.GetPageAsync(offered.Headers.Location!.OriginalString);

        LongAfterSigningIn();
        using var refused = await browser.SubmitAsync(link, formSelector: "#connect");

        (await LoginsAsync(user.Id)).ShouldBe(0);
        var page = await Browser.ReadPageAsync(refused);
        page.Document.QuerySelector("#connect").ShouldBeNull();
        page.Document.QuerySelector("#sign-in-again").ShouldNotBeNull();

        // The account at the provider still waits while the person signs in again.
        var again = await browser.GetPageAsync(page.Document.QuerySelector("a.button")!.GetAttribute("href")!);
        using var signedIn = await browser.SubmitAsync(again, new Dictionary<string, string> { ["Input.Email"] = user.Email, ["Input.Password"] = user.Password });
        using var connected = await browser.SubmitAsync(await browser.GetPageAsync(signedIn.Headers.Location!.OriginalString), formSelector: "#connect");
        (await LoginsAsync(user.Id)).ShouldBe(1);
    }

    /// <summary>
    /// Setting up a second factor on the way to a page or an app that needs one starts the session anew, so it takes a recent
    /// sign-in like the account page does.
    /// </summary>
    [Fact]
    public async Task AuthenticatorForAPageThatNeedsOne_TakesARecentSignIn()
    {
        await using var kimlik = await StartAsync();
        var user = await server.CreateUserAsync();
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);

        LongAfterSigningIn();
        using var refused = await browser.GetAsync(StepUpUrl);

        // Signing in again leads back to the step-up, which goes on.
        PathOf(refused).ShouldBe("/signin");
        PathOf(await SignInAgainAsync(browser, refused, user)).ShouldBe("/signin/set-up-two-factor");
    }

    [Fact]
    public async Task AuthenticatorForAnAppThatNeedsOne_TakesARecentSignIn()
    {
        await using var kimlik = await StartAsync();
        var user = await server.CreateUserAsync();
        var client = await server.CreateWebClientAsync();
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);
        var request = new AuthorizationRequest(client.ClientId) { AcrValues = AuthenticationContexts.MultiFactor };

        LongAfterSigningIn();
        using var refused = await browser.GetAsync(request.Url);

        PathOf(refused).ShouldBe("/signin");
        PathOf(await SignInAgainAsync(browser, refused, user)).ShouldBe("/signin/set-up-two-factor");
    }

    [Fact]
    public async Task AuthenticatorForAnAppThatNeedsOne_StartsInTheLoginApp_WhereThereIsOne()
    {
        await using var kimlik = server.WithShiftedClock(_clock).WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Kimlik:Interactions:LoginUrl"] = "https://login.example.test/sign-in" })));
        await KimlikServerFixture.WaitUntilReadyAsync(kimlik);
        var user = await server.CreateUserAsync();
        var client = await server.CreateWebClientAsync();
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);

        LongAfterSigningIn();
        using var refused = await browser.GetAsync(new AuthorizationRequest(client.ClientId) { AcrValues = AuthenticationContexts.MultiFactor }.Url);

        refused.Headers.Location!.Host.ShouldBe("login.example.test");
    }

    /// <summary>A trusted browser counts as the second factor, but proves nothing about who uses it now.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrustedBrowser_DoesNotMakeTheSignInRecentAgain(bool forAnApp)
    {
        await using var kimlik = await StartAsync();
        var user = await server.CreateUserAsync();
        var client = await server.CreateWebClientAsync();
        using var authenticator = new SoftwareAuthenticator();
        using var browser = new Browser(kimlik);
        using var signIn = await browser.SignInAsync(user.Email, user.Password);
        await browser.AddPasskeyAsync(authenticator);
        using var toPasskey = await browser.GetAsync(StepUpUrl);
        using var trusted = await browser.RunPasskeyFormAsync(
            await browser.GetPageAsync(toPasskey.Headers.Location!.OriginalString),
            "form",
            options => authenticator.Get(options),
            new Dictionary<string, string> { ["Input.TrustBrowser"] = "true" },
            "#passkey-verify");
        using var withPasswordAlone = await browser.SignInAsync(user.Email, user.Password);

        LongAfterSigningIn();
        using var steppedUp = await browser.GetAsync(
            forAnApp ? new AuthorizationRequest(client.ClientId) { AcrValues = AuthenticationContexts.MultiFactor }.Url : StepUpUrl);

        PathOf(steppedUp).ShouldBe(forAnApp ? "/connect/authorize" : "/account/passkeys");
        ShouldAskToSignInAgain(await browser.GetPageAsync("/account/passkeys"), "/account/passkeys", "#add-passkey");
    }

    private async Task<WebApplicationFactory<Program>> StartAsync()
    {
        var kimlik = server.WithShiftedClock(_clock);
        await KimlikServerFixture.WaitUntilReadyAsync(kimlik);
        return kimlik;
    }

    private void LongAfterSigningIn() => _clock.Offset = TimeSpan.FromMinutes(11);

    private string CodeNow(string secret) => TotpCodes.At(secret, _clock.GetUtcNow());

    private static string PathOf(HttpResponseMessage redirect) => new Uri(new Uri("http://localhost"), redirect.Headers.Location!).AbsolutePath;

    /// <summary>Signs in on the page a redirect leads to, and follows where that leads.</summary>
    private static async Task<HttpResponseMessage> SignInAgainAsync(Browser browser, HttpResponseMessage redirect, TestUser user)
    {
        using var signedIn = await browser.SubmitAsync(
            await browser.GetPageAsync(redirect.Headers.Location!.OriginalString),
            new Dictionary<string, string> { ["Input.Email"] = user.Email, ["Input.Password"] = user.Password });
        return await browser.GetAsync(signedIn.Headers.Location!.OriginalString);
    }

    private static void ShouldAskToSignInAgain(WebPage page, string returnUrl, string hidden)
    {
        page.Document.QuerySelector("#sign-in-again").ShouldNotBeNull();
        page.Document.QuerySelector("a.button")!.GetAttribute("href").ShouldBe($"/signin?returnUrl={Uri.EscapeDataString(returnUrl)}");
        page.Document.QuerySelector(hidden).ShouldBeNull();
    }

    private Task<bool> HasPasswordAsync(Guid userId) =>
        WithUserAsync(userId, (users, user) => users.HasPasswordAsync(user));

    private Task<bool> IsTwoFactorEnabledAsync(Guid userId) =>
        WithUserAsync(userId, (_, user) => Task.FromResult(user.TwoFactorEnabled));

    private Task<int> LoginsAsync(Guid userId) =>
        WithUserAsync(userId, async (users, user) => (await users.GetLoginsAsync(user)).Count);

    private Task<T> WithUserAsync<T>(Guid userId, Func<UserManager<User>, User, Task<T>> read) => server.WithServicesAsync(async services =>
    {
        var users = services.GetRequiredService<UserManager<User>>();
        return await read(users, (await users.FindByIdAsync(userId.ToString()))!);
    });
}
