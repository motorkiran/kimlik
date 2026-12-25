using Kimlik.Application.Accounts;
using Kimlik.Domain.Users;
using Kimlik.Server.Hosting;
using Kimlik.Server.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Kimlik.Server.Pages;

/// <summary>
/// Shown after a code sent by email signed somebody in to an account whose address nobody had verified, once what the
/// account signed in with before is gone (<see cref="AddressOwnership"/>): it says so, and offers to choose a password.
/// People who had signed up with a password themselves choose it here again.
/// </summary>
[Authorize]
[NotWhileImpersonating]
public sealed class SignInNewPasswordModel(
    UserManager<User> userManager,
    MyAccount account,
    SignInFlow signInFlow,
    RequestThrottle throttle,
    AccountErrorMessages errorMessages,
    IOptionsMonitor<AccountOptions> accounts,
    TimeProvider timeProvider,
    IStringLocalizer<SharedResource> localizer) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public NewPasswordInput Input { get; set; } = new();

    public string ContinueUrl => AccountLinks.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/";

    public int PasswordMinimumLength => accounts.CurrentValue.PasswordMinimumLength;

    public async Task<IActionResult> OnGetAsync() => await UserToAskAsync() is null ? LocalRedirect(ContinueUrl) : Page();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (await UserToAskAsync() is not { } user)
        {
            return LocalRedirect(ContinueUrl);
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (!throttle.TryAcquire(ThrottledAction.SignIn, HttpContext))
        {
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            ModelState.AddModelError(string.Empty, localizer["Too many attempts. Wait a minute and try again."]);
            return Page();
        }

        var added = await account.AddPasswordAsync(user.Id, Input.Password, cancellationToken);
        if (added.IsFailure)
        {
            ModelState.AddModelError(errorMessages.FieldFor(added.Error), errorMessages.For(added.Error));
            return Page();
        }

        // Setting a password updates the security stamp.
        await signInFlow.RenewAsync();
        return LocalRedirect(ContinueUrl);
    }

    /// <summary>The user, while they have no password and signed in recently; a stolen session must not set one.</summary>
    private async Task<User?> UserToAskAsync() =>
        SignInFlow.SignedInRecently(await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme), timeProvider.GetUtcNow())
        && await userManager.GetUserAsync(User) is { } user && !await userManager.HasPasswordAsync(user)
            ? user
            : null;
}
