using System.ComponentModel.DataAnnotations;
using Kimlik.Application.Accounts;
using Kimlik.Application.Captcha;
using Kimlik.Domain.Users;
using Kimlik.Server.Captcha;
using Kimlik.Server.Hosting;
using Kimlik.Server.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;

namespace Kimlik.Server.Pages;

/// <summary>
/// Where people enter the code sent to their address or texted to their number. It looks the same whether an account
/// has them or not; a right code signs them in as a password would, with the second factor next if the account needs
/// one. The link in an emailed code fills the code in, in the browser that asked for it; elsewhere, the page shows the
/// code to enter there. A new code takes the CAPTCHA, as the first one did, which shows once someone asks for one.
/// </summary>
[ShowsCaptcha]
public sealed class SignInCodeModel(
    EmailSignIn emailSignIn,
    PhoneSignIn phoneSignIn,
    PendingSignInCode pendingSignInCode,
    SignInFlow signInFlow,
    CaptchaVerifier captcha,
    RequestThrottle throttle,
    IStringLocalizer<SharedResource> localizer) : PageModel
{
    [BindProperty]
    public SignInCodeInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public SignInCodeChannel Channel { get; private set; }

    /// <summary>The address, or the phone number, the code went to if an account has it.</summary>
    public string? Address { get; private set; }

    public string? Message { get; private set; }

    public string? ErrorMessage { get; private set; }

    /// <summary>Whether the code came filled in, from the link in the email.</summary>
    public bool FilledIn { get; private set; }

    /// <summary>The code of a link opened in another browser than the one that asked for it, to enter there.</summary>
    public string? CodeForAnotherBrowser { get; private set; }

    /// <summary>Whether asking for a new code waits for the CAPTCHA, which then shows.</summary>
    public bool NewCodeNeedsCaptcha { get; private set; }

    public IActionResult OnGet(string? code)
    {
        // Only what a code looks like is shown back.
        code = code is { Length: OneTimeCodes.Length } && code.All(char.IsAsciiDigit) ? code : null;
        if (pendingSignInCode.Read(HttpContext) is not { } pending)
        {
            if (code is null)
            {
                return RedirectToPage("/SignIn", new { ReturnUrl });
            }

            CodeForAnotherBrowser = code;
            return Page();
        }

        Show(pending);
        if (code is not null)
        {
            Input.Code = code;
            FilledIn = true;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (pendingSignInCode.Read(HttpContext) is not { } pending)
        {
            return RedirectToPage("/SignIn", new { ReturnUrl });
        }

        Show(pending);
        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (!throttle.TryAcquire(ThrottledAction.SignIn, HttpContext))
        {
            return TooManyAttempts();
        }

        var returnUrl = AccountLinks.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/";
        var credentialsRemoved = false;
        User user;
        string firstFactor;
        if (pending.Channel == SignInCodeChannel.Sms)
        {
            var verified = await phoneSignIn.VerifyAsync(pending.Address, Input.Code, cancellationToken);
            if (verified.IsFailure)
            {
                return WrongCode();
            }

            (user, firstFactor) = (verified.Value, SignInFlow.SmsMethod);
        }
        else
        {
            var verified = await emailSignIn.VerifyAsync(pending.Address, Input.Code, cancellationToken);
            if (verified.IsFailure)
            {
                return WrongCode();
            }

            (user, firstFactor) = (verified.Value.User, SignInFlow.EmailMethod);
            credentialsRemoved = verified.Value.CredentialsRemoved;
            if (credentialsRemoved)
            {
                // Once signed in, the person learns that the password is gone, and can choose another. A passkey is offered
                // after that, or it would seem to be removed too.
                returnUrl = Url.Page("/SignInNewPassword", new { returnUrl })!;
            }
        }

        pendingSignInCode.End(HttpContext);
        return LocalRedirect(await signInFlow.ContinueAsync(
            user, pending.Persistent, provider: null, returnUrl, cancellationToken, firstFactor, offerPasskey: !credentialsRemoved));
    }

    public async Task<IActionResult> OnPostResendAsync(CancellationToken cancellationToken)
    {
        if (pendingSignInCode.Read(HttpContext) is not { } pending)
        {
            return RedirectToPage("/SignIn", new { ReturnUrl });
        }

        // The code field is not part of asking for a new code.
        ModelState.Clear();
        Show(pending);
        if (!throttle.TryAcquire(ThrottledAction.SignIn, HttpContext))
        {
            return TooManyAttempts();
        }

        if (!await captcha.PassesAsync(CaptchaForm.SignInCode, HttpContext, cancellationToken))
        {
            NewCodeNeedsCaptcha = true;
            ErrorMessage = localizer["Confirm that you are not a robot, then send a new code."];
            return Page();
        }

        if (pending.Channel == SignInCodeChannel.Sms)
        {
            await phoneSignIn.RequestAsync(pending.Address, cancellationToken);
            Message = localizer["If an account has this number, a new code is on its way. Codes can be sent once a minute."];
        }
        else
        {
            await emailSignIn.RequestAsync(pending.Address, cancellationToken);
            Message = localizer["If an account has this address, a new code is on its way. Codes can be sent once a minute."];
        }

        return Page();
    }

    private void Show(PendingSignInCode.Pending pending)
    {
        Channel = pending.Channel;
        Address = pending.Address;
        ReturnUrl ??= pending.ReturnUrl;
    }

    private PageResult WrongCode()
    {
        ErrorMessage = localizer["That code is not right, or it has expired. Check it, or send a new one."];
        return Page();
    }

    private PageResult TooManyAttempts()
    {
        Response.StatusCode = StatusCodes.Status429TooManyRequests;
        ErrorMessage = localizer["Too many attempts. Wait a minute and try again."];
        return Page();
    }
}

public sealed class SignInCodeInput
{
    [Required(ErrorMessage = "Enter the code.")]
    [StringLength(16, ErrorMessage = "Use at most {1} characters.")]
    [Display(Name = "Code")]
    public string Code { get; set; } = string.Empty;
}
