# Configuration reference

Kimlik reads standard .NET configuration: `appsettings.json`, then environment variables. In an environment variable, `__` separates the levels, so `Kimlik:Server:PublicUrl` becomes `Kimlik__Server__PublicUrl`. Durations are written as `[d.]hh:mm:ss`, such as `00:10:00` for ten minutes or `14.00:00:00` for fourteen days.

Kimlik checks its settings at startup and refuses to start with an invalid one, naming the setting in the error.

## Changing settings at runtime

Some product settings can also change while Kimlik runs, from **Settings** in the admin panel or through `PATCH /api/v1/settings`, without a restart:

- branding: `ProductName`, `LogoUrl` and `PrimaryColor`
- accounts: `Registration`, `RequireVerifiedEmail`, `EmailSignIn`, `BreachedPasswordCheck` and `PasswordMinimumLength`
- MFA: `RequireForAdministrators` and `RequireForEveryone`
- organizations: `UsersCanCreate` and `InvitationLifetime`
- plans: `DefaultUserPlan` and `DefaultOrganizationPlan`
- CAPTCHA: `Provider`, `SiteKey` and `SecretKey`
- social providers: the client ID and secret and `TrustEmail` of Google, Microsoft and GitHub, Microsoft's `Tenant`, and Apple's `ClientId`, `TeamId`, `KeyId`, `PrivateKey` and `TrustEmail`
- login app: `Kimlik:Interactions:LoginUrl`

A value changed at runtime is stored in the database. It overrides `appsettings.json`, but not environment variables or the command line: a setting set there is fixed, and the admin panel shows it as fixed by the environment. Changes are checked as at startup before they are saved. They apply at once on the instance that saves them, and within 15 seconds on the others. Secrets are encrypted with the master key and never shown again. Changing settings takes `kimlik.settings:write` and every other installation-wide system permission, and is audited as `settings.updated`. See [ADR 0002](adr/0002-product-settings-in-the-database.md).

## Required

| Setting | Description |
|---|---|
| `ConnectionStrings:Kimlik` | The PostgreSQL connection string, such as `Host=db;Database=kimlik;Username=kimlik;Password=…`. PostgreSQL 16 or later. |
| `Kimlik:Server:PublicUrl` | The address people and applications reach Kimlik at, such as `https://id.example.com/`. It is the token issuer and the base of every link in emails, so it is never taken from request headers. |
| `Kimlik:Security:MasterKey` | 256 bits in base64 (`openssl rand -base64 32`). It encrypts what Kimlik keeps secret but must read back: token signing keys, the Data Protection key ring, authenticator secrets and webhook secrets. **Back it up**: without it, those cannot be read, and every user must set up two-factor authentication again. The key in `compose.yaml` is public, and Kimlik refuses to start with it unless `PublicUrl` is this machine (`localhost`, a name under it, or a loopback address). |

