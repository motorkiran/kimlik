using System.ComponentModel.DataAnnotations;

namespace Kimlik.Application.Accounts;

/// <summary>Account policies from the <c>Kimlik:Accounts</c> configuration section.</summary>
public sealed class AccountOptions
{
    public const string SectionName = "Kimlik:Accounts";

    public RegistrationMode Registration { get; set; } = RegistrationMode.Open;

    /// <summary>People must confirm their email address before they can sign in.</summary>
    public bool RequireVerifiedEmail { get; set; } = true;

    /// <summary>
    /// People can sign in with a one-time code sent by email instead of a password, sign up without a password, and
    /// remove theirs.
    /// </summary>
    public bool EmailSignIn { get; set; } = true;

    /// <summary>
    /// The sign-up form asks for a first and a last name. Off, it neither shows nor accepts them, so a stranger who signs up
    /// with somebody else's address cannot put words of their own into the email that greets that person by name. People can
    /// still add their name on the account pages.
    /// </summary>
    public bool NamesAtSignUp { get; set; } = true;

    /// <summary>
    /// New passwords that appear in known data breaches are refused, through Have I Been Pwned's k-anonymity range API.
    /// Turn it off where Kimlik cannot reach the internet.
    /// </summary>
    public bool BreachedPasswordCheck { get; set; } = true;

    /// <summary>Length is what makes passwords strong, so there are no composition rules (NIST SP 800-63B).</summary>
    [Range(8, PasswordMaximumLength)]
    public int PasswordMinimumLength { get; set; } = 12;

    /// <summary>Failed sign-ins in a row before the account is locked.</summary>
    [Range(1, 100)]
    public int MaxFailedSignInAttempts { get; set; } = 5;

    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long a "remember me" sign-in session lasts without activity.</summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(14);

    /// <summary>
    /// The global roles every new user gets, such as one for customers. They cannot carry system permissions, since anyone
    /// who signs up gets them.
    /// </summary>
    public IReadOnlyList<string> DefaultRoles { get; set; } = [];

    /// <summary>Upper bound that keeps password hashing cost predictable.</summary>
    public const int PasswordMaximumLength = 128;
}

public enum RegistrationMode
{
    /// <summary>Anyone can create an account.</summary>
    Open,

    /// <summary>Accounts are created by administrators or through invitations.</summary>
    InviteOnly,

    Disabled,
}
