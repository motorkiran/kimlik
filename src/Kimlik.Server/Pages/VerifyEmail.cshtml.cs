using Kimlik.Application.Accounts;
using Kimlik.Server.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kimlik.Server.Pages;

/// <summary>
/// The landing page of the verification link in the email. Opening it verifies nothing, since mail scanners and previews
/// open links too: the person confirms that the address is theirs.
/// </summary>
public sealed class VerifyEmailModel(ConfirmEmailHandler confirmEmail) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid UserId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public bool Succeeded { get; private set; }

    /// <summary>The address to confirm, while the link is valid and the address is not verified yet.</summary>
    public string? Email { get; private set; }

    public async Task OnGetAsync()
    {
        KeepLocalReturnUrl();
        var pending = await confirmEmail.FindAsync(new ConfirmEmailCommand(UserId, Token ?? string.Empty));
        Succeeded = pending is { IsSuccess: true, Value.AlreadyVerified: true };
        Email = pending is { IsSuccess: true, Value.AlreadyVerified: false } ? pending.Value.Email : null;
    }

    public async Task OnPostAsync(CancellationToken cancellationToken)
    {
        KeepLocalReturnUrl();
        Succeeded = (await confirmEmail.HandleAsync(new ConfirmEmailCommand(UserId, Token ?? string.Empty), cancellationToken)).IsSuccess;
    }

    private void KeepLocalReturnUrl()
    {
        if (!AccountLinks.IsLocalUrl(ReturnUrl))
        {
            ReturnUrl = null;
        }
    }
}