## Server

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Server:RequireHttps` | `true` | Refuses plain HTTP, and tells browsers to keep to HTTPS for a year (`Strict-Transport-Security`, without subdomains). Turn it off only for local development; behind a proxy that terminates TLS, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` instead, and let only the proxy [reach the port](deployment.md#behind-a-reverse-proxy). |
| `Kimlik:Security:AllowPublishedMasterKey` | `false` | Lets an installation that already runs with the master key of `compose.yaml` start on a public address until the [key is replaced](deployment.md#replacing-the-published-master-key). Never for a new one. |
| `Kimlik:Admin:Enabled` | `true` | Whether this instance serves the admin panel under `/admin`. |
| `Kimlik:Database:MigrateOnStartup` | `true` | Applies migrations, the bootstrap administrator and the provisioning file at startup. Turn it off to run `kimlik migrate` as a deployment step instead. |
| `Kimlik:Provisioning:FilePath` | | A provisioning file to apply whenever the database is prepared; see [provisioning.md](provisioning.md). |

## Bootstrap

| Setting | Description |
|---|---|
| `Kimlik:Bootstrap:AdminEmail` | The first administrator, created while the installation has no administrator. An existing account with this address is promoted only if it has verified the address. |
| `Kimlik:Bootstrap:AdminPassword` | Their password. Set both or neither, and remove them once the administrator has signed in. The password in `compose.yaml` is public, and is refused as its key is. |

## Accounts

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Accounts:Registration` | `Open` | `Open` lets anyone create an account. `InviteOnly` lets people invited to an organization create one, from the invitation's link or by signing in with a provider that verified the invited address. `Disabled` turns sign-up off. Administrators can always create users. |
| `Kimlik:Accounts:RequireVerifiedEmail` | `true` | People confirm their email address before they can sign in. |
| `Kimlik:Accounts:EmailSignIn` | `true` | People can sign in with a one-time code sent to their address instead of a password, sign up without a password, and remove theirs. Off, sign-up takes a password and passwords cannot be removed. |
| `Kimlik:Accounts:NamesAtSignUp` | `true` | The sign-up form asks for a first and a last name. Off, it neither shows nor accepts them, so nobody can sign up with another person's address and put their own words into the email that greets that person by name. |
| `Kimlik:Accounts:BreachedPasswordCheck` | `true` | New passwords that appear in known data breaches are refused, through Have I Been Pwned's Pwned Passwords range API: only the first five characters of the password's SHA-1 hash leave Kimlik. If the service cannot be reached, the password is accepted. Turn it off where Kimlik cannot reach the internet. |
| `Kimlik:Accounts:DefaultRoles` | | Global roles every new user gets, such as `["customer"]`: people who sign up or first sign in with another provider, and users created through the Management API. They cannot carry system permissions. |
| `Kimlik:Accounts:PasswordMinimumLength` | `12` | Between 8 and 128. Kimlik has no composition rules: length makes passwords strong (NIST SP 800-63B). |
| `Kimlik:Accounts:MaxFailedSignInAttempts` | `5` | Wrong passwords or codes in a row before the account is locked. |
| `Kimlik:Accounts:LockoutDuration` | `00:15:00` | How long a locked account stays locked, unless its password is reset. Sign-in answers a locked account like a wrong password, so the lockout reveals no account. |
| `Kimlik:Accounts:SessionLifetime` | `14.00:00:00` | How long a "keep me signed in" session lasts without activity. |

## Two-factor authentication

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Mfa:RequireForAdministrators` | `true` | Accounts that hold a system permission must use a second factor; they set one up at their next sign-in, and the admin panel only accepts sessions verified with one. |
| `Kimlik:Mfa:RequireForEveryone` | `false` | Every account must use a second factor. Organizations can also require one of their members. |
| `Kimlik:Mfa:RememberBrowserFor` | `30.00:00:00` | How long a browser that the user trusts skips the second factor; `00:00:00` turns trusted browsers off. |
| `Kimlik:Mfa:RememberBrowserForAdministrators` | `false` | Whether administrators can trust a browser too. |

## Tokens

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Tokens:AccessTokenLifetime` | `00:10:00` | |
| `Kimlik:Tokens:IdentityTokenLifetime` | `00:10:00` | |
| `Kimlik:Tokens:AuthorizationCodeLifetime` | `00:05:00` | |
| `Kimlik:Tokens:RefreshTokenLifetime` | `14.00:00:00` | Sliding: each use of a refresh token issues one with this lifetime. |
| `Kimlik:Tokens:RefreshTokenAbsoluteLifetime` | `90.00:00:00` | However often it is used, a session ends after this long. |
| `Kimlik:Tokens:RefreshTokenReuseLeeway` | `00:00:30` | A refresh token used again within this time, as by a retrying client, is not taken for theft. |
| `Kimlik:Tokens:Keys:RotationInterval` | `90.00:00:00` | How often signing and encryption keys are replaced. |
| `Kimlik:Tokens:Keys:PrepublishPeriod` | `2.00:00:00` | How long a new key is published before it signs, so that resource servers have it cached in time. |
| `Kimlik:Tokens:Keys:RetentionPeriod` | `90.00:00:00` | How long a replaced key keeps validating; it must cover the absolute refresh token lifetime. |

## Organizations, plans and audit

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Organizations:UsersCanCreate` | `true` | Whether any user can create an organization through the Account API. |
| `Kimlik:Organizations:CreatorRoles` | `["kimlik-org-admin"]` | The roles the creator of an organization gets in it. |
| `Kimlik:Organizations:InvitationLifetime` | `7.00:00:00` | |
| `Kimlik:Plans:DefaultUserPlan` | | The plan of users without a current subscription, by key. |
| `Kimlik:Plans:DefaultOrganizationPlan` | | The plan of organizations without a current subscription. |
| `Kimlik:Plans:ExpirationInterval` | `00:05:00` | How often ended subscriptions are marked expired. Entitlements never wait for it. |
| `Kimlik:Audit:RetentionPeriod` | `365.00:00:00` | How long audit events are kept. |

## Email

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Email:FromAddress` | | The sender of verification, password reset and invitation emails. Without it and an SMTP host, emails wait in the outbox, with a warning in the log, and go out once email is configured. |
| `Kimlik:Email:FromName` | the product name | |
| `Kimlik:Email:Smtp:Host` | | |
| `Kimlik:Email:Smtp:Port` | `587` | |
| `Kimlik:Email:Smtp:Username`, `Kimlik:Email:Smtp:Password` | | |
| `Kimlik:Email:Smtp:Security` | `Auto` | `Auto`, `StartTls`, `SslOnConnect` or `None`. |

## Text messages

Phone numbers on accounts and sign-in with texted codes ([design §10.9](design.md#109-phone-numbers-and-sms-codes)). Without a provider, nothing offers them. Keep credentials in environment variables or a secret store, such as `Kimlik__Sms__Twilio__AuthToken`.

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Sms:Provider` | `None` | `Netgsm`, `IletiMerkezi` or `Twilio`. Kimlik refuses to start when the chosen provider is missing a setting it needs. |
| `Kimlik:Sms:DefaultCountryCode` | | The country calling code of numbers written without one, such as `90` for `0532 123 45 67`. Without it, numbers start with `+` or `00`. |
| `Kimlik:Sms:AllowedCountryCodes` | the default country | The country calling codes texts may go to, such as `["90", "49"]`. When empty, texts go only to `DefaultCountryCode`, or anywhere when that is not set either. Limiting them guards against SMS pumping fraud. |
| `Kimlik:Sms:Netgsm:Username`, `Kimlik:Sms:Netgsm:Password` | | The subscriber number or API sub-user and its password, for Netgsm's REST v2 API. |
| `Kimlik:Sms:Netgsm:Header` | | The sender name (`msgheader`) approved in the Netgsm panel. |
| `Kimlik:Sms:Netgsm:AppName` | | Optional; the application name in Netgsm's reports. |
| `Kimlik:Sms:IletiMerkezi:ApiKey`, `Kimlik:Sms:IletiMerkezi:ApiHash` | | The API key and the hash next to it, from Settings, Security, API access in the İleti Merkezi panel. İleti Merkezi sends to Turkish numbers only. |
| `Kimlik:Sms:IletiMerkezi:Sender` | | The sender name approved in the panel. |
| `Kimlik:Sms:Twilio:AccountSid`, `Kimlik:Sms:Twilio:AuthToken` | | |
| `Kimlik:Sms:Twilio:From` or `Kimlik:Sms:Twilio:MessagingServiceSid` | | The number texts come from, in E.164, or a messaging service that picks it. |

Netgsm and İleti Merkezi send the codes as informational messages (İYS `0`), which need no marketing consent.

## Bot protection

A CAPTCHA on the forms bots go for ([design §10.10](design.md#1010-bot-protection)). When the provider cannot be reached, forms go through, with a warning in the log.

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Captcha:Provider` | `None` | `Turnstile` (Cloudflare), `HCaptcha` or `Recaptcha` (v2, the checkbox). |
| `Kimlik:Captcha:SiteKey`, `Kimlik:Captcha:SecretKey` | | From the provider's dashboard; required with a provider. |
| `Kimlik:Captcha:Forms` | `SignUp`, `PasswordReset`, `SignInCode` | The forms to guard; add `SignIn` to guard the password sign-in too. |

## Branding

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Branding:ProductName` | `Kimlik` | Shown on the hosted pages, in emails and in authenticator apps. |
| `Kimlik:Branding:LogoUrl` | | An image shown at the top of the hosted pages instead of the product name. |
| `Kimlik:Branding:PrimaryColor` | `#4f46e5` | The accent color of the hosted pages and emails. |
| `Kimlik:Branding:StylesheetPath` | | A CSS file that the hosted pages load after their own styles, such as `/config/kimlik.css` mounted into the container. It must exist when Kimlik starts; Kimlik reads it once, so a change takes a restart, and serves it itself, so the content security policy allows it. |
| `Kimlik:Branding:HomeUrl` | | The application that people come from. Their account page links back to it with the page's language in `ui_locales`. |
| `Kimlik:Branding:PrivacyUrl` | | The privacy notice, linked at the foot of the hosted pages with the page's language in `ui_locales`. |

## Sign-in with other providers

[sign-in.md](sign-in.md) explains how this works for people who already have an account. A provider is offered on the sign-in page once its client ID is set. Register `{PublicUrl}/signin/external/callback/{provider}` with it as the redirect URI, where `{provider}` is `google`, `microsoft`, `apple` or `github`.

| Setting | Description |
|---|---|
| `Kimlik:SocialLogin:Google:ClientId`, `…:ClientSecret` | An OAuth client of type "Web application" in the Google Cloud console. |
| `Kimlik:SocialLogin:Microsoft:ClientId`, `…:ClientSecret` | An app registration in Microsoft Entra, with a "Web" redirect URI and a client secret. |
| `Kimlik:SocialLogin:Microsoft:Tenant` | `common` (default) for work, school and personal accounts; `organizations`, `consumers` or one tenant's ID to narrow it. |
| `Kimlik:SocialLogin:GitHub:ClientId`, `…:ClientSecret` | An OAuth app in GitHub's developer settings. |
| `Kimlik:SocialLogin:Apple:ClientId` | The Services ID set up for Sign in with Apple. Apple requires HTTPS, also in development. |
| `Kimlik:SocialLogin:Apple:TeamId`, `…:KeyId`, `…:PrivateKey` | The team ID, and the ID and PEM text of a key with Sign in with Apple enabled; Kimlik signs its client secret with it. |
| `Kimlik:SocialLogin:{Provider}:TrustEmail` | Whether an address the provider verified counts as verified in Kimlik. On for Google, Apple and GitHub; off for Microsoft, which does not verify every address. |

## Login app

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Interactions:LoginUrl` | | A sign-in page of your own. Authorization requests that need a sign-in go there with a `login_challenge` instead of to the hosted sign-in page; see [sign-in.md](sign-in.md#sign-in-pages-of-your-own). |

## Webhooks and the outbox

| Setting | Default | Description |
|---|---|---|
| `Kimlik:Webhooks:AllowPrivateNetworks` | `false` | Lets webhooks reach endpoints on the local machine and private networks. Off, Kimlik refuses to connect to loopback, private, link-local (cloud metadata among them) and other non-public addresses, whatever the endpoint's name resolves to. Development turns it on. |
| `Kimlik:Webhooks:Timeout` | `00:00:10` | How long an endpoint has to answer. |
| `Kimlik:Webhooks:RetryDelays` | about 21 hours | The waits before each retry, as a list: `Kimlik__Webhooks__RetryDelays__0=00:00:10`, `…__1=00:01:00` and so on. The delivery fails once they are used up. |
| `Kimlik:Webhooks:RetentionPeriod` | `30.00:00:00` | How long the delivery log is kept. |
| `Kimlik:Webhooks:PollingInterval`, `Kimlik:Webhooks:BatchSize` | `00:00:05`, `20` | How often other instances' deliveries and retries are looked for, and how many at a time. |
| `Kimlik:Outbox:PollingInterval`, `Kimlik:Outbox:BatchSize` | `00:00:05`, `20` | The same for emails and other side effects. |
| `Kimlik:Outbox:MaxAttempts` | `10` | |
| `Kimlik:Outbox:RetentionPeriod` | `7.00:00:00` | How long messages are kept once they are delivered, or failed on every attempt. |

## Rate limits

Per client address (IPv6 by /64), per minute.

| Setting | Default | Applies to |
|---|---|---|
| `Kimlik:RateLimits:SignInsPerMinute` | `10` | Passwords and second-factor codes on the hosted pages, and passwords and codes confirmed on the account pages |
| `Kimlik:RateLimits:SignUpsPerMinute` | `10` | Sign-ups |
| `Kimlik:RateLimits:EmailRequestsPerMinute` | `5` | Requests for verification and password reset emails |
| `Kimlik:RateLimits:TextRequestsPerMinute` | `5` | Requests that text a code to a phone number being added to an account |
| `Kimlik:RateLimits:ProtocolRequestsPerMinute` | `300` | The token, introspection and revocation endpoints |

## Observability

| Setting | Description |
|---|---|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Exports traces, metrics and logs over OTLP, such as to an OpenTelemetry Collector. Without it, nothing is exported. The other standard `OTEL_*` variables apply too. |
| `Logging:LogLevel:*` | The usual .NET log levels. |
