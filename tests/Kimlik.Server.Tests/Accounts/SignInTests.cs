using System.Net;
using Kimlik.Domain.Auditing;
using Kimlik.Server.Tests.Api;
using Microsoft.EntityFrameworkCore;

namespace Kimlik.Server.Tests.Accounts;

public sealed class SignInTests(KimlikServerFixture server)
{
    private static readonly string OverlongEmail = $"{new string('a', 260)}@example.com";

    [Fact]
    public async Task CorrectPassword_SignsIn_AndIsAudited()
    {
        var user = await server.CreateUserAsync();
        using var browser = new Browser(server);

        using var response = await browser.SignInAsync(user.Email, user.Password);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldBe("/");
        (await AuditActionsForAsync(user)).ShouldContain(AuditActions.UserSignedIn);
        (await server.QueryDatabaseAsync(context => context.Users.SingleAsync(candidate => candidate.Id == user.Id, TestContext.Current.CancellationToken)))
            .LastSignInAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task WrongPassword_ShowsGenericError_AndIsAudited()
    {
        var user = await server.CreateUserAsync();
        using var browser = new Browser(server);

        var page = await Browser.ReadPageAsync(await browser.SignInAsync(user.Email, "not the password at all"));

        page.Text.ShouldContain("Invalid email or password.");
        (await AuditActionsForAsync(user)).ShouldContain(AuditActions.UserSignInFailed);
    }

    [Fact]
    public async Task UnknownEmail_ShowsTheSameErrorAsWrongPassword()
    {
        using var browser = new Browser(server);

        var page = await Browser.ReadPageAsync(await browser.SignInAsync($"nobody-{Guid.NewGuid():N}@example.com", TestUsers.Password));

        page.Text.ShouldContain("Invalid email or password.");
    }

    /// <summary>Looking up a very long address is costly, so the public forms never do.</summary>
    [Theory]
    [InlineData("/signin")]
    [InlineData("/signin/sso")]
    [InlineData("/forgot-password")]
    [InlineData("/verify-email/resend")]
    public async Task OverlongEmail_IsRefused(string path)
    {
        using var browser = new Browser(server);
        var form = await browser.GetPageAsync(path);

        using var response = await browser.SubmitAsync(
            form, new Dictionary<string, string> { ["Input.Email"] = OverlongEmail, ["Input.Password"] = TestUsers.Password });

        (await Browser.ReadPageAsync(response)).Text.ShouldContain("Use at most 256 characters.");
    }

    [Fact]
    public async Task OverlongEmail_GetsNoCode_AndNoSingleSignOn()
    {
        using var browser = new Browser(server);
        var form = await browser.GetPageAsync("/signin");
        var values = new Dictionary<string, string> { ["Input.Email"] = OverlongEmail };

        using var code = await browser.SubmitAsync(form, values, action: "/signin?handler=EmailCode");
        using var singleSignOn = await browser.SubmitAsync(form, values, action: "/signin?handler=Sso");

        (await Browser.ReadPageAsync(code)).Text.ShouldContain("Enter a valid email address.");
        singleSignOn.Headers.Location!.OriginalString.ShouldBe("/signin/sso", customMessage: "The page that asks for an address.");
    }

    [Fact]
    public async Task RepeatedFailures_LockTheAccount_EvenForTheRightPassword()
    {
        var user = await server.CreateUserAsync();
        using var browser = new Browser(server);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failed = await browser.SignInAsync(user.Email, "not the password at all");
        }

        // Locked accounts answer like unknown ones, whatever the password, so the lockout reveals no account.
        using var refused = await browser.SignInAsync(user.Email, user.Password);
        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Browser.ReadPageAsync(refused)).Text.ShouldContain("Invalid email or password.");
    }

    [Fact]
    public async Task UnverifiedEmail_CannotSignIn()
    {
        var user = await server.CreateUserAsync(emailConfirmed: false);
        using var browser = new Browser(server);

        var page = await Browser.ReadPageAsync(await browser.SignInAsync(user.Email, user.Password));

        page.Text.ShouldContain("Confirm your email address before signing in.");
    }

    [Fact]
    public async Task UnverifiedEmail_IsOnlyMentionedToWhoeverKnowsThePassword()
    {
        var user = await server.CreateUserAsync(emailConfirmed: false);
        using var browser = new Browser(server);

        var page = await Browser.ReadPageAsync(await browser.SignInAsync(user.Email, "not the password at all"));

        page.Text.ShouldContain("Invalid email or password.");
        page.Text.ShouldNotContain("Confirm your email address");
    }

    [Fact]
    public async Task SuspendedAccount_AnswersLikeAnUnknownOne()
    {
        var user = await server.CreateUserAsync();
        using var admin = await server.CreateApiClientAsync();
        using var suspended = await admin.Http.PostAsync($"/api/v1/users/{user.Id}/suspend");
        using var browser = new Browser(server);

        var page = await Browser.ReadPageAsync(await browser.SignInAsync(user.Email, user.Password));

        page.Text.ShouldContain("Invalid email or password.");
    }

    [Theory]
    [InlineData("https://attacker.example/")]
    [InlineData("//attacker.example/")]
    [InlineData("/\\attacker.example/")]
    [InlineData("/\t/attacker.example/")]
    [InlineData("/\n/attacker.example/")]
    public async Task ReturnUrl_ToAnotherSite_IsIgnored(string returnUrl)
    {
        var user = await server.CreateUserAsync();
        using var browser = new Browser(server);

        using var response = await browser.SignInAsync(user.Email, user.Password, returnUrl);

        response.Headers.Location!.ToString().ShouldBe("/");
    }

    private Task<List<string>> AuditActionsForAsync(TestUser user) =>
        server.QueryDatabaseAsync(context => context.AuditEvents
            .Where(auditEvent => auditEvent.SubjectId == user.Id.ToString())
            .Select(auditEvent => auditEvent.Action)
            .ToListAsync(TestContext.Current.CancellationToken));
}
