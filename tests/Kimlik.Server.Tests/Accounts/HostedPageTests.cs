using System.Text.RegularExpressions;
using Kimlik.Server.Tests.Oidc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Kimlik.Server.Tests.Accounts;

public sealed class HostedPageTests(KimlikServerFixture server)
{
    [Fact]
    public async Task Pages_FollowTheBrowserLanguage()
    {
        using var browser = new Browser(server, acceptLanguage: "tr-TR,tr;q=0.9");

        var page = await browser.GetPageAsync("/signin");

        page.Document.DocumentElement.GetAttribute("lang").ShouldBe("tr");
        page.Text.ShouldContain("Giriş yap");
        page.Document.Source.Text.ShouldContain("Giriş yap", customMessage: "Non-Latin text is written as UTF-8, not as numeric entities.");
    }

    [Fact]
    public async Task UiLocales_OfTheAuthorizationRequest_WinsOverTheBrowserLanguage()
    {
        var client = await server.CreateWebClientAsync();
        using var browser = new Browser(server, acceptLanguage: "en");

        using var challenge = await browser.GetAsync(new AuthorizationRequest(client.ClientId).Url + "&ui_locales=tr");
        var page = await browser.GetPageAsync(challenge.Headers.Location!.ToString());

        page.Text.ShouldContain("Tekrar hoş geldiniz.");
    }

    [Fact]
    public async Task UiLocales_AndTheWayBackToTheApp_StayThroughSignUp()
    {
        var client = await server.CreateWebClientAsync();
        using var browser = new Browser(server, acceptLanguage: "en");
        var signUp = await StartAsync(browser, new AuthorizationRequest(client.ClientId) { Prompt = "create", Extra = new Dictionary<string, string> { ["ui_locales"] = "tr" } });

        using var signedUp = await browser.SubmitAsync(signUp, new Dictionary<string, string>
        {
            ["Input.Email"] = $"new-{Guid.NewGuid():N}@example.com",
            ["Input.Password"] = TestUsers.Password,
        });
        var checkEmail = await browser.GetPageAsync(signedUp.Headers.Location!.ToString());

        checkEmail.Text.ShouldContain("Gelen kutunuzu kontrol edin");
        await ShouldLeadBackAsync(browser, checkEmail, "/signin", "Tekrar hoş geldiniz.");
        await ShouldLeadBackAsync(browser, checkEmail, "/verify-email/resend", "Doğrulama e-postasını yeniden gönder");
    }

    [Fact]
    public async Task UiLocales_AndTheWayBackToTheApp_StayThroughAPasswordReset()
    {
        var client = await server.CreateWebClientAsync();
        using var browser = new Browser(server, acceptLanguage: "en");
        var signIn = await StartAsync(browser, new AuthorizationRequest(client.ClientId) { Extra = new Dictionary<string, string> { ["ui_locales"] = "tr" } });

        var forgotten = await ShouldLeadBackAsync(browser, signIn, "/forgot-password", "Şifrenizi sıfırlayın");
        await ShouldLeadBackAsync(browser, forgotten, "/signin", "Tekrar hoş geldiniz.");

        using var sent = await browser.SubmitAsync(forgotten, new Dictionary<string, string> { ["Input.Email"] = $"nobody-{Guid.NewGuid():N}@example.com" });
        await ShouldLeadBackAsync(browser, await Browser.ReadPageAsync(sent), "/signin", "Tekrar hoş geldiniz.");
    }

    [Fact]
    public async Task Pages_SendAStrictContentSecurityPolicy()
    {
        using var browser = new Browser(server);

        using var response = await browser.GetAsync("/signup");

        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        policy.ShouldContain("script-src 'none'");
        policy.ShouldContain("frame-ancestors 'none'");
        policy.ShouldMatch("style-src 'self' 'nonce-[A-Za-z0-9+/=]+'");
        response.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
    }

    [Fact]
    public async Task OnlyPagesThatNeedIt_RunScripts_WithTheRequestsNonce()
    {
        using var browser = new Browser(server);

        using var signIn = await browser.GetAsync("/signin");
        using var signUp = await browser.GetAsync("/signup");

        var policy = signIn.Headers.GetValues("Content-Security-Policy").Single();
        var nonce = Regex.Match(policy, "script-src 'nonce-([A-Za-z0-9+/=]+)'");
        nonce.Success.ShouldBeTrue();
        (await Browser.ReadPageAsync(signIn)).Document.QuerySelector("script[src*=passkeys]")!.GetAttribute("nonce").ShouldBe(nonce.Groups[1].Value);
        signUp.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("script-src 'none'");
    }

