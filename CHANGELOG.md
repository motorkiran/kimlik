# Changelog

All notable changes to Kimlik are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/); until 1.0, minor versions may break compatibility.

## [Unreleased]

## [0.8.3] - 2026-12-25

Security fixes for every earlier version. **Upgrade every installation**, in the order below.

If your image tag moves, as `latest` does in `compose.yaml`, the next pull already starts 0.8.3. Until you have gone through steps 1 to 3 and backed up the database, set the tag to the version you run now and turn automatic updates off. If Kimlik stopped starting after a pull, step 1 says what to set or remove; your data is still there.

1. Compare your settings with `compose.yaml`, unless `Kimlik:Server:PublicUrl` is a localhost address. Private addresses and names inside your network count as public. If neither point applies, the configuration needs no change.
   - `Kimlik:Security:MasterKey` is the key published there: set `Kimlik__Security__AllowPublishedMasterKey=true`, or Kimlik does not start. Do not just change the key, which would leave the stored data unreadable.
   - `Kimlik:Bootstrap:AdminPassword` is the password published there: remove `Kimlik:Bootstrap:AdminEmail` and `Kimlik:Bootstrap:AdminPassword`, or Kimlik does not start. If an administrator ever had that password, change it, also when the settings are long gone: Kimlik only sees the settings.
