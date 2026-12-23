# Sign-in options

Kimlik's hosted pages sign people in with a password, a passkey, or a code or link sent by email out of the box, and with a code sent by text once an [SMS provider](configuration.md#text-messages) is set. This guide covers the rest: accounts at other providers, an organization's own identity provider, and sign-in pages that you build yourself.

- [Google, Microsoft, Apple and GitHub](#google-microsoft-apple-and-github)
- [Enterprise single sign-on](#enterprise-single-sign-on)
- [Sign-in pages of your own](#sign-in-pages-of-your-own)

## Google, Microsoft, Apple and GitHub

People can sign up and sign in with an account at Google, Microsoft, Apple or GitHub. A provider appears on the sign-in page once its client ID is set, in the configuration or at runtime in the admin panel:

| Provider | Settings |
|---|---|
| Google | `Kimlik__SocialLogin__Google__ClientId`, `__ClientSecret` |
| Microsoft | `Kimlik__SocialLogin__Microsoft__ClientId`, `__ClientSecret`, and `__Tenant` (`common` by default) |
| GitHub | `Kimlik__SocialLogin__GitHub__ClientId`, `__ClientSecret` |
| Apple | `Kimlik__SocialLogin__Apple__ClientId` (the Services ID), `__TeamId`, `__KeyId`, `__PrivateKey` (the PEM text of the `.p8` key) |

Register `{PublicUrl}/signin/external/callback/{provider}` as the redirect URI with the provider, such as `https://id.example.com/signin/external/callback/google`.

Kimlik never links accounts because their email addresses match: when someone signs in with a provider account whose address belongs to an existing account, they sign in to that account first and confirm the link. A new account counts its address as verified only if the provider verified it and is trusted to (`__TrustEmail`: on for Google, Apple and GitHub; off for Microsoft, which does not verify every address). Two-factor authentication applies after a provider sign-in too, and tokens report it in `amr` (`fed`, plus `otp` and `mfa`).

## Enterprise single sign-on

An organization can have its people sign in through its own identity provider over OpenID Connect, such as Microsoft Entra ID, Okta or Google Workspace. Set up an SSO connection on the organization's page in the admin panel, or through `POST /api/v1/sso-connections`:

1. Register Kimlik as a web app at the provider, with `{PublicUrl}/signin/sso/callback` as its redirect URI and the `openid`, `email` and `profile` scopes.
2. Enter the provider's issuer URL, such as `https://login.microsoftonline.com/{tenant}/v2.0`, `https://acme.okta.com` or `https://accounts.google.com`, the client ID and secret, and the organization's email domains.

Providers that speak SAML 2.0 instead, such as AD FS, get a connection with `"protocol": "saml"`. Add Kimlik to the provider as a SAML app with `{PublicUrl}/signin/sso/saml` as its entity ID and `{PublicUrl}/signin/sso/saml/acs` as its assertion consumer service URL, or import `{PublicUrl}/signin/sso/saml/metadata`. Have the provider send the email address as the name ID or an `email` attribute. Then enter the provider's entity ID, its sign-on URL and its signing certificate. SAML needs Kimlik on HTTPS, because the provider posts its response from its own site.

While the connection is enabled, people with addresses in those domains sign in only through the provider: the sign-in page sends them there as soon as they enter their address, and other ways of signing in lead there too. Their first sign-in links the account with the same address, or creates one whatever the registration mode, and makes them a member of the organization. Disabling the connection restores the other ways of signing in. Because a connection can sign in anyone in its domains, administrators included, managing connections takes every installation-wide system permission; claim only domains the organization owns.

## Sign-in pages of your own

Kimlik's hosted pages take a logo, colors and a stylesheet. To build the sign-in pages entirely yourself, on your own domain, set `Kimlik__Interactions__LoginUrl` (or **Login app** in the admin panel's settings) to your login page. Authorization requests that need a sign-in then go there with a `login_challenge`, and your backend answers it through the Management API, as a service client with `kimlik.interactions:write`:

1. `GET /api/v1/interactions/login/{challenge}` says which app asks, for which scopes, and whether the sign-in must take a second factor or a passkey.
2. `POST …/password` and `POST …/second-factor` check the person's Kimlik password and authenticator or recovery code, if your pages use those. Each challenge allows ten checks, and failures count toward the account's lockout.
3. `POST …/accept` with the user's ID and the methods they used, such as `["pwd", "otp"]`, or `POST …/reject`, returns the URL to send the browser to. Kimlik then finishes the sign-in, in the browser the challenge was sent from, and the app gets its tokens.

Kimlik still applies its rules: the methods must meet the MFA policies and the app's `acr_values`, and a login app cannot sign in users who hold system permissions it does not hold. Those users, and people who sign in with passkeys, use the hosted pages at the challenge's `hostedSignInUrl`. `Kimlik.Client` covers these calls as `kimlik.Interactions`.
