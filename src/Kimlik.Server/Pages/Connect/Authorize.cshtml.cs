using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Kimlik.Application.Accounts;
using Kimlik.Application.Clients;
using Kimlik.Application.Interactions;
using Kimlik.Application.Mfa;
using Kimlik.Application.Organizations;
using Kimlik.Contracts;
using Kimlik.Contracts.Management;
using Kimlik.Domain.Users;
using Kimlik.Server.Hosting;
using Kimlik.Server.Identity;
using Kimlik.Server.Interactions;
using Kimlik.Server.Oidc;
using Kimlik.Server.Oidc.Dpop;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Kimlik.Server.Pages.Connect;

/// <summary>
/// The authorization endpoint. OpenIddict validates the request first; this page then makes sure the user is
/// signed in, asks for consent when the client requires it and issues the authorization code.
/// </summary>
// Clients may send authorization requests as form posts, so the token is checked only for consent decisions.
[IgnoreAntiforgeryToken]
public sealed class AuthorizeModel(
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations,
    ScopeDescriptions scopeDescriptions,
    UserOrganizations userOrganizations,
    SignInFlow signInFlow,
    MfaPolicy mfaPolicy,
    UserManager<User> userManager,
    OidcPrincipalFactory principalFactory,
    IAntiforgery antiforgery,
    IDataProtectionProvider dataProtection,
    BackChannelLogout backChannelLogout,
    LoginChallenges loginChallenges,
    IOptionsMonitor<InteractionOptions> interactions,
    IOptions<ServerOptions> server,
    TimeProvider timeProvider) : PageModel
{
    private const string ConsentField = "consent";
    private const string ConsentAccepted = "accept";

    /// <summary>
    /// The parameter, added to the request when it comes back from the sign-in that <c>prompt=login</c> asked for, that
    /// says when Kimlik asked. The prompt cannot simply be dropped from a pushed request (RFC 9126), which the URL only
    /// refers to.
    /// </summary>
    private const string LoginPromptedAtParameter = "kimlik_login_prompted";

    /// <summary>
    /// The <c>prompt</c> of an app that sends somebody to create an account (Initiating User Registration via OpenID Connect
    /// 1.0). Whoever is signed in already has one and goes straight back to the app.
    /// </summary>
    internal const string CreatePrompt = "create";

    private static readonly TimeSpan LoginPromptLifetime = TimeSpan.FromMinutes(15);

    private ITimeLimitedDataProtector LoginPrompts => dataProtection.CreateProtector("Kimlik.Oidc.LoginPrompt").ToTimeLimitedDataProtector();

    public string? Error { get; private set; }

    public string? ErrorDescription { get; private set; }

    public string? ApplicationName { get; private set; }

    public IReadOnlyList<string> ScopeDescriptions { get; private set; } = [];

    /// <summary>The authorization request parameters, posted back together with the consent decision.</summary>
    public IEnumerable<KeyValuePair<string, StringValues>> RequestParameters =>
        (Request.HasFormContentType ? (IEnumerable<KeyValuePair<string, StringValues>>)Request.Form : Request.Query)
            .Where(parameter => parameter.Key is not ConsentField && parameter.Key != "__RequestVerificationToken");

    public Task<IActionResult> OnGetAsync(CancellationToken cancellationToken) => AuthorizeAsync(cancellationToken);

    public Task<IActionResult> OnPostAsync(CancellationToken cancellationToken) => AuthorizeAsync(cancellationToken);

    private async Task<IActionResult> AuthorizeAsync(CancellationToken cancellationToken)
    {
        // Requests OpenIddict rejected without being able to redirect back to the client (unknown client,
        // unregistered redirect URI) end here and are shown to the user.
        if (HttpContext.GetOpenIddictServerResponse() is { Error: { Length: > 0 } error } response)
        {
            Error = error;
            ErrorDescription = response.ErrorDescription;
            return Page();
        }

        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        // A code bound to something other than a key's thumbprint could never be redeemed (RFC 9449, section 10). OpenIddict would
        // show the error instead of sending it back, as it does for requests it cannot trust.
        if (request.GetParameter(DpopBinding.ThumbprintParameter) is { } thumbprint && !DpopBinding.IsThumbprint((string?)thumbprint))
        {
            return ForbidWith(Errors.InvalidRequest, DpopBinding.InvalidThumbprint);
        }

        // The login app refused the sign-in it was handed.
        if (LoginApps.RejectionIn(RequestParameters, dataProtection) is { } rejection)
        {
            return ForbidWith(Errors.AccessDenied, rejection);
        }

        var session = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var user = session.Succeeded ? await userManager.GetUserAsync(session.Principal) : null;

        if (user is { CanSignIn: false })
        {
            await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            user = null;
        }

        if (user is null || (request.HasPromptValue(PromptValues.Login) && !SignedInSincePrompted(session)) || IsOlderThanMaxAge(request, session))
        {
            if (request.HasPromptValue(PromptValues.None))
            {
                return ForbidWith(Errors.LoginRequired, "The user is not signed in.");
            }

            return request.HasPromptValue(CreatePrompt) && interactions.CurrentValue.LoginUrl is null
                ? RedirectToPage("/SignUp", new { returnUrl = BuildRetryUri(request) })
                : await SignInFirstAsync(request, cancellationToken);
        }

        var application = await applications.FindByClientIdAsync(request.ClientId!, cancellationToken)
            ?? throw new InvalidOperationException("The client application cannot be found.");
        var applicationId = await applications.GetIdAsync(application, cancellationToken);

        var (interruption, organization) = await ResolveOrganizationAsync(request, user, application, cancellationToken);
        if (interruption is not null)
        {
            return interruption;
        }

        if (await StepUpAsync(request, user, session, organization, cancellationToken) is { } stepUp)
        {
            return stepUp;
        }

        var organizationId = organization?.Id;

        var existingAuthorizations = await authorizations.FindAsync(
            subject: user.Id.ToString(),
            client: applicationId,
            status: Statuses.Valid,
            type: AuthorizationTypes.Permanent,
            scopes: request.GetScopes(),
            cancellationToken).ToListAsync(cancellationToken);

        if (Request.HasFormContentType && Request.Form.TryGetValue(ConsentField, out var decision))
        {
            await antiforgery.ValidateRequestAsync(HttpContext);

            return decision == ConsentAccepted
                ? await IssueCodeAsync(user, applicationId!, request, session, existingAuthorizations, organizationId, cancellationToken)
                : ForbidWith(Errors.AccessDenied, "The user denied the request.");
        }

        switch (await applications.GetConsentTypeAsync(application, cancellationToken))
        {
            case ConsentTypes.External when existingAuthorizations.Count == 0:
                return ForbidWith(Errors.ConsentRequired, "The user is not allowed to access this application.");

            // First-party apps skip the consent screen, unless they ask for it (prompt=consent) or ask for one of Kimlik's own
            // scopes the first time: `kimlik` carries all of the user's access to Kimlik, and `kimlik.organizations` lets the app
            // manage their organizations, so whoever may register apps cannot have either without the user's knowing.
            case ConsentTypes.Implicit when !request.HasPromptValue(PromptValues.Consent)
                && (existingAuthorizations.Count > 0 || !request.GetScopes().Any(KimlikScopes.IsReserved)):
            case ConsentTypes.External:
            case ConsentTypes.Explicit when existingAuthorizations.Count > 0 && !request.HasPromptValue(PromptValues.Consent):
                return await IssueCodeAsync(user, applicationId!, request, session, existingAuthorizations, organizationId, cancellationToken);

            case ConsentTypes.Explicit or ConsentTypes.Systematic or ConsentTypes.Implicit when request.HasPromptValue(PromptValues.None):
                return ForbidWith(Errors.ConsentRequired, "Interactive user consent is required.");

            default:
                ApplicationName = await applications.GetLocalizedDisplayNameAsync(application, cancellationToken) ?? request.ClientId;
                ScopeDescriptions = await scopeDescriptions.DescribeAsync(request.GetScopes(), cancellationToken);
                return Page();
        }
    }

    /// <summary>Sends the person to sign in, in the installation's login app when it has one, and back to the same request.</summary>
    private async Task<IActionResult> SignInFirstAsync(OpenIddictRequest request, CancellationToken cancellationToken) =>
        interactions.CurrentValue.LoginUrl is { } loginUrl
            ? await LoginApps.HandOverAsync(HttpContext, request, loginUrl, BuildRetryUri(request), loginChallenges, server.Value, cancellationToken)
            : Challenge(new AuthenticationProperties { RedirectUri = BuildRetryUri(request) }, IdentityConstants.ApplicationScheme);

    private async Task<IActionResult> IssueCodeAsync(
        User user,
        string applicationId,
        OpenIddictRequest request,
        AuthenticateResult session,
        List<object> existingAuthorizations,
        Guid? organizationId,
        CancellationToken cancellationToken)
    {
        // An administrator acting as the user gets no refresh token, and tokens that end with the impersonation.
        var actor = SignInFlow.ActorOf(session.Principal!);
        var identity = await principalFactory.CreateAsync(
            user,
            actor is null ? request.GetScopes() : request.GetScopes().Remove(Scopes.OfflineAccess),
            resources: null,
            SignInFlow.SignedInAt(session),
            OidcPrincipalFactory.AuthenticationMethodsOf(session.Principal!),
            organizationId,
            SignInFlow.SessionIdOf(session.Principal!),
            cancellationToken);

        // A permanent authorization records the consent and ties together every token issued under it. An administrator
        // acting as the user does not consent for them: their tokens get an authorization of their own.
        object authorization;
        if (actor is not null)
        {
            OidcPrincipalFactory.AddActor(identity, actor, session.Properties!.ExpiresUtc!.Value - timeProvider.GetUtcNow());
            authorization = await authorizations.CreateAsync(
                identity, user.Id.ToString(), applicationId, AuthorizationTypes.AdHoc, identity.GetScopes(), cancellationToken);
        }
        else
        {
            authorization = existingAuthorizations.LastOrDefault()
                ?? await authorizations.CreateAsync(identity, user.Id.ToString(), applicationId, AuthorizationTypes.Permanent, identity.GetScopes(), cancellationToken);
        }

        identity.SetAuthorizationId(await authorizations.GetIdAsync(authorization, cancellationToken));

        // A web app that wants to hear when this browser session ends is remembered with it.
        if (SignInFlow.SessionIdOf(session.Principal!) is { } sessionId)
        {
            await backChannelLogout.RecordAsync(sessionId, user.Id, request.ClientId!, cancellationToken);
        }

        // A code bound to the client's key is redeemed only with a proof by that key (RFC 9449, section 10).
        if ((string?)request.GetParameter(DpopBinding.ThumbprintParameter) is { Length: > 0 } thumbprint)
        {
            identity.SetClaim(DpopBinding.ThumbprintClaim, thumbprint);
        }

        return SignIn(new System.Security.Claims.ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// The organization the tokens act in: the one the request names, if the user belongs to it. A client that
    /// requires an organization sends users without one to choose theirs first.
    /// </summary>
    private async Task<(IActionResult? Interruption, OrganizationResponse? Organization)> ResolveOrganizationAsync(
        OpenIddictRequest request, User user, object application, CancellationToken cancellationToken)
    {
        if (request.GetParameter(KimlikParameters.Organization)?.ToString() is { Length: > 0 } reference)
        {
            var organization = await userOrganizations.FindAsync(user.Id, reference, cancellationToken);
            return organization.IsSuccess ? (null, organization.Value) : (ForbidWith(Errors.AccessDenied, organization.Error.Message), null);
        }

        if (!ClientPresets.RequiresOrganization(await applications.GetPropertiesAsync(application, cancellationToken)))
        {
            return (null, null);
        }

        if (request.HasPromptValue(PromptValues.None))
        {
            return (ForbidWith(Errors.InteractionRequired, "The user has to choose an organization."), null);
        }

        var retry = Request.PathBase + Request.Path + QueryString.Create(RequestParameters);
        return (LocalRedirect($"{Request.PathBase}/select-organization?returnUrl={Uri.EscapeDataString(retry)}"), null);
    }

    /// <summary>
    /// Adds what the session lacks: a second factor, when the account needs one (it became an administrator, say), the
    /// organization does or the app asked for one (<c>acr_values</c>); or a passkey, when the app asked for a
    /// phishing-resistant sign-in and the user has one. The user verifies a code or a passkey, or sets up an
    /// authenticator, which takes a recent sign-in, and comes back; a trusted browser counts as a second factor. An
    /// administrator acting as the user cannot.
    /// </summary>
    private async Task<IActionResult?> StepUpAsync(
        OpenIddictRequest request, User user, AuthenticateResult session, OrganizationResponse? organization, CancellationToken cancellationToken)
    {
        var principal = session.Principal!;
        var requested = (request.AcrValues ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var methods = OidcPrincipalFactory.AuthenticationMethodsOf(principal);
        var phishingResistant = requested.Contains(AuthenticationContexts.PhishingResistant, StringComparer.Ordinal);
        var needsPasskey = phishingResistant
            && !methods.Contains(SignInFlow.PasskeyMethod, StringComparer.Ordinal)
            && await signInFlow.HasPasskeyAsync(user);
        var needsSecondFactor = !methods.Contains(SignInFlow.MultiFactorMethod, StringComparer.Ordinal)
            && (phishingResistant
                || requested.Contains(AuthenticationContexts.MultiFactor, StringComparer.Ordinal)
                || organization?.RequireMfa == true
                || await mfaPolicy.IsRequiredAsync(user.Id, cancellationToken));
        if (!needsPasskey && !needsSecondFactor)
        {
            return null;
        }

        if (request.HasPromptValue(PromptValues.None))
        {
            return ForbidWith(Errors.InteractionRequired, needsPasskey ? "The user has to verify a passkey." : "The user has to verify a second factor.");
        }

        // Only the user adds a factor to their account. The session after a step-up would not name the administrator either.
        if (SignInFlow.ActorOf(principal) is not null)
        {
            return RedirectToPage("/Impersonation", new { blocked = "true" });
        }

        var persistent = session.Properties?.IsPersistent == true;
        var provider = principal.FindFirstValue(SignInFlow.ProviderClaim);
        var retry = Request.PathBase + Request.Path + QueryString.Create(RequestParameters);
        if (needsPasskey)
        {
            await signInFlow.DeferAsync(user, persistent, SignInStep.Verify, provider, SignInFlow.FirstFactorOf(principal), passkeyOnly: true);
            return LocalRedirect($"{Request.PathBase}/signin/two-factor?returnUrl={Uri.EscapeDataString(retry)}");
        }

        var step = await signInFlow.NextStepAsync(user, cancellationToken, secondStepRequired: true);

        if (step == SignInStep.TrustedBrowser)
        {
            await signInFlow.CompleteAsync(
                user, persistent, SignInFlow.MultiFactorMethod, provider, cancellationToken, SignInFlow.FirstFactorOf(principal), signedInAt: SignInFlow.SignedInAt(session));
            return LocalRedirect(retry);
        }

        if (step == SignInStep.SetUp && !await signInFlow.SignedInRecentlyAsync())
        {
            return await SignInFirstAsync(request, cancellationToken);
        }

        await signInFlow.DeferAsync(user, persistent, step, provider, SignInFlow.FirstFactorOf(principal));
        var page = step == SignInStep.Verify ? "two-factor" : "set-up-two-factor";
        return LocalRedirect($"{Request.PathBase}/signin/{page}?returnUrl={Uri.EscapeDataString(retry)}");
    }

    private ForbidResult ForbidWith(string error, string description) =>
        Forbid(OidcResults.ErrorProperties(error, description), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

    private bool IsOlderThanMaxAge(OpenIddictRequest request, AuthenticateResult session) =>
        request.MaxAge is { } maxAge
        && SignInFlow.SignedInAt(session) is { } authenticatedAt
        && timeProvider.GetUtcNow() - authenticatedAt > TimeSpan.FromSeconds(maxAge);

    /// <summary>
    /// Where to return after signing in: the same authorization request, which says when Kimlik asked for the sign-in
    /// when <c>prompt=login</c> did, so that the sign-in that follows answers it and the user is not asked again in a loop.
    /// </summary>
    private string BuildRetryUri(OpenIddictRequest request)
    {
        var parameters = RequestParameters.Where(parameter => parameter.Key != LoginPromptedAtParameter).ToList();
        if (request.HasPromptValue(PromptValues.Login))
        {
            var now = timeProvider.GetUtcNow();
            var promptedAt = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            parameters.Add(new(LoginPromptedAtParameter, LoginPrompts.Protect(promptedAt, now + LoginPromptLifetime)));
        }

        return Request.PathBase + Request.Path + QueryString.Create(parameters);
    }

    /// <summary>Whether the user signed in after Kimlik asked them to, for <c>prompt=login</c>.</summary>
    private bool SignedInSincePrompted(AuthenticateResult session)
    {
        // In the query, or in the form of a consent decision, which carries the request's parameters.
        var marker = RequestParameters.FirstOrDefault(parameter => parameter.Key == LoginPromptedAtParameter).Value.ToString();
        if (marker.Length == 0 || SignInFlow.SignedInAt(session) is not { } signedInAt)
        {
            return false;
        }

        try
        {
            return long.TryParse(LoginPrompts.Unprotect(marker), NumberStyles.None, CultureInfo.InvariantCulture, out var promptedAt)
                && signedInAt.ToUnixTimeSeconds() >= promptedAt;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