    [Fact]
    public async Task Browsers_AreToldToKeepToHttps_WhenKimlikRequiresIt()
    {
        // This host shares the database, so it may send other tests' emails: their links stay on localhost. Browsers are
        // never told to keep localhost to HTTPS, so the request goes to another name.
        await using var kimlik = server.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kimlik:Server:PublicUrl"] = "https://localhost/",
                ["Kimlik:Server:RequireHttps"] = "true",
            })));
        await KimlikServerFixture.WaitUntilReadyAsync(kimlik);
        using var https = kimlik.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://id.example.test/") });

        using var response = await https.GetAsync("/signin", TestContext.Current.CancellationToken);

        response.Headers.GetValues("Strict-Transport-Security").Single().ShouldBe("max-age=31536000");
    }

    /// <summary>Over plain HTTP, as on localhost, a browser would not send a cookie marked <c>Secure</c> back.</summary>
    [Theory]
    [InlineData("https://localhost/", true)]
    [InlineData("http://localhost/", false)]
    public async Task AntiforgeryCookie_IsSecure_WhenTheRequestIs(string baseAddress, bool secure)
    {
        using var client = server.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(baseAddress) });

        using var response = await client.GetAsync("/signin", TestContext.Current.CancellationToken);

        var cookie = response.Headers.GetValues("Set-Cookie").Single(value => value.Contains("Antiforgery", StringComparison.Ordinal));
        cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase).ShouldBe(secure, cookie);
    }

    [Fact]
    public async Task CustomStylesheet_IsLoadedAfterThePagesOwn()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kimlik-{Guid.NewGuid():N}.css");
        await File.WriteAllTextAsync(path, ".card { border-radius: 0; }", TestContext.Current.CancellationToken);
        try
        {
            await using var kimlik = WithStylesheet(path);
            using var browser = new Browser(kimlik);

            var page = await browser.GetPageAsync("/signin");
            var href = page.Document.QuerySelectorAll("link[rel=stylesheet]")[^1].GetAttribute("href")!;
            using var stylesheet = await browser.GetAsync(href);

            href.ShouldStartWith("/branding.css?v=");
            stylesheet.Content.Headers.ContentType!.MediaType.ShouldBe("text/css");
            (await stylesheet.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(".card { border-radius: 0; }");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task MissingStylesheet_StopsKimlikFromStarting()
    {
        await using var kimlik = WithStylesheet(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.css"));

        Should.Throw<OptionsValidationException>(() => kimlik.CreateClient()).Message.ShouldContain("StylesheetPath");
    }

    [Fact]
    public async Task PrivacyNotice_IsLinkedInTheLanguageOfThePage()
    {
        await using var kimlik = With("Kimlik:Branding:PrivacyUrl", "https://example.com/privacy?from=id");
        using var browser = new Browser(kimlik, acceptLanguage: "tr");

        var page = await browser.GetPageAsync("/signup");

        var link = page.Document.GetElementById("privacy")!;
        link.TextContent.ShouldBe("Gizlilik");
        link.GetAttribute("href").ShouldBe("https://example.com/privacy?from=id&ui_locales=tr");
    }

    [Theory]
    [InlineData("/reset-password?userId=0198f0a0-0000-7000-8000-000000000001&token=any")]
    [InlineData("/account/password")]
    public async Task NewPasswordNotRepeated_IsAskedFor_InTheLanguageOfThePage(string path)
    {
        using var browser = new Browser(server, acceptLanguage: "tr");
        var user = await server.CreateUserAsync();
        (await browser.SignInAsync(user.Email, user.Password)).Dispose();

        using var submitted = await browser.SubmitAsync(await browser.GetPageAsync(path), new Dictionary<string, string>
        {
            ["Input.CurrentPassword"] = user.Password,
            ["Input.Password"] = "a brand new passphrase",
        });

        var page = await Browser.ReadPageAsync(submitted);
        page.Document.QuerySelector("[data-valmsg-for='Input.ConfirmPassword']")!.TextContent.ShouldBe("Aynı şifreyi iki kez girin.");
    }

    [Theory]
    [InlineData("PrivacyUrl")]
    [InlineData("HomeUrl")]
    public async Task LinkThatIsNotAWebAddress_StopsKimlikFromStarting(string setting)
    {
        await using var kimlik = With($"Kimlik:Branding:{setting}", "javascript:alert(1)");

        Should.Throw<OptionsValidationException>(() => kimlik.CreateClient()).Message.ShouldContain(setting);
    }

    [Fact]
    public async Task AccountPage_LinksBackToTheApplication()
    {
        await using var kimlik = With("Kimlik:Branding:HomeUrl", "https://example.com/account");
        using var browser = new Browser(kimlik);
        var user = await server.CreateUserAsync();
        (await browser.SignInAsync(user.Email, user.Password)).Dispose();

        var page = await browser.GetPageAsync("/account");

        var link = page.Document.GetElementById("home")!;
        link.TextContent.ShouldBe("Back to Kimlik");
        link.GetAttribute("href").ShouldBe("https://example.com/account?ui_locales=en");
    }

    private WebApplicationFactory<Program> WithStylesheet(string path) => With("Kimlik:Branding:StylesheetPath", path);

    private WebApplicationFactory<Program> With(string setting, string value) =>
        server.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { [setting] = value })));

    private static async Task<WebPage> StartAsync(Browser browser, AuthorizationRequest request)
    {
        using var challenge = await browser.GetAsync(request.Url);
        return await browser.GetPageAsync(challenge.Headers.Location!.ToString());
    }

    /// <summary>Follows the page's link to <paramref name="path"/>, which has to carry the authorization request along.</summary>
    private static async Task<WebPage> ShouldLeadBackAsync(Browser browser, WebPage page, string path, string text)
    {
        var link = page.Document.QuerySelector($"main a[href^='{path}?']").ShouldNotBeNull().GetAttribute("href")!;
        link.ShouldContain("returnUrl=%2Fconnect%2Fauthorize");

        var next = await browser.GetPageAsync(link);
        next.Text.ShouldContain(text);
        return next;
    }
}