2. Make sure that only the reverse proxy reaches Kimlik's port, for example with `-p 127.0.0.1:8080:8080` instead of `-p 8080:8080`.
3. If `Kimlik:Accounts:RequireVerifiedEmail` is `false`, ask people to confirm their address with the link Kimlik sends (`/verify-email/resend` sends another), or mark addresses you know as verified. Whoever uses an emailed code or a password reset before that starts afresh, as described below.
4. Back up the database and start the new image on every instance. The database schema stays the same, so 0.8.2 still runs on it. Sessions, app sign-ins, tokens and API keys survive; only somebody who is between their password and their second factor at that moment starts again.
5. If you set `AllowPublishedMasterKey`, plan the [replacement of the key](docs/deployment.md#replacing-the-published-master-key). Everyone signs in again after that.

### Added

- `compose.production.yaml` runs Kimlik and PostgreSQL on one host behind a reverse proxy, with every secret from the environment.

### Security

- The first sign-in with an emailed code, or the first password reset, on an account whose address was never verified now removes everything that signed in to it before: password, linked logins, passkeys, authenticator, phone number and API keys, and ends its sessions. After a code, a page says so and offers to choose a new password. People who signed up with a password and then sign in with a code, instead of the verification link, choose their password again. Verified accounts keep everything.
- The link in the verification email opens a page that asks to confirm the address, instead of verifying it when opened, so mail scanners and previews verify nothing. The page says to ignore it if you did not sign up.
- The hosted pages check on every request that a session was not revoked, instead of every five minutes, and a sign-in waiting for its second factor ends when the account's credentials change.
- Kimlik refuses to start with the master key or the administrator password published in `compose.yaml` when `Kimlik:Server:PublicUrl` is not this machine. An installation that already runs with the published key sets `Kimlik:Security:AllowPublishedMasterKey` to `true` to keep starting; the [deployment guide](docs/deployment.md#replacing-the-published-master-key) describes how to replace the key. The quick start on localhost works as before.
- An administrator who signs in as a user can no longer connect an account at another provider, set up a second factor during sign-in or accept an invitation for that user. When an app asks for a second factor that the administrator did not use, Kimlik says that only the user can go on.
- Marking a user's address as verified and sending them a password reset are refused, as other changes are, when the user has system permissions that the caller does not.
- On the hosted pages, connecting an account at another provider, setting a first password and setting up an authenticator app, also on the way to an app that asks for a second factor, take a sign-in within the last ten minutes, as adding a passkey or a phone number already did. Otherwise the page asks to sign in again and goes on from there.
- The anti-forgery cookie of the hosted pages is marked `Secure` over HTTPS. Plain HTTP on localhost works as before.
- The deployment guide publishes Kimlik's port on `127.0.0.1` only, and explains why nothing but the reverse proxy may reach it. If you followed the earlier example, change `-p 8080:8080` to `-p 127.0.0.1:8080:8080`.
- The personal data export no longer includes the IP address and browser of administrators and clients who acted on the account.
- Emails, texts and other outbox messages that failed on every attempt are deleted after `Kimlik:Outbox:RetentionPeriod`, as delivered ones are. They stayed for good, with the phone number they were for.
- The admin panel asks before it marks an address as verified, and says what that keeps.

### Fixed

- Leaving the repeated password empty showed a half English message on Turkish pages.

## [0.8.2] - 2026-12-24

### Fixed

- The admin panel's menu showed only the dashboard until a page was opened from it.
- The sign-in page could say that the passkey could not be used before anybody had tried to use one.
- In the dark theme, links and the product name on the hosted pages were too dark to read easily.
- On an organization's page, a long address pushed the buttons of an invitation out of the page, and the field that confirms a deletion had no style of its own.

### Changed

- `compose.yaml` runs the released image on its own, so trying Kimlik needs only that file. It listens on this machine only, and `KIMLIK_IMAGE` picks another image, such as one you built.
- The .NET packages carry Kimlik's logo.

## [0.8.1] - 2026-12-24

### Fixed

- After signing up, and on the way through a password reset, the pages lost the authorization request: they fell back to the browser's language instead of the app's `ui_locales`, and "Back to sign in" no longer led back to the app.

## [0.8.0] - 2026-12-24

Security updates, the .NET packages on NuGet, and DPoP. **Upgrade every installation of 0.7.0 or earlier**: requests without a sign-in can tie those up. Sessions, tokens and keys survive the upgrade, and 0.7.0 still runs on an upgraded database.

### Added

- `Kimlik.AspNetCore`, `Kimlik.Client` and `Kimlik.Contracts` are published on NuGet.
- DPoP (RFC 9449). A token request with a proof gets an access token bound to the client's key, and the refresh tokens of public clients are bound too. `dpop_jkt`, or a proof with a pushed authorization request, binds the authorization code, and `requireDpop` makes a client send proofs with every token request. Kimlik's API and UserInfo take bound tokens as `Authorization: DPoP` with a proof, and refuse them as bearer tokens. Proofs are used once, across instances.
- DPoP in the SDKs. `Kimlik.AspNetCore` and `@kimlik/node` take bound tokens with a proof for the request, and refuse them as bearer tokens; `kimlikMiddleware` takes the API's `publicUrl` for proofs behind a proxy. `@kimlik/elements` sends DPoP tokens with proofs from a `dpopProof` function the page gives it.
- `prompt=create` (Initiating User Registration via OpenID Connect 1.0) takes people who are not signed in to the sign-up form.
- `Kimlik:Branding:PrivacyUrl` links the privacy notice at the foot of the hosted pages, and `Kimlik:Branding:HomeUrl` links from the account page back to the application.
- `Kimlik:Accounts:NamesAtSignUp`. Off, the sign-up form neither shows nor accepts names.
- The `healthcheck` command, for the health checks of Docker, Podman and Compose: `dotnet /app/Kimlik.Server.dll healthcheck` succeeds while the instance is ready. The image has no shell or `curl` to write one with.

### Security

- The image runs .NET 10.0.16, and the packages are updated with it, for CVE-2026-133289, CVE-2026-136581, CVE-2026-136568 and CVE-2026-128145: crafted input, on the public forms among others, could tie up an instance. An image you build yourself needs .NET 10.0.16 or newer too.
- The sign-in forms refuse addresses longer than 256 characters before looking them up, as the other forms already did.
- An account gets at most ten emails of a kind a day. The limit of one a minute alone let anybody send somebody 1,440 a day through the public forms.
- OpenIddict 7.10.1, for GHSA-46m5-h4wg-43f6 and GHSA-7rcv-637m-gmc3: a refresh or code redemption running at the very moment token reuse was detected could keep its tokens. The reuse now revokes the whole sign-in, so the app signs the person in again.
- ITfoxtec.Identity.Saml2 4.23.1, for security fixes in how SAML responses and their parameters are read.
- OpenIddict 7.8.0 and later no longer log the raw responses of providers on errors, which can hold tokens. Responses from SSO and social login providers are decompressed from gzip and deflate only: Brotli stays off whatever runtime Kimlik runs on, for CVE-2026-111497.

### Fixed

- Searching or filtering in the admin panel before the first list had arrived mixed the two results.

### Changed

- .NET 10.0.16 servicing, OpenIddict 7.10.1, IdentityModel 8.25, ITfoxtec.Identity.Saml2 4.23.1, Npgsql 10.0.4 and OpenTelemetry 1.22, with other patch updates.

## [0.7.0] - 2026-11-06

A Helm chart for Kubernetes, and security updates. Upgrade installations that use SAML connections soon.

### Security

- The image runs .NET 10.0.14, which fixes CVE-2026-111497, a Brotli decoder flaw that OpenIddict's requests to SSO and social login providers reached in 0.6.0 and earlier.
- System.Security.Cryptography.Xml and System.Security.Cryptography.Pkcs are pinned to 10.0.14, for the denial-of-service fixes of CVE-2026-96958 and CVE-2026-84008. SAML responses and certificates reach them, so a crafted response could tie up an instance running 0.6.0 or earlier.

### Changed

- .NET 10.0.14 servicing, OpenIddict 7.7.2, IdentityModel 8.23 and OpenTelemetry 1.20, with other patch updates.

### Added

- A Helm chart in `charts/kimlik`, which installs Kimlik on Kubernetes against your own PostgreSQL: secrets from a Secret you name or one the chart keeps, settings as values, an optional ingress, a migration Job before each rollout, and pods that run without root, capabilities or a writable root file system. Releases carry it as a package.

## [0.6.0] - 2026-10-14

Organization management inside apps' own pages, and readiness for OpenID certification.

### Added

- The `kimlik.organizations` scope: its tokens reach only the Account API's organization and invitation endpoints, with an audience of their own and no system permissions, so any app that signs users in can be allowed it. Those endpoints answer cross-origin calls from the apps allowed the scope. `GET /api/v1/me/organizations/{id}/roles` lists the roles members can hold.
- `@kimlik/elements`, web components that put organization management inside apps' own pages: `<kimlik-organizations>`, `<kimlik-organization-members>` and `<kimlik-organization-settings>`, in English and Turkish, styled through CSS custom properties and `::part()`. Releases carry it as a tarball until it is on npm.
- The JavaScript packages' tarballs carry the license and their sources for source maps.
- `requirePkce` on clients: PKCE stays required of browser and native apps, and of web apps by default, but an administrator can turn it off for a web app that cannot send it, such as the OpenID conformance suite.
- `conformance/` and [docs/certification.md](docs/certification.md) set up a run of the OpenID Foundation's conformance suite for the Basic, Form Post, Config, RP-Initiated Logout and Back-Channel Logout OP profiles, and tests follow those plans' checks on every change.

### Changed

- Scopes and audiences that start with `kimlik.` are reserved for Kimlik.
- PKCE takes S256 only; `plain` is no longer accepted.
- `prompt=consent` shows the consent page to first-party apps too.
- A refresh is refused once the client has lost one of the scopes the sign-in granted, such as one an administrator took away or deleted. The app signs the user in again for what it may still have.
- Kimlik's API takes a token for one of its audiences only with the scope of the same name.
- Client IDs cannot be `kimlik` or start with `kimlik.`.
- A member who is the last to manage an organization's members cannot give that up by changing their own roles.
- Invitations can be listed by status (`?status=pending`), on the Account API and the Management API.
- Answers of the endpoints that browser apps call say `Vary: Origin`.

## [0.5.0] - 2026-10-11

A JavaScript SDK for Node.js backends, and the fixes of a security review of the features since 0.2.0.

### Added

- `@kimlik/node`, a JavaScript and TypeScript SDK for Node.js backends: access token and API key validation as `KimlikUser`, `kimlikMiddleware` and `requirePermission` for Express and similar frameworks, entitlements, a Management API client typed from the OpenAPI document, and webhook verification. Releases carry it as a tarball until it is on npm.
- `Kimlik:RateLimits:TextRequestsPerMinute` limits, per address, the requests on the account pages that text a code to a new number.

### Changed

- With no `Kimlik:Sms:AllowedCountryCodes`, texts go only to `DefaultCountryCode`, or anywhere when neither is set.
- A lockout after wrong passwords no longer stops a sign-in through an organization's SSO provider, as it does not stop a passkey.
- Accounts linked to an enabled SSO connection sign in only through it, whatever their address is now.
- Deleting an organization that has SSO connections, and replacing the secret of or deleting an app that gets tokens for Kimlik's own API for its users, take every installation-wide system permission.
- Stored settings that the validators reject, such as values an earlier version accepted, are left out with their section and a warning, instead of keeping their options from binding.
- `verifyWebhook` and `KimlikWebhook` throw on a secret shorter than 16 bytes, such as an empty one from a missing setting.
- `@kimlik/node` requires HTTPS for Kimlik's addresses except on the local machine (`requireHttps: false` allows HTTP).

### Security

- SSO links an existing account only when its address is the very one the provider vouches for, not one that reads the same in other letters (such as `ſ` for `s`), and refuses addresses the provider says it has not verified. Linking an account whose address was never verified removes its password, passkeys, second factor and phone number, as a password reset assumes. SSO domains are stored in their IDNA ASCII form.
- SAML responses must carry a signed assertion that itself confirms the pending request, for Kimlik's assertion consumer service, since providers often sign only the assertion.
- A right password through a login app, or a right email or SMS code, no longer clears wrong second-factor codes when a second factor follows. Credential checks against a login challenge are counted atomically, so checks sent at once cannot go past ten.
- The login-challenge cookie goes to the whole host with the `__Host-` prefix when HTTPS is required, so challenges in several tabs stay bound to the browser.
- An API resource can no longer take Kimlik's own API audience, and tokens carry that audience only with the `kimlik` scope.
- Usage idempotency keys count once per feature, so a key used for one feature cannot skip another's limit.
- The CAPTCHA lets a form through only when the provider cannot be reached or fails on its side, not on other answers, and rate limits are checked before it. Asking for a new sign-in code takes the CAPTCHA too.
- Texts are limited per number and kind, whichever accounts ask, and each account's budget is per kind.
- Settings changes are made one at a time across instances, since each is validated with the values stored before it.
- Back-channel logout tokens do not follow redirects.
- `@kimlik/node` checks that discovery names the authority as its issuer, requires `exp` in access tokens, checks the form of API keys before verifying them, caches them by hash, does not cache failures to verify, and gets a new Management API token once on 401.

## [0.4.0] - 2026-10-11

Administrators change product settings and social providers at runtime, and developers can bring sign-in pages of their own.

### Added

- Settings at runtime: branding, registration and password policies, MFA requirements, organization creation and invitations, default plans, CAPTCHA and the social providers can change from the admin panel or `PATCH /api/v1/settings` without a restart (`kimlik.settings:read`, `kimlik.settings:write`). Stored values override the configuration files; values set in the environment stay fixed ([ADR 0002](docs/adr/0002-product-settings-in-the-database.md)).
- Login apps: with `Kimlik:Interactions:LoginUrl` set, sign-ins go to sign-in pages of your own with a `login_challenge`, which your backend answers through `/api/v1/interactions/login/{challenge}` (`kimlik.interactions:write`): it can check the person's Kimlik password and second factor, then accepts with the methods they used or rejects. Kimlik keeps applying MFA policies and `acr_values`, binds each challenge to the browser it was sent from, and keeps administrators on the hosted pages.

## [0.3.0] - 2026-10-11

Enterprise single sign-on over OpenID Connect and SAML, phone numbers and SMS codes, delegation and back-channel logout, richer plans with add-ons and metering, and organization pages.

### Added

- Phone numbers and SMS codes: texts go out through Netgsm, İleti Merkezi or Twilio (`Kimlik:Sms`); people add a number on the account pages by entering the code texted to it, and sign in with texted codes (`amr` `["sms"]`); the `phone` scope adds `phone_number` and `phone_number_verified`; administrators see and remove numbers through the Management API, `Kimlik.Client` and the admin panel, and users through the Account API.
- Token exchange (RFC 8693): web and service clients allowed to (`allowTokenExchange`) exchange a user's access token meant for them for one to other APIs, acting for the user (`act` names the client, with any earlier actor nested inside); an API registers as a service client whose client ID is its audience.
- Back-channel logout (OpenID Connect Back-Channel Logout 1.0): web clients with a `backChannelLogoutUri` get a signed logout token when the browser session they signed a user in through ends, with its `sid`, which ID tokens now carry, and one without `sid` when all of the user's sessions end, as after signing out everywhere, a password change, a suspension or a deletion.
- Add-ons and overrides: plans of the new `addOn` kind go with a subscription in any quantity, turning features on and raising limits, and a subscription can override any feature's value; entitlements are the plan's, then the add-ons', then the overrides. Tokens and API key principals say `custom_entitlements: true` for such subscribers, and `Kimlik.AspNetCore` then reads their entitlements from the API, which takes `kimlik.subscriptions:read` next to `kimlik.plans:read`.
- Bot protection: Cloudflare Turnstile, hCaptcha or reCAPTCHA v2 on sign-up, password reset and sign-in code requests, and optionally on sign-in (`Kimlik:Captcha`), with the provider's origins allowed only on the pages that show the widget.
- Authentication context: apps ask for a multi-factor or phishing-resistant sign-in with `acr_values` (the OpenID PAPE policies), Kimlik asks for a second factor or a passkey when the session falls short, and ID and access tokens carry `acr`.
- Usage metering: limit features can be metered, counting use a calendar month; backends record use through `POST /api/v1/usage`, optionally enforcing the limit atomically and with idempotency keys, read it back, and use `IKimlikUsage` in `Kimlik.AspNetCore`; the admin panel shows the month's use (`kimlik.usage:read`, `kimlik.usage:write`).
- Secret rotation without downtime: a new client secret can leave the previous one working for up to 30 days (`keepPreviousSecretForDays`), through the Management API, `Kimlik.Client` and the admin panel.
- Enterprise single sign-on: SSO connections let an organization's own OpenID Connect provider, such as Entra ID, Okta or Google Workspace, sign in the people with addresses in its email domains, who then sign in only that way while the connection is enabled. Their first sign-in links or creates their account and makes them members of the organization; when the provider reports `mfa` in `amr`, the session counts as multi-factor (`amr` `["fed", "mfa"]`). Connections are managed through `/api/v1/sso-connections`, `Kimlik.Client` and the organization's page in the admin panel, and take every installation-wide system permission to change.
- Organizations on the account pages: people see their organizations and the invitations to their address, which they accept or decline, create and leave organizations, and, as their organization roles allow, rename or delete them, invite people, send invitations again or revoke them, and change members' roles or remove them, at `/account/organizations`.
- SAML 2.0 for SSO connections (`"protocol": "saml"`), for providers such as AD FS: Kimlik is one service provider at `{PublicUrl}/signin/sso/saml`, with its metadata at `…/metadata`, and accepts only signed responses that answer a request the same browser started.

### Changed

- Kimlik depends on ITfoxtec.Identity.Saml2 (BSD-3-Clause) for SAML, and pins every Microsoft.IdentityModel package to one version, 8.22.0.
- `UserResponse` and `ProfileResponse` gained `PhoneNumber`, and `ClientResponse` gained `AllowTokenExchange`, `BackChannelLogoutUri` and `PreviousSecretExpiresAt`, `PlanResponse` gained `Kind`, `FeatureResponse` gained `Metered`, and `SubscriptionResponse` gained `AddOns` and `FeatureOverrides`; code that constructs them positionally must pass them.
- The Account API refuses changes from any token in which someone else acts for the user, a client that exchanged it as well as an impersonating administrator.
- Sign-in codes are kept per purpose, so codes asked for before the upgrade stop working.

## [0.2.0] - 2026-10-10

Passwordless and phishing-resistant sign-in, stronger client authentication, and support tools for administrators.

### Added

- Passkeys (WebAuthn): sign in with a passkey, from a button or the browser's suggestions in the address field, as two factors that meet MFA requirements (`amr` `["pop", "mfa"]`); add, rename and remove passkeys on the account pages, with a one-time offer after a password sign-in; manage them through the Account and Management APIs, `Kimlik.Client` and the admin panel.
- Email sign-in codes: a one-time code sent by email replaces the password as a first factor (`amr` `["email"]`), with a required second factor still following; sign-up without a password, and removing a password on the account pages (`Kimlik:Accounts:EmailSignIn`, on by default).
- Personal data export (KVKK article 11, GDPR article 15): people download what Kimlik holds about them from the account pages after a recent sign-in, and administrators export it, with the private metadata, through the Management API, `Kimlik.Client` and the admin panel.
- Breached-password checks: new passwords that appear in known data breaches are refused, through Have I Been Pwned's k-anonymity range API (`Kimlik:Accounts:BreachedPasswordCheck`, on by default).
- The device authorization grant (RFC 8628): native clients, such as command-line tools, sign people in through a code they enter on `/connect/verify`; native clients may now have no redirect URI.
- Admin impersonation: administrators with `kimlik.users:impersonate` sign in as a user for support from the admin panel, for up to 30 minutes, under a banner that lets them stop. The account changes nothing meanwhile, tokens carry `act` (RFC 8693) and no refresh token, `KimlikUser.ActorId` names the administrator, and the audit log records the start, the end and everything in between as theirs.
- Keys instead of client secrets: web and service clients can authenticate with `private_key_jwt` (RFC 7523), from a JWK Set of public keys registered through the Management API, the provisioning file or the admin panel; a new secret replaces the keys. Assertions are typed `client-authentication+jwt`.
- Pushed authorization requests (PAR, RFC 9126) at `/connect/par`, which a client can be set to require (`requirePushedAuthorization`).
- Passkeys as the second step: after a password, an email code or another provider, a passkey verifies the second step instead of an authenticator code, and accounts that must use a second factor and have a passkey are no longer made to set up an app (`amr` `[first factor, "pop", "mfa"]`).
- Sign-in links: sign-in code emails also carry a "Sign in" link that fills the code in, in the browser that asked for it and nowhere else; opening it never signs anyone in by itself, so mail scanners cannot use the code.

### Changed

- `ClientResponse` gained `RequirePushedAuthorization` and `JsonWebKeySet`; code that constructs it positionally, such as test doubles, must pass them.
- After the sign-in that `prompt=login` asks for, the authorization request comes back with a protected `kimlik_login_prompted` parameter instead of without the prompt.
- The `kimlik-admin` role also holds the new `kimlik.users:impersonate` permission.

### Fixed

- `auth_time` and `max_age` use the time the user signed in, which renewing the session cookie no longer moves.
- Webhook deliveries that an instance claimed are handed back when it stops, instead of waiting for their lease to run out.

## [0.1.0] - 2026-10-08

The first release: a self-hosted identity and access management server with a .NET SDK.

### Identity and sign-in

- An OpenID Connect provider (OpenIddict): authorization code with PKCE for every client, refresh tokens with rotation and reuse detection, client credentials, discovery, JWKS, user info, end session, introspection and revocation. Signing and encryption keys rotate on their own and are shared by every instance.
- Hosted pages for sign-up, sign-in, email verification, password reset, consent and organization selection, in English and Turkish, with branding, a strict content security policy and rate limits.
- Two-factor authentication with authenticator apps and recovery codes, required for administrators by default, per organization or for everyone; trusted browsers; step-up for sessions that need it; `amr` in tokens.
- Sign-in with Google, Microsoft, Apple and GitHub, without ever linking accounts on an email address alone.
- Account pages for the profile, password, two-factor authentication, connected accounts, signed-in applications and account deletion.
- Profiles with a name, language, picture and time zone, issued as the standard claims of the `profile` scope.

### Access and multi-tenancy

- Permissions and roles, global or per organization, carried in access tokens; system permissions guard Kimlik itself, and nobody can grant access they do not hold.
- Organizations with members, roles and email invitations, and an organization context in tokens.
- Public and private metadata (JSON) on users and organizations: users and members read the public metadata through the Account API, and only the Management API reads the private metadata or changes either.
- Features, plans and subscriptions, with a `plan` claim and an entitlements API.
- API keys for users and organizations, verified by resource servers.

### APIs, integration and operations

- A Management API and an Account API (`/api/v1`) with an OpenAPI 3.1 document.
- Signed webhooks (Standard Webhooks) for user, organization, membership, invitation, subscription and API key events, delivered from an outbox with retries.
- A provisioning file that declares permissions, roles, features, plans, API resources and clients as code.
- An admin panel under `/admin` (Blazor and MudBlazor) for every management task.
- `Kimlik.AspNetCore` for resource servers (tokens and API keys, `RequirePermission`, `RequireFeature`, `KimlikUser`, webhook verification) and `Kimlik.Client` for the Management API.
- An audit log with retention, OpenTelemetry, health checks, and a container image that runs as non-root.
