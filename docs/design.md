| `/provisioning` | Import and export the access model |# Kimlik: Project Design Document

> **Status:** Draft for review · **Last updated:** 2026-10-07 · **License:** Apache-2.0

Kimlik ("identity" in Turkish) is an open-source, self-hosted identity and access management server. Deploy one container next to PostgreSQL and your application gets:

- a standards-compliant OpenID Connect provider with multi-factor authentication
- user and organization management
- role-based access control
- plans and entitlements
- service clients, API keys and webhooks
- an admin panel and a .NET SDK

This document records the product vision, scope, architecture and engineering conventions to agree on before development starts. After approval, significant changes are recorded as ADRs in `docs/adr/`.

## Contents

1. [Vision](#1-vision)
2. [Decision summary](#2-decision-summary)
3. [Core concepts](#3-core-concepts)
4. [Scope](#4-scope)
5. [Key flows](#5-key-flows)
6. [Architecture](#6-architecture)
7. [Data model](#7-data-model)
8. [Protocol and token design](#8-protocol-and-token-design)
9. [API design](#9-api-design)
10. [Security](#10-security)
11. [Non-functional requirements](#11-non-functional-requirements)
12. [Developer experience and SDK](#12-developer-experience-and-sdk)
13. [Deployment and operations](#13-deployment-and-operations)
14. [Engineering conventions](#14-engineering-conventions)
15. [Technology stack](#15-technology-stack)
16. [Roadmap](#16-roadmap)
17. [Open questions and risks](#17-open-questions-and-risks)

---

## 1. Vision

### 1.1 Problem

Almost every new application rebuilds the same identity plumbing: sign-up and sign-in, password resets, roles and permissions, tokens, service-to-service authentication, subscription plans and API keys. The work is repetitive, easy to get subtly wrong, and critical to security. Teams either spend weeks building it or adopt a heavyweight identity provider and still write authorization and plan management themselves.

### 1.2 Solution

Kimlik is a ready-to-run identity server that handles both **authentication** and **authorization** for one application:

- A full OpenID Connect provider (OAuth 2.x authorization server) with hosted sign-in pages that can be themed.
- Users, organizations, roles, permissions, plans and entitlements, all managed in one place.
- Tokens that any stack can validate, plus a .NET SDK that reduces integration to a few lines of code.

### 1.3 Target users

| Persona | Needs |
|---|---|
| **Application developer** (primary) | Add sign-in, roles, permissions and plans to a new application in hours, and protect APIs with standard JWT validation. |
| **Operator / administrator** | Manage users, organizations, roles, plans and clients from an admin panel, and audit what happened. |
| **End user** | Sign up, sign in with a password or a social account, recover access, and manage their account and organizations. |

### 1.4 Positioning

The identity space already has strong products: Keycloak (Java), Zitadel and Ory (Go), Logto (TypeScript), and SaaS offerings such as Auth0 and Clerk. The .NET ecosystem has no open-source, ready-to-run equivalent:

- Duende IdentityServer is commercially licensed.
- OpenIddict describes itself as a framework, not a turnkey product.
- ABP's identity module is tied to the ABP framework.

Kimlik stands out in four ways:

1. **.NET-native and lightweight.** It needs one container and PostgreSQL. There is no JVM, and no cache or message broker is required.
2. **Authorization is built in, not just authentication.** It covers permissions, global and organization-scoped roles, and plans with features and limits.
3. **Standards first.** OpenID Connect and OAuth are implemented through OpenIddict, so applications in any language can consume Kimlik tokens.
4. **Developer experience.** It ships with sensible defaults, a provisioning file for configuration as code, a .NET SDK and clear documentation.

### 1.5 Non-goals

- Processing payments or managing invoices. External billing systems update subscriptions through the API.
- Hosting several isolated applications (realms or tenants) in one installation. One installation serves one application, and separate products use separate installations.
- LDAP or Active Directory user federation.
- Relationship-based or attribute-based authorization engines in the style of Zanzibar or OpenFGA. Kimlik provides RBAC with organization scoping.

---

## 2. Decision summary

Decisions agreed during the initial brainstorming on 2026-10-07:

| Topic | Decision |
|---|---|
| Product model | Full OpenID Connect provider with hosted sign-in pages. Interactive clients use authorization code + PKCE. |
| Installation scope | One installation serves one application: one user pool, one permission catalog, many clients. |
| User structure | Individual users with optional organizations. A user can belong to many organizations, with different roles in each. |
| Plans | Plans with entitlements (features and limits). No payment processing. |
| Protocol engine | OpenIddict 7.x (Apache-2.0). |
| Credential management | ASP.NET Core Identity for users only. Roles are Kimlik's own model. |
| MVP sign-in methods | Email + password, and social login (Google, Microsoft, Apple, GitHub). |
| Multi-factor authentication | In the MVP: TOTP authenticator apps and recovery codes. Required for administrators by default; can be enforced for the whole installation or per organization. |
| MVP platform features | Admin panel, .NET SDK, API keys, webhooks. |
| Admin panel | Blazor. |
| License | Apache-2.0. |
| Language | English for code, API, documentation and commits. Hosted pages and emails are localized in English and Turkish. |
| Documentation | Markdown in the repository (`docs/`), with ADRs for later decisions. |
| Platform | C# 14, .NET 10 (LTS), ASP.NET Core 10, EF Core 10, PostgreSQL. |

---

## 3. Core concepts

| Concept | Definition |
|---|---|
| **User** | A person who can sign in. All users live in the installation's single user pool. |
| **Organization** | An optional group of users, such as a company, workspace or team. |
| **Membership** | A user's participation in an organization. It carries the user's organization-scoped roles. |
| **Permission** | An atomic capability defined by the application, written as `resource:action` (for example `invoices:read` or `projects.members:invite`). |
| **Role** | A named set of permissions. *Global* roles are assigned to users and service clients directly. *Organization* roles are assigned through memberships. |
| **Feature** | An entitlement defined by the application. It is either a *boolean* feature (`export_pdf`) or a numeric *limit* (`max_projects`). |
| **Plan** | A named set of feature values, such as Free, Pro or Enterprise. |
| **Subscription** | The assignment of a plan to a subscriber (a user or an organization), with a status and a period. |
| **Client** | An application that requests tokens. Clients are either public (SPA, mobile, desktop) or confidential (server-side web app, service). |
| **Service client** | A confidential client that uses the client credentials grant. It holds global roles, so its tokens carry permissions the same way a user's tokens do. |
| **API resource** | An API protected by Kimlik tokens. It is identified by an audience and exposed as a scope. |
| **API key** | A long-lived secret issued to a user or an organization for calling the application's API. It is limited to a set of permissions. |
| **Webhook endpoint** | A URL in the application that receives signed event notifications. |
| **Audit event** | An immutable record of a security-relevant action. |
| **System permission** | A permission in the reserved `kimlik.` namespace (for example `kimlik.users:write`). System permissions grant access to Kimlik's own Management API and admin panel. |

**Key formats.** Permission keys match `^[a-z][a-z0-9_-]*(\.[a-z][a-z0-9_-]*)*:[a-z][a-z0-9_-]*$`. Role, feature and plan keys match `^[a-z][a-z0-9_-]{0,63}$`. The `kimlik.` prefix for permissions and the `kimlik-` prefix for roles are reserved.

---

## 4. Scope

### 4.1 MVP

**Authentication (hosted pages)**

- Sign-up with email and password. The registration mode is open, invite-only or disabled.
- Email verification, forgot password, password reset and password change.
- Password policy with a configurable minimum length (default 12) and no composition rules by default. Account lockout after repeated failures, rate limiting per network address, and a per-account cooldown on account emails.
- Social login with Google, Microsoft, Apple and GitHub, with safe account linking ([§10.3](#103-social-login-and-account-linking)).
- Multi-factor authentication with TOTP authenticator apps (RFC 6238) and single-use recovery codes. MFA applies after every primary sign-in method, including social login.
- MFA policies: optional for users, required for administrators by default, and enforceable for the whole installation or per organization. Users who fall under a requirement enroll during sign-in.
- An optional "remember this browser" period that skips the second factor on trusted browsers. It is configurable and disabled for administrators by default.
- Single sign-on session, "remember me", and RP-initiated sign-out.
- A consent screen for third-party clients. First-party clients skip consent.
- An organization picker for clients that require an organization context.
- Account pages for profile, password, two-factor authentication, connected social accounts, active sessions and account deletion.
- Localization in English and Turkish. Theming through configuration: product name, logo, primary color and custom CSS.

**OpenID Connect / OAuth (OpenIddict)**

- Discovery, JWKS, authorization, token, userinfo, end-session, introspection and revocation endpoints.
- Grants: authorization code with PKCE, refresh token and client credentials.
- Refresh token rotation with reuse detection.
- JWT access tokens (RFC 9068), signed with keys that Kimlik manages ([§8.6](#86-keys-and-secrets)).
- Client presets: SPA, native/mobile, web app and service.

**Users**

- Create, read, update, search, list and delete users. Suspend and reactivate them.
- Mark an email as verified, trigger a password reset, reset MFA for a user who lost their device, view and revoke sessions, and view linked logins.
- Public and private metadata (JSON) per user.

**Organizations**

- Create, update and delete organizations, each with a unique slug and metadata.
- Memberships with organization roles. Invitations by email, which can expire, be resent and be revoked. Members can leave an organization.
- The active organization is carried in tokens ([§8.5](#85-organization-context)).
- Organization admins can manage their organization through the Account API, gated by organization-scoped system permissions.

**Access control**

- A permission catalog containing the application's permissions plus the reserved system permissions.
- Global and organization roles. Roles can be assigned to users, memberships and service clients.
- Effective permissions are embedded in access tokens.
- Default roles for new users and for organization creators.
- A built-in `kimlik-admin` role. Custom administrative roles can be built from subsets of system permissions.

**Plans and entitlements**

- A feature catalog (boolean features and limits), and plans that set a value for each feature.
- Subscriptions for users or organizations with the statuses `trialing`, `active`, `canceled` (still active until the period ends) and `expired`. Each subscription can hold an external billing reference and keeps its history.
- A default plan for new users and new organizations. Subscriptions expire automatically.
- An entitlements API and a `plan` claim in tokens.

**Service clients and API keys**

- Service clients with a client secret and global roles. The secret can be regenerated.
- API keys owned by a user or an organization. A key is shown once, stored hashed and scoped to a set of permissions. It can have an expiry date, tracks when it was last used, and can be revoked. Resource servers check keys through a verification endpoint.

**Webhooks**

- Endpoints with event filters and secrets, signed according to the Standard Webhooks specification.
- Delivery through a transactional outbox, with retries and exponential backoff.
- A delivery log, manual redelivery and test events.

**Audit log**

- Records sign-in activity, credential changes and administrative changes.
- Queryable in the admin panel and through the API. Retention is configurable.

**Management and Account APIs**

- REST/JSON under `/api/v1`, with an OpenAPI 3.1 document and the Scalar UI.
- The Management API is secured by system permissions, held by admin users or service clients.
- The Account API (`/api/v1/me`) serves signed-in users.

**Admin panel (Blazor)**

- Screens for users, organizations, roles and permissions (with a matrix view), features and plans, subscriptions, clients, API keys, webhooks and deliveries, and the audit log.

**Provisioning (configuration as code)**

- A JSON file that defines permissions, roles, features, plans and clients. It is applied idempotently at startup or through the API, and the current model can be exported back to the same format.

**.NET SDK**

- `Kimlik.AspNetCore` integrates a resource server: JWT and API key authentication, permission and feature requirements, and a current-user accessor.
- `Kimlik.Client` is a typed Management API client that handles tokens automatically.
- A helper for verifying webhook signatures.

**Operations**

- Docker image, Docker Compose example, health checks, OpenTelemetry and database migrations.

### 4.2 Later phases

The backlog, roughly in priority order:

1. Applying for OpenID Foundation certification, once the suite has been run against a public deployment.

Done since the MVP: passkeys, as a sign-in of their own and as the second step (M9, M15, [§10.4](#104-passkeys)); email sign-in codes, links and accounts without a password (M10, M16, [§10.5](#105-email-sign-in-codes)); personal data export (M11, [§10.7](#107-privacy-kvkkgdpr)); the device authorization grant and breached-password checks (M12, [§8.8](#88-device-authorization), [§10.2](#102-credentials)); admin impersonation (M13, [§10.6](#106-administrative-security)); `private_key_jwt` and PAR (M14, [§8.2](#82-grants-and-client-authentication)); phone numbers and SMS codes (M17, [§10.9](#109-phone-numbers-and-sms-codes)); token exchange (M18, [§8.9](#89-token-exchange)); back-channel logout (M19, [§8.10](#810-back-channel-logout)); add-ons and entitlement overrides (M20, [§5.7](#57-add-ons-and-custom-deals)); CAPTCHA and step-up with `acr_values` (M21, [§10.10](#1010-bot-protection), [§8.11](#811-authentication-context)); usage metering (M22, [§5.8](#58-usage-metering)); secret rotation with overlap (M23, [§8.2](#82-grants-and-client-authentication)); enterprise SSO over OpenID Connect and SAML (M24, M26, [§10.11](#1011-enterprise-single-sign-on)); organization pages (M25, [§6.4](#64-hosted-ui)); product settings and social providers changed at runtime (M27, M28, [§6.8](#68-configuration)); login apps (M29, [§10.12](#1012-login-apps)); the JavaScript SDK (M30, [§12.6](#126-javascript-and-typescript-kimliknode)); organization components (M31, [§12.7](#127-organization-components-kimlikelements)); readiness for OpenID certification (M32, [§8.12](#812-openid-certification)); the Helm chart (M33, [§13](#13-deployment-and-operations)); DPoP (M34, [§8.13](#813-dpop)).

### 4.3 Out of scope

Payments, multi-realm hosting, LDAP federation, ReBAC/ABAC engines, and acting as a SAML identity provider.

---

## 5. Key flows

### 5.1 Developer onboarding

1. Run `docker compose up` to start Kimlik and PostgreSQL.
2. Kimlik creates the first administrator from the bootstrap settings.
3. Define permissions, roles, features and plans in a provisioning file, or through the admin panel or the API.
4. Register clients, for example `web` (an SPA), `orders-api` (an API resource) and `billing-worker` (a service client).
5. Protect the API with the SDK:

   ```csharp
   builder.Services.AddKimlik(options =>
   {
       options.Authority = "https://id.example.com";
       options.Audience = "orders-api";
   });

   app.MapGet("/invoices", ListInvoices).RequirePermission("invoices:read");
   app.MapPost("/exports", CreateExport).RequireFeature("export_pdf");
   ```

6. Sign users in from the frontend with any OpenID Connect client library, such as oidc-client-ts, AppAuth or the ASP.NET Core OpenID Connect handler.

### 5.2 End-user sign-in (authorization code + PKCE)

```
App ── GET /connect/authorize?client_id=web&response_type=code
         &scope=openid profile email offline_access orders
         &code_challenge=…&organization=acme ─────────────────▶ Kimlik
Kimlik: no session → hosted sign-in → (second factor) → (organization picker) → (consent, third-party only)
Kimlik ── 302 redirect_uri?code=… ─────────────────────────────▶ App
App ── POST /connect/token (code + code_verifier) ─────────────▶ Kimlik
App ◀── id_token + access_token (JWT) + refresh_token
App ── Bearer access_token ────────────────────────────────────▶ Orders API
Orders API validates the JWT locally using cached JWKS keys.
```

With `prompt=create` (Initiating User Registration via OpenID Connect 1.0), people who are not signed in go to the sign-up form instead of the sign-in page.

### 5.3 Switching the active organization

- **Standard:** re-authorize with `organization=<id or slug>` and `prompt=none`. The existing SSO session is reused.
- **Kimlik extension:** use the `refresh_token` grant with an `organization` parameter. Kimlik checks the membership again and issues tokens for the new context without a redirect.

### 5.4 Service to service

```
billing-worker ── POST /connect/token (client_credentials, scope=orders) ──▶ Kimlik
billing-worker ◀── access_token carrying the client's permissions
billing-worker ── Bearer access_token ──▶ Orders API
```

### 5.5 API keys

```
Customer ── Authorization: Bearer kmk_… ──▶ Orders API (SDK)
Orders API ── POST /api/v1/api-keys/verify (result cached briefly) ──▶ Kimlik
Orders API ◀── owner, permissions, plan → same ClaimsPrincipal shape as for a JWT
```

The resource server authenticates to Kimlik as a service client holding `kimlik.api_keys:verify`. The SDK handles this automatically.

- **Format:** `kmk_` followed by 256 random bits in base64url. Kimlik keeps the first 12 characters to show and a SHA-256 hash to look the key up; the secret is shown once.
- **Permissions:** only the application's, never `kimlik.*`, and only ones the creator holds: a user their global permissions, an organization member their permissions in the organization (creating organization keys takes `kimlik.org.api_keys:write`).
- **Owner:** a user's key acts for the user and keeps only the permissions the user still holds; it stops working while the user is suspended. An organization's key acts on its own behalf and outlives the member who created it. Owners have at most 100 keys that are not revoked.
- **In the resource server:** the principal looks like one from an access token: `sub` (the user, or the key itself for an organization's key), `permissions`, `org_id`, `plan`, plus `api_key_id`. The SDK caches each verification for 30 seconds by default, so a revoked key can work that much longer.

### 5.6 Plan change from external billing

```
Stripe/iyzico ── billing webhook ──▶ Application backend
Application backend ── PATCH /api/v1/subscriptions/{id} ──▶ Kimlik
Kimlik ── subscription.updated (signed webhook) ──▶ Application backend
The next token refresh carries the new plan claim.
```

### 5.7 Add-ons and custom deals

Some subscribers get more than their plan: they buy add-ons, such as extra seats, or sign a deal with limits of their own.

- **Add-ons** are plans of the `addOn` kind, kept in the same catalog. A subscription takes any number of them, each with a quantity. A boolean feature that an add-on turns on is on; a limit grows by the add-on's value for each unit, and an add-on that makes it unlimited makes it unlimited. Add-ons are not subscribed to on their own, and plans of the `base` kind are not add-ons.
- **Overrides** set a feature's value for one subscription, whatever its plan and add-ons say, in the same form as plan values.
- **Effective entitlements** are the plan's values, then the add-ons, then the overrides. The entitlements API returns them, and webhooks report changes as `subscription.updated`.
- **Tokens** still carry only the `plan` key. A subscription with add-ons or overrides adds `custom_entitlements: true`, and the SDK then reads that subscriber's entitlements from the API, cached, instead of the plan definition. API key principals carry the same flag.
- **Billing** stays outside Kimlik: the billing system sets the add-ons and overrides as it sets the plan, through the Management API.

### 5.8 Usage metering

Some limits count use rather than things: API calls or messages a month.

- **Metered limits.** A limit feature can be metered: plans then set how much a subscriber may use each calendar month, in UTC, with `null` for unlimited, and add-ons and overrides apply as to other limits.
- **Recording.** Backends report use to `POST /api/v1/usage`: the subscriber, the feature and a quantity. With `enforce`, Kimlik records it only if the month's use stays within the limit, atomically, and answers `usage.limit_reached` otherwise; without it, use is recorded as it happened. An `idempotencyKey` makes a retry within a day count once. The answer gives the month's use, its limit and what remains.
- **Reading.** `GET /api/v1/usage/{subscriberType}/{id}` gives the month's use and limit of every metered feature, and the admin panel shows it on users and organizations.
- **SDK.** `IKimlikUsage` in `Kimlik.AspNetCore` consumes or records use for the caller's subscriber, through `Kimlik.Client`.
- **Permissions.** `kimlik.usage:write` records use and `kimlik.usage:read` reads it.
- **Storage.** One counter per subscriber, feature and month, kept for 13 months; idempotency keys for a day.

---

## 6. Architecture

### 6.1 Overview

Kimlik is a modular monolith: one deployable process, organized internally by feature. PostgreSQL is its only required stateful dependency.

```
                 ┌──────────────────────────── Kimlik.Server ─────────────────────────────┐
 Browser/mobile ▶│ Hosted UI (Razor Pages)        Protocol endpoints (OpenIddict)         │
                 │ /signin /signup /account …     /connect/*  /.well-known/*              │
 Administrators ▶│ Admin panel (Blazor, /admin)                                           │
 App backends   ▶│ Management & Account API (Minimal APIs, /api/v1)                       │
                 │──────────────────────── Application (use cases) ───────────────────────│
                 │──────────────────────── Domain model ──────────────────────────────────│
                 │ Infrastructure: EF Core, Identity & OpenIddict stores, email, outbox,  │
                 │ background workers, caching, key management                            │
                 └───────────────────────────────────┬────────────────────────────────────┘
                                                     │
                                                PostgreSQL

Resource servers (Kimlik.AspNetCore) validate JWTs with cached JWKS keys and verify API keys through the API.
Kimlik delivers signed webhooks to application backends.
```

### 6.2 Solution structure

```
Kimlik/
├─ Kimlik.slnx
├─ global.json · Directory.Build.props · Directory.Packages.props · .editorconfig · compose.yaml · compose.production.yaml
├─ src/
│  ├─ Kimlik.Domain/          Entities, value objects, domain rules and errors
│  ├─ Kimlik.Contracts/       Public API request/response models (shared with the SDK)
│  ├─ Kimlik.Application/     Use cases grouped by feature, ports, authorization checks
│  ├─ Kimlik.Infrastructure/  EF Core/PostgreSQL, Identity & OpenIddict stores, email,
│  │                          outbox, background workers, caching, key management
│  ├─ Kimlik.Admin/           Blazor admin panel (Razor class library)
│  └─ Kimlik.Server/          Host: protocol endpoints, hosted UI, APIs, composition root
├─ sdk/
│  ├─ Kimlik.AspNetCore/      Resource-server integration
│  └─ Kimlik.Client/          Typed Management API client
├─ tests/
│  ├─ Kimlik.Domain.Tests/
│  ├─ Kimlik.Application.Tests/
│  ├─ Kimlik.Server.Tests/    Integration and protocol end-to-end tests (Testcontainers)
│  └─ Kimlik.AspNetCore.Tests/
├─ samples/                   Sample API, SPA and worker
├─ deploy/                    Deployment examples (production Compose, Helm later)
└─ docs/                      Design, ADRs, guides
```

Projects are added when their first code lands, so the solution grows milestone by milestone. M0 contains Infrastructure, Server and Server.Tests.

**Dependency rules** (enforced by architecture tests):

| Project | May depend on |
|---|---|
| Domain | Nothing, except `Microsoft.Extensions.Identity.Stores` for the Identity user base type |
| Contracts | Nothing |
| Application | Domain, Contracts. Also EF Core (without a provider), `Microsoft.Extensions.Identity.Core`, and OpenIddict's abstractions (its managers, for changes) and EF Core entity models (for queries), but never ASP.NET Core or Npgsql. |
| Infrastructure | Application, Domain |
| Admin | Application, Contracts |
| Server | All projects (composition root) |
| Client (SDK) | Contracts |
| AspNetCore (SDK) | Contracts, Client |

**Feature folders** inside the Application project:

```
Kimlik.Application/
├─ Users/
│  ├─ CreateUser.cs        One use case per file: input, handler, mapping
│  ├─ SuspendUser.cs
│  ├─ ListUsers.cs
│  └─ UserErrors.cs
├─ Organizations/
├─ Access/                 Roles and permissions
├─ Plans/
├─ Clients/
├─ ApiKeys/
├─ Webhooks/
├─ Audit/
└─ Common/                 Result, Error, paging, actor context
```

### 6.3 Request handling

1. An endpoint (Minimal API) or a Blazor component receives the input. Shape validation uses the built-in .NET 10 validation (data annotations).
2. A use-case handler checks the actor's permissions, loads aggregates and applies domain logic. Each handler is a plain class that serves exactly one use case.
3. A single `SaveChangesAsync` call commits the state changes, audit events and outbox messages in one transaction.
4. The handler returns a `Result<T>`. The endpoint maps failures to RFC 9457 problem details.

Principles:

- **No mediator library.** Handlers are injected directly. Cross-cutting concerns are written explicitly or applied through endpoint filters.
- **No repositories over EF Core.** `DbContext` is the unit of work. Handlers query through an `IKimlikDbContext` interface, using projections and `AsNoTracking` for reads.
- **Expected failures are results, not exceptions.** Every error has a stable code, such as `user.email_taken`. Exceptions are reserved for bugs and infrastructure failures and are handled globally.
- **Authorization lives in the Application layer.** The admin panel and the Management API share the same checks. Endpoint policies add a second layer.
- **Explicit mapping.** No AutoMapper. Mapping is written by hand next to the use case.

### 6.4 Hosted UI

- Razor Pages, rendered on the server with minimal JavaScript (progressive enhancement).
- Anti-forgery tokens on every form and a strict Content Security Policy with nonces. Pages run no script, except the first-party passkey script on the pages that need it ([§10.4](#104-passkeys)).
- Localization through resource files, and theming through CSS custom properties driven by configuration.
- Accessibility target: WCAG 2.2 AA.
- **Organizations.** The account pages list the user's organizations and the invitations to their address, which they accept or decline, and let them create organizations when `Kimlik:Organizations:UsersCanCreate` allows and leave them. Each organization's page offers what the member's organization roles allow, as the Account API does: renaming or deleting it (`kimlik.org.settings:write`), seeing its members and invitations (`kimlik.org.members:read`), and inviting people, sending invitations again, revoking them, changing members' roles and removing members (`kimlik.org.members:write`). Members give only roles whose `kimlik.org.*` permissions they hold themselves, and manage only members who hold none that they lack. Apps link people to `/account/organizations/{id}` to manage an organization without building the screens themselves.

### 6.5 Admin panel

- Blazor in the Interactive Server render mode, with MudBlazor components. The same process serves it under `/admin`.
- It reuses the hosted sign-in session and requires system permissions.
- It calls Application handlers in-process, so business rules and authorization are shared with the Management API.
- It can be disabled per instance (`Kimlik:Admin:Enabled`), for example to expose it only on an internal instance. Multi-instance deployments need sticky sessions for it.
- Every operation runs in a service scope of its own, as the signed-in administrator, after checking the system permission the matching Management API endpoint requires. The circuit rechecks the session every minute: a changed security stamp or lost access ends it.
- Its pages get their own content security policy: Blazor and MudBlazor need scripts from Kimlik and inline styles, which the hosted pages' policy forbids.

### 6.6 Background processing

Hosted services run inside the same process and can be disabled per instance:

- **Outbox dispatcher:** webhooks, emails and cache invalidation. Messages carry personal data, such as phone numbers, so they are deleted a week after they were delivered or failed for good (`Kimlik:Outbox:RetentionPeriod`).
- **Webhook delivery:** retries failed deliveries.
- **Periodic jobs:** token pruning, subscription expiration, invitation expiry, audit retention and signing key rotation.

PostgreSQL acts as the queue (`FOR UPDATE SKIP LOCKED`), and periodic jobs take advisory locks. Multiple instances can therefore run safely without an external broker or scheduler.

### 6.7 Caching

HybridCache provides an in-memory layer, plus an optional layer on Redis (or a compatible server such as Valkey) for multi-instance deployments.

- **What is cached:** role-to-permission maps, plan entitlements, client metadata and API key verification results.
- **Invalidation:** entries are removed by tag when the outbox processes a change. Without a distributed cache, TTLs limit how stale an entry can get.
- **Exceptions:** security-critical checks (user status, token revocation) always read from the database.

### 6.8 Configuration

- **Infrastructure configuration** comes from standard .NET configuration: `appsettings.json` and environment variables named `Kimlik__Section__Key`. This covers the connection string, master key, SMTP, social provider credentials and bootstrap admin. Options are validated at startup.
- **Product settings** come from the same configuration, in their own sections, as defaults. A curated set of them can be changed at runtime from the admin panel or `/api/v1/settings` ([ADR 0002](adr/0002-product-settings-in-the-database.md)): branding, registration and password policies, MFA requirements, organization creation and invitations, default plans, CAPTCHA and the social providers. They are stored in a `settings` table that a configuration provider reads between the configuration files and the environment variables, so values set in the environment stay fixed. Changes are validated as at startup, apply at once on the instance that saves them and within 15 seconds on the others. Token lifetimes, rate limits, email and text messages still take a restart.

### 6.9 Observability

- OpenTelemetry traces, metrics and logs, exported over OTLP.
- Structured logging with source-generated `LoggerMessage`.
- Domain metrics: sign-ins, failures, tokens issued and webhook deliveries.
- Liveness and readiness health checks.

---

## 7. Data model

### 7.1 Conventions

- **Naming:** a dedicated PostgreSQL schema `kimlik`, with snake_case names (EFCore.NamingConventions).
- **Primary keys:** UUIDv7, generated in the application with `Guid.CreateVersion7()`. They are globally unique, time-ordered and index-friendly.
- **Timestamps:** `timestamptz` (UTC), mapped to `DateTimeOffset`. Aggregates have `created_at` and `updated_at`. Time comes from `TimeProvider`.
- **Concurrency:** optimistic, using PostgreSQL's `xmin`.
- **Flexible data:** metadata and other flexible payloads are stored as `jsonb`.
- **No soft delete by default:** deletions are real and history lives in the audit log. Subscriptions keep their history through their status.
- **Secrets:** secrets that only need to be verified are stored as one-way hashes (passwords, client secrets, API keys, invitation tokens, recovery codes). Secrets that must be read back are encrypted with the master key (signing keys, webhook secrets, TOTP secrets).

### 7.2 Entities

```mermaid
erDiagram
    USERS ||--o{ USER_LOGINS : "links"
    USERS ||--o{ USER_ROLES : "holds"
    ROLES ||--o{ USER_ROLES : "assigned via"
    ROLES ||--o{ ROLE_PERMISSIONS : "grants"
    PERMISSIONS ||--o{ ROLE_PERMISSIONS : "granted via"
    ORGANIZATIONS ||--o{ MEMBERSHIPS : "has"
    USERS ||--o{ MEMBERSHIPS : "joins"
    MEMBERSHIPS ||--o{ MEMBERSHIP_ROLES : "holds"
    ROLES ||--o{ MEMBERSHIP_ROLES : "assigned via"
    ORGANIZATIONS ||--o{ INVITATIONS : "issues"
    CLIENTS ||--o{ CLIENT_ROLES : "holds"
    ROLES ||--o{ CLIENT_ROLES : "assigned via"
    PLANS ||--o{ PLAN_FEATURES : "sets"
    FEATURES ||--o{ PLAN_FEATURES : "valued in"
    PLANS ||--o{ SUBSCRIPTIONS : "used by"
    USERS ||--o{ SUBSCRIPTIONS : "subscribes"
    ORGANIZATIONS ||--o{ SUBSCRIPTIONS : "subscribes"
    USERS ||--o{ API_KEYS : "owns"
    ORGANIZATIONS ||--o{ API_KEYS : "owns"
    WEBHOOK_ENDPOINTS ||--o{ WEBHOOK_DELIVERIES : "receives"
```

`CLIENTS` corresponds to OpenIddict's application entity (`oidc_applications`).

| Area | Table | Key columns and notes |
|---|---|---|
| Identity | `users` | ASP.NET Core Identity columns (email, normalized email, password hash, security stamp, lockout) plus `given_name`, `family_name`, `picture_url`, `locale`, `time_zone`, `status` (active/suspended), `public_metadata`, `private_metadata`, `last_sign_in_at` |
| | `user_logins` | External provider links (`login_provider`, `provider_key`) |
| | `user_passkeys` | Passkeys: credential ID, public key, signature counter, transports, flags, name, creation time |
| | `user_tokens`, `user_claims` | Identity internals: the encrypted TOTP secret, hashed recovery codes and the last accepted TOTP time step |
| Protocol | `oidc_applications`, `oidc_authorizations`, `oidc_scopes`, `oidc_tokens` | OpenIddict entities with UUID keys. A client's type (preset) and first-party flag map onto OpenIddict's own settings (client type, application type, grant types and consent type), so they need no extra columns and cannot drift from them. An API resource is a scope with one audience. |
| Access | `permissions` | `key` (unique), `description`, `is_system` |
| | `roles` | `key`, `name`, `description`, `scope` (global/organization), `is_system`. Unique on (`scope`, `key`). |
| | `role_permissions`, `user_roles`, `client_roles` | Join tables. `user_roles` and `client_roles` accept global roles only. |
| Organizations | `organizations` | `name`, `slug` (unique), `picture_url`, `require_mfa`, metadata |
| | `memberships` | Unique on (`organization_id`, `user_id`) |
| | `membership_roles` | Organization roles only |
| | `invitations` | `email`, `token_hash`, `status`, `expires_at`, `invited_by_user_id`, roles to grant |
| | `sso_connections` | `organization_id`, `name`, `issuer`, `client_id`, encrypted client secret, `enabled` |
| | `sso_domains` | `domain` (unique), `connection_id` |
| Plans | `features` | `key`, `name`, `type` (boolean/limit) |
| | `plans` | `key`, `name`, `description`, `is_archived`, `kind` (`base` or `add_on`) |
| | `plan_features` | `is_enabled` for boolean features, `limit_value` for limits (null means unlimited) |
| | `subscriptions` | `plan_id`, exactly one of `user_id` and `organization_id`, `status`, `current_period_start`, `current_period_end`, `trial_ends_at`, `canceled_at`, `external_reference`. A partial unique index allows one current subscription per subscriber. |
| | `subscription_add_on` | `subscription_id`, `plan_id` of the add-on, `quantity` |
| | `subscription_feature_override` | `subscription_id`, `feature_id`, and a value as in `plan_features` |
| Keys | `api_keys` | Owner (user or organization), `name`, `display_prefix`, `secret_hash` (unique), `permissions`, `expires_at`, `last_used_at`, `revoked_at` |
| | `signing_keys` | `kid`, `algorithm`, encrypted key material, `activates_at`, `retires_at`, `expires_at` |
| | `data_protection_keys` | ASP.NET Core Data Protection key ring |
| Events | `outbox_messages` | `type`, `payload`, `occurred_at`, `processed_at`, `attempts` |
| | `webhook_endpoints` | `url`, encrypted secret, `event_types`, `is_enabled` |
| | `webhook_deliveries` | `endpoint_id`, `event_id`, `status`, `attempts`, `next_attempt_at`, last response |
| | `audit_events` | `occurred_at`, `action`, actor (type, id), subject (type, id), `organization_id`, `ip_address`, `user_agent`, `correlation_id`, `data` |
| Settings | `settings` | `key` (a configuration path such as `Kimlik:Accounts:Registration`), `value`, `is_secret` (encrypted with the master key), `updated_at` |

---

## 8. Protocol and token design

### 8.1 Endpoints

| Endpoint | Path |
|---|---|
| Discovery | `/.well-known/openid-configuration` |
| JWKS | `/.well-known/jwks` |
| Authorization | `/connect/authorize` |
| Pushed authorization requests | `/connect/par` |
| Token | `/connect/token` |
| UserInfo | `/connect/userinfo` |
| End session | `/connect/endsession` |
| Introspection | `/connect/introspect` |
| Revocation | `/connect/revoke` |
| Device authorization | `/connect/device` |
| Device verification (hosted page) | `/connect/verify` |

### 8.2 Grants and client authentication

- **MVP grants:** `authorization_code`, `refresh_token` and `client_credentials`.
- **PKCE** with S256 is required of browser and native apps, and of web apps unless an administrator turns it off for one (`requirePkce: false`), such as an older app that cannot send it or the OpenID certification tests ([§8.12](#812-openid-certification)), which do not. Apps whose tokens reach Kimlik's own API always keep it. A web app that sends PKCE is held to it either way, and a code issued without it cannot be redeemed with a verifier. Turning it off or on is audited as such.
- **Device authorization** (RFC 8628, `urn:ietf:params:oauth:grant-type:device_code`) for native clients, such as command-line tools and TV apps ([§8.8](#88-device-authorization)).
- **Token exchange** (RFC 8693, `urn:ietf:params:oauth:grant-type:token-exchange`) for backends that call other APIs on a user's behalf ([§8.9](#89-token-exchange)).
- **Not supported:** the implicit and resource owner password grants. The OAuth 2.0 Security Best Current Practice (RFC 9700) deprecates both.
- **Client authentication:** web and service clients authenticate with a secret (`client_secret_basic` or `client_secret_post`) or with keys (`private_key_jwt`, RFC 7523), one or the other. Registering a JWK Set of public signing keys (RSA or EC, at most 10, without private parameters) replaces the secret, and generating a new secret removes the keys. The client signs a short-lived JWT for each request, typed `client-authentication+jwt` (draft-ietf-oauth-rfc7523bis) and with Kimlik's issuer as its audience, so no shared secret leaves the client and no other JWT passes as an assertion.
- **Secret rotation.** A new secret can leave the previous one working for up to 30 days (`keepPreviousSecretForDays`), so a client switches to it without downtime; the client's description says until when. Keys replace both.
- **Pushed authorization requests** (PAR, RFC 9126) at `/connect/par`, for every client that signs users in: the client posts the authorization parameters directly, authenticating if confidential, and sends the browser with only the `request_uri` it got back. A client can be set to require PAR (`requirePushedAuthorization`), so its authorization parameters never travel through the browser.
- **Redirect URIs** are matched exactly.

### 8.3 Token formats and lifetimes

| Token | Format | Default lifetime |
|---|---|---|
| Authorization code | Opaque | 5 minutes, single use |
| Access token | JWT (`typ: at+jwt`, RFC 9068), signed, not encrypted | 10 minutes |
| ID token | JWT | 10 minutes |
| Refresh token | Opaque to clients, rotated on every use | 14 days sliding, 90 days absolute |

- Lifetimes are configurable globally and per client.
- Access tokens are short-lived so that changes to roles, permissions and plans propagate quickly without introspection.
- A short reuse window tolerates concurrent refresh requests. Reusing a refresh token outside that window revokes the whole authorization (the token family).

### 8.4 Access token claims

```json
{
  "iss": "https://id.example.com/",
  "sub": "0199c3a2-5b7e-7c41-9d2e-6f1a8b3c4d5e",
  "aud": "orders-api",
  "client_id": "web",
  "scope": "openid profile email offline_access orders",
  "iat": 1791331200,
  "exp": 1791331800,
  "jti": "0199c3a2-6d10-7a8b-b1c2-3d4e5f607182",
  "auth_time": 1791331140,
  "amr": ["pwd", "otp", "mfa"],
  "roles": ["member"],
  "org_id": "0199c3a1-0f2e-7d3c-8b4a-5e6f70819203",
  "org_roles": ["owner"],
  "permissions": ["invoices:read", "invoices:write", "projects.members:invite"],
  "plan": "pro"
}
```

- **`auth_time` and `amr`:** when and how the user authenticated, with RFC 8176 method values such as `pwd`, `otp` and `mfa`, `fed` after a sign-in at another provider, and `pop` for a passkey. Applications can use them to require MFA for sensitive operations. ID tokens carry them too.
- **`roles`:** the user's global roles.
- **`org_id` and `org_roles`:** present when an organization context is active.
- **`permissions`:** the effective permissions for the current context (global roles plus organization roles), deduplicated.
- **`plan`:** the plan key of the active subscriber. That is the organization when `org_id` is present, otherwise the user. The SDK looks up feature values and limits in cached plan definitions, which keeps tokens small.
- **`custom_entitlements`:** `true` when the subscriber's subscription has add-ons or overrides ([§5.7](#57-add-ons-and-custom-deals)); the SDK then reads its entitlements from the API.
- **System permissions (`kimlik.*`):** emitted only when the token's audience includes the Kimlik API (`kimlik`).
- **Service-client tokens:** `sub` is the client ID, `permissions` come from the client's roles, and there are no organization claims.
- **ID tokens and UserInfo:** return the standard OIDC claims for the requested scopes (`profile`, `email`).

### 8.5 Organization context

- Clients send `organization=<id or slug>` in the authorization request, and Kimlik checks the membership.
- A client can be configured to require an organization. If it does and the request names none, the hosted UI shows an organization picker, or offers to create an organization, depending on settings.
- The context is stored on the authorization, so refreshed tokens keep it. Switching is described in [§5.3](#53-switching-the-active-organization).

### 8.6 Keys and secrets

- **Master key.** A 256-bit key supplied through configuration. It is required in production; development uses a locally generated key. It encrypts secrets at rest: signing keys, webhook secrets, TOTP secrets and the Data Protection key ring.
- **Signing keys** are generated automatically: RS256 with RSA 3072-bit keys by default, ES256 optionally. They are stored encrypted and rotated on a schedule (every 90 days by default).
  - The next key appears in JWKS before it becomes active.
  - A retired key stays in JWKS until every token signed with it has expired.
  - Operators can supply keys or certificates from files instead.
- **Validation:** milestone M1 includes a spike that confirms rotation works with OpenIddict.

### 8.7 Sessions and sign-out

- The hosted UI keeps an SSO session in a cookie with the `__Host-` prefix and the `Secure`, `HttpOnly` and `SameSite=Lax` attributes.
- RP-initiated logout goes through the end-session endpoint, with registered post-logout redirect URIs.
- Users and admins can list and revoke sessions. Suspending a user revokes all of the user's authorizations and tokens.
- Front-channel and back-channel logout come in a later phase.

### 8.8 Device authorization

Native clients can sign people in from another device (RFC 8628), as command-line tools and TV apps do.

- The client asks `/connect/device` for a code, shows it with the link to `/connect/verify`, and polls the token endpoint. The person signs in on any browser, enters the code unless the link carried it, and allows or denies the device.
- The page always asks, first-party apps included, since the request comes from another device, and it tells people to allow it only if they started signing in there and it shows the same code. A session without the second factor its account needs adds it first.
- An approval is an ad hoc authorization, so it is listed among the user's sessions and can be signed out, and it is audited (`user.device_approved`).
- A native client without a redirect URI uses only this flow. The device flow does not take an organization yet.

### 8.9 Token exchange

A backend that received a user's access token can exchange it for one to call another API on the user's behalf (RFC 8693), so services pass the user along without sharing tokens across audiences.

- **Who.** Web and service clients that an administrator allows to (`allowTokenExchange`, the token exchange grant), authenticating with a secret or keys. A client exchanges only tokens meant for it: those issued to it, or whose audience it is. An API that passes its callers along registers as a service client whose client ID is its audience.
- **The request.** `grant_type=urn:ietf:params:oauth:grant-type:token-exchange`, a Kimlik access token of a user as `subject_token` (`subject_token_type` `urn:ietf:params:oauth:token-type:access_token`), and the scopes of the APIs to call, which the client must be allowed to request. Tokens of service clients acting for themselves, actor tokens and Kimlik's own API scope are refused.
- **The token.** An access token for the user (`sub`) and the APIs of the scopes, with the user's roles and permissions for them, in the subject token's organization, and its `amr` and `auth_time`. `act` names the exchanging client (`{"sub": client ID, "client_id": client ID}`, RFC 8693, section 4.1), with the subject token's own `act`, such as an impersonating administrator, nested inside. It expires no later than the subject token, and comes without a refresh or ID token.
- **Checks.** The user must still be able to sign in, as on every refresh.

### 8.10 Back-channel logout

When someone signs out of Kimlik, the web apps they signed in to through that session hear of it server to server (OpenID Connect Back-Channel Logout 1.0), so they can end their own sessions.

- **Clients.** Web clients may register a `backChannelLogoutUri`, on HTTPS, or HTTP on the loopback interface.
- **Sessions.** Every browser session of the hosted pages has an ID, which ID tokens carry as `sid`, and Kimlik remembers which clients with a back-channel URI each session signed in to. An administrator impersonating a user gets a session ID of its own.
- **Logout tokens.** When a session ends, by the sign-out page or a logout the app started, each of those clients gets a logout token: a JWT signed with Kimlik's token signing key, typed `logout+jwt`, with `iss`, `aud` (the client ID), `iat`, `exp` two minutes later, `jti`, `sub`, `sid` and the back-channel logout event, posted as the `logout_token` form field. When all of a user's sessions end, after signing out everywhere, a password change or reset, a suspension or a deletion, every client they signed in to through any session gets one without `sid`.
- **Delivery** is from the outbox, retried until the client answers with a 2xx status. Redirects are not followed, so the token goes only to the URI the client registered. Unlike webhooks, it may be on a private network, where apps often run beside Kimlik, since only administrators who manage clients set it. Discovery says `backchannel_logout_supported` and `backchannel_logout_session_supported`.
- **Records** of which clients a session signed in to go when the session ends, and after 90 days otherwise.

### 8.11 Authentication context

Apps can ask how strongly the user must have signed in (`acr_values`, OpenID Connect Core 1.0, section 3.1.2.1), with the policies of the OpenID Provider Authentication Policy Extension:

- `http://schemas.openid.net/pape/policies/2007/06/multi-factor`: a second factor, or a passkey.
- `http://schemas.openid.net/pape/policies/2007/06/phishing-resistant`: a passkey, as the sign-in or as the second step.

When a session falls short of a requested policy, Kimlik asks for more: a second factor, as for the MFA policy, or a passkey, on the second-step page offering only passkeys. A user without a passkey cannot meet the phishing-resistant policy, and gets tokens that say what they did meet. ID and access tokens carry `acr`, the strongest policy the sign-in met, and discovery lists both in `acr_values_supported`.

---

### 8.12 OpenID certification

Kimlik prepares for the OpenID Foundation's certification of providers, in the profiles that match what it does.

- **Profiles:** Basic OP (the authorization code flow, with `client_secret_basic` and `client_secret_post`), Form Post OP (the same flow with `response_mode=form_post`), Config OP (discovery), RP-Initiated Logout OP and Back-Channel Logout OP.
- **Not targeted:**
  - Implicit and Hybrid OP, since Kimlik does not support those flows (RFC 9700).
  - Dynamic OP, since Kimlik has no dynamic client registration.
  - Front-Channel Logout and Session Management.
- **What the tests need from Kimlik.**
  - The suite's requests carry no PKCE, so its clients are web clients with PKCE turned off ([§8.2](#82-grants-and-client-authentication)).
  - Requests the suite does not expect to be understood must not fail: `display`, `ui_locales`, `claims_locales`, unknown `acr_values`, the `claims` parameter and unknown parameters are ignored.
  - `prompt=consent` shows the consent page even to first-party apps.
  - PKCE takes S256 only.
  - Reusing an authorization code revokes the tokens it gave.
- **Skipped, as the suite allows:**
  - Request objects and `request_uri`, which Kimlik does not support, as discovery says.
  - ID tokens signed with `none`.
  - The `address` scope.
- **Warned, as the suite allows:** `phone_number`, until the test user verifies a number by text, and `name` asked for through the `claims` parameter, since Kimlik returns claims by scope.
- **Running the suite.** `conformance/` holds a provisioning file for the suite's two clients and a configuration for its test plans. The configuration includes the browser steps that sign the suite's user in through the hosted pages. [docs/certification.md](certification.md) walks through a run on the hosted suite or a local one. Kimlik must be reachable over HTTPS from wherever the suite runs.
- **After a run.** The suite's clients sign in without PKCE or consent and send people to an address the suite's host shares among its users, so they belong on a deployment for testing and are deleted when the runs are done, with the test user.
- **Tests.** `BasicOpConformanceTests` and `LogoutConformanceTests` follow the plans' test modules, each named in the test, against the test server on every change; the back-channel plan's one module is in `BackChannelLogoutTests`. Applying for certification, which the OpenID Foundation charges non-members for, is the maintainers' decision.

### 8.13 DPoP

Clients can bind their tokens to a key of their own (OAuth 2.0 Demonstrating Proof of Possession, RFC 9449), so a token that leaks, from a browser's storage or a log, is of no use without the key. OpenIddict does not implement DPoP, so Kimlik does, in handlers of its own around OpenIddict's.

- **Proofs.** A proof is a JWT in the `DPoP` header, typed `dpop+jwt`, signed with ES256, ES384, RS256 or PS256 by the key in its `jwk` header: EC on P-256 or P-384, or RSA of at least 2048 bits, without private parameters. It names the request's method (`htm`) and URL without query or fragment (`htu`), was made (`iat`) at most five minutes before and one minute after Kimlik's clock, and its `jti` is used once: Kimlik remembers proofs for that window, in the database, so instances share them. A request with more than one `DPoP` header, or a proof that fails any check, is refused with `invalid_dpop_proof`. Kimlik does not send nonces (`DPoP-Nonce`), which the RFC leaves to the server.
- **Tokens.** A token request with a proof gets an access token bound to its key (`cnf` with the key's thumbprint as `jkt`, RFC 7638) and `token_type: DPoP`; without one, a bearer token as before. That holds for every grant. Refresh tokens of public clients are bound too, so a refresh needs a proof with the same key; those of confidential clients are not, as the RFC says, since the client authenticates. Introspection returns `cnf`.
- **Codes.** An authorization request, pushed or not, can carry the key's thumbprint (`dpop_jkt`), and the code is then redeemed only with a proof by that key. A pushed request with a proof binds the code to the proof's key the same way, and one whose `dpop_jkt` names another key is refused.
- **Clients.** An administrator can require DPoP of a client (`requireDpop`), so every token request of it carries a proof, and every access token it gets is bound. Discovery lists the algorithms (`dpop_signing_alg_values_supported`).
- **Kimlik's API and UserInfo** take a bound token as `Authorization: DPoP <token>` with a proof, whose `ath` is the token's SHA-256 hash, signed by the token's key. A bound token sent as a bearer token is refused, and so is an unbound one sent as DPoP. A refusal says `WWW-Authenticate: DPoP` with the error. Browsers may send the `DPoP` header across origins, where they may call Kimlik.
- **SDKs.** `Kimlik.AspNetCore` and `@kimlik/node` accept DPoP tokens the same way, and remember proofs in memory, per instance, for the same window: an API with several instances relies on the short window and on TLS for the rest. `@kimlik/elements` sends DPoP tokens with a proof from a function the page gives it, which signs with the key the page holds.
- **Not yet.** DPoP in Kimlik's management client, `Kimlik.Client`, which authenticates its service client anyway.

## 9. API design

### 9.1 Conventions

- **Format:** REST over JSON (System.Text.Json, camelCase) under the base path `/api/v1`. Resource names are plural and paths are kebab-case (`/api-keys`).
- **Values:** identifiers are UUID strings. Timestamps are ISO 8601 in UTC.
- **Pagination:** cursor-based. `?limit=50&cursor=…` returns `{ "items": [...], "nextCursor": "…" }`.
- **Filtering and sorting:** through query parameters (`?status=active&q=ali&sort=-createdAt`).
- **Errors:** RFC 9457 problem details, with a stable `code`, validation `errors` and a `traceId`.
- **Updates:** `PATCH` with JSON Merge Patch semantics (RFC 7396). Optimistic concurrency uses `ETag` and `If-Match`. State transitions get explicit action endpoints (`POST /users/{id}/suspend`).
- **Versioning:** the major version is part of the path, and additive changes are non-breaking. A snapshot test of the OpenAPI document catches accidental breaking changes.
- **Rate limiting:** per network address (IPv6 grouped by /64), answering `429` with `Retry-After`.

### 9.2 Management API (MVP resources)

| Resource | Operations |
|---|---|
| `/users` | List and search, create, get, update, delete, suspend, reactivate, verify email, send password reset, reset MFA |
| `/users/{id}/roles`, `/users/{id}/sessions`, `/users/{id}/logins` | Assign and remove roles, list and revoke sessions, list and unlink logins |
| `/organizations` | List, create, get, update, delete |
| `/organizations/{id}/members`, `/organizations/{id}/invitations` | Add and remove members, change member roles, invite, resend, revoke |
| `/sso-connections` | List, create, get, update and delete enterprise SSO connections |
| `/settings` | Read and change the product settings that can change at runtime |
| `/interactions/login/{challenge}` | Read, accept and reject login challenges, and check a person's password and second factor for one |
| `/permissions`, `/roles` | Manage the catalog, assign permissions to roles |
| `/features`, `/plans`, `/subscriptions` | Manage the feature catalog and plans; subscribe, change plan, cancel |
| `/entitlements/{subscriberType}/{id}` | Effective features and limits |
| `/clients` | Create (with presets), update, regenerate secret, assign roles |
| `/api-resources` | List, register, describe and delete the APIs that accept Kimlik tokens |
| `/api-keys`, `/api-keys/verify` | List and revoke; verify (for resource servers) |
| `/webhooks/endpoints`, `/webhooks/deliveries` | Manage endpoints, inspect and redeliver |
| `/audit-events` | Query |
| `/provisioning` | Import and export the access model |

Every operation requires a system permission, for example:

- `kimlik.users:read`, `kimlik.users:write` and `kimlik.users:impersonate`
- `kimlik.roles:write`, `kimlik.clients:write` and `kimlik.plans:write`
- `kimlik.subscriptions:write` and `kimlik.organizations:write`
- `kimlik.usage:read` and `kimlik.usage:write`
- `kimlik.settings:read` and `kimlik.settings:write`
- `kimlik.interactions:write`
- `kimlik.webhooks:read`, `kimlik.webhooks:write` and `kimlik.audit:read`
- `kimlik.api_keys:read` and `kimlik.api_keys:write`
- `kimlik.api_keys:verify`

### 9.3 Account API (`/api/v1/me`)

- Covers the user's profile, password change, two-factor authentication (enroll, confirm, disable, regenerate recovery codes), sessions, linked logins, organizations and invitations, the user's own API keys, and account deletion.
- Organization self-service is available under `/me/organizations/{id}/members` and `/me/organizations/{id}/invitations`. It is gated by organization-scoped system permissions such as `kimlik.org.members:write`.
- Calls require the `kimlik` scope.

### 9.4 Events

Event names follow `<resource>.<past_tense_verb>`.

- **Webhook events (MVP):**
  - Users: `user.created`, `user.updated`, `user.deleted`, `user.suspended`, `user.reactivated`, `user.mfa_enabled`, `user.mfa_disabled`
  - Organizations: `organization.created`, `organization.updated`, `organization.deleted`
  - Memberships: `membership.created`, `membership.updated`, `membership.deleted`
  - Invitations: `invitation.created`, `invitation.accepted`
  - Subscriptions: `subscription.created`, `subscription.updated`, `subscription.canceled`, `subscription.expired`
  - API keys: `api_key.created`, `api_key.revoked`
- **Audit-only examples:** `user.signed_in`, `user.sign_in_failed`, `user.locked_out`, `user.password_changed`, `user.password_reset`, `user.email_verified`, `user.login_linked`, `user.mfa_challenge_failed`, `user.recovery_code_used`, `user.mfa_reset`, `role.assigned`, `client.secret_regenerated`.

Webhook delivery follows the Standard Webhooks specification (`webhook-id`, `webhook-timestamp` and `webhook-signature` headers, HMAC-SHA256):

- Delivery is at-least-once, so consumers should process events idempotently.
- Failed deliveries are retried with exponential backoff for up to 24 hours (by default after 10 seconds, 1 and 5 minutes, 30 minutes, 2, 6 and 12 hours). Any 2xx answer counts as received; redirects are not followed.
- Endpoints that keep failing are flagged (`failingSince`) until a delivery succeeds.
- Events are thin: `{ "type", "timestamp", "data": { "subjectType", "subjectId", "organizationId", "actor", "details" } }`. They name what changed and leave its current state to the Management API, so delayed or repeated deliveries never carry stale data.
- Each event is the audit event of the change: recording a change whose action is a webhook event type also queues the event in the outbox, in the same transaction, and `webhook-id` is the audit event's ID. A worker fans the event out into one delivery per subscribed endpoint, and senders lease due deliveries with `FOR UPDATE SKIP LOCKED`, so any number of instances share the work.
- Endpoint URLs must use HTTPS, except `localhost` for development, and webhooks only reach public addresses: Kimlik checks the address it connects to, so endpoints cannot point it at its own network, cloud metadata or sidecars (server-side request forgery), even through DNS rebinding. `Kimlik:Webhooks:AllowPrivateNetworks` lifts this for development and internal deployments. Secrets (`whsec_…`) are encrypted with the master key; rotating one takes effect at once.
- A test event (`webhook.test`) can be sent to an endpoint, even a disabled one, and any delivery can be sent again. The delivery log is kept for 30 days.

---

## 10. Security

### 10.1 Baseline

Kimlik uses OWASP ASVS (Level 2) and the OAuth 2.0 Security Best Current Practice (RFC 9700) as design references.

| Threat | Controls |
|---|---|
| Credential stuffing, brute force | Rate limiting per network address, account lockout, generic error messages |
| Inbox flooding through public forms | A per-account cooldown on verification and reset emails, on top of the per-address limits |
| Phished or reused passwords | MFA (TOTP), enforceable for administrators, organizations or the whole installation |
| Account enumeration | Identical responses and comparable timing for sign-up, sign-in and password reset |
| CSRF, XSS, clickjacking | Anti-forgery tokens, output encoding, CSP with nonces, `frame-ancestors 'none'` |
| Open redirects, code interception | Exact redirect URI matching, PKCE (S256) for browser and native apps and, by default, web apps |
| Token theft and replay | Short-lived access tokens, refresh token rotation with reuse detection, revocation |
| Secret leakage | Hashed secrets, encrypted reversible secrets, API keys shown once with a scannable prefix |
| Session hijacking | `__Host-` cookies with `Secure`, `HttpOnly` and `SameSite`; security stamp validation; HSTS |
| Insider or admin misuse | Least-privilege system permissions, a full audit trail of administrative actions |

### 10.2 Credentials

- **Passwords** use the ASP.NET Core Identity hasher (PBKDF2-HMAC-SHA512). The iteration count is raised to the current OWASP guidance (at least 210,000), and passwords are rehashed automatically at sign-in. Argon2id can be added later behind the same interface.
- **Breached passwords** are refused when they are set, as NIST SP 800-63B asks: Kimlik looks new passwords up in Have I Been Pwned's Pwned Passwords through its k-anonymity range API, so only the first five characters of the SHA-1 hash leave it, and asks for padded answers. If the service cannot be reached, the password is accepted, so an outage blocks nobody. `Kimlik:Accounts:BreachedPasswordCheck` turns it off.
- **Client secrets** are hashed by OpenIddict.
- **API keys** are 256-bit random secrets hashed with SHA-256. That is sufficient for high-entropy secrets and fast to verify.
- **Email verification and password reset tokens** come from ASP.NET Core Identity token providers. They are short-lived and bound to the user's security stamp.
- **Sessions and the security stamp.** The stamp changes when credentials change or sessions are revoked. The hosted pages, which issue tokens and change accounts, compare a session's stamp with the user's on every request, so a revoked session gets no new tokens and adds no credential. Elsewhere sessions are rechecked every few minutes. A sign-in that waits for its second factor is bound to the stamp too.
- **Invitation tokens** are random, single-use and stored hashed.
- **TOTP secrets** are encrypted with the master key. **Recovery codes** are stored hashed and work only once. ASP.NET Core Identity's default store keeps both unprotected, so Kimlik's user store overrides that behavior.
- **Adding a way to sign in takes a recent sign-in,** within the last ten minutes, so that a stolen session cannot be turned into lasting access: a passkey, a phone number, an account at another provider (from the account pages or during sign-in), a first password, and an authenticator app (from the account pages, or on the way to an app or a page that needs a second factor). Otherwise the page asks the person to sign in again and comes back. A trusted browser counts as a second factor but does not make an old sign-in recent. People who have just signed up have just signed in, so nothing stands in their way. Changing a password, removing it, new recovery codes and turning two-factor authentication off take the current password or a code instead. The Account API, whose callers hold a token instead of the session, does not check how recent the sign-in was.
- **TOTP verification** tolerates one time step of clock drift, rejects a code that was already used (RFC 6238 §5.2) and counts failures toward account lockout.

### 10.3 Social login and account linking

- External identities are stored as linked logins, at most one per provider for each user. Kimlik signs in with providers through OpenIddict's client, whose state tokens bind each response to the browser that started the sign-in.
- When an external account's email matches an existing local account, Kimlik never links them automatically. The user must first prove ownership of the existing account by signing in to it (with its second factor, if any), then confirm the link. The same confirmation applies when someone who is already signed in uses an unknown external account. Confirming through email is a possible later addition.
- When social login creates a new account, Kimlik trusts the provider's `email_verified` claim only for providers configured as trusted: Google, Apple and GitHub (whose verified addresses Kimlik reads from its API) by default, but not Microsoft, which does not verify every address. Otherwise the person verifies the address with Kimlik first.
- **First proof of an address.** Anyone can sign up with somebody else's address, so what signs in to an account whose address was never verified may belong to another person than the owner of the address (pre-account hijacking). A password reset, a sign-in code sent by email ([§10.5](#105-email-sign-in-codes)) and an organization's identity provider ([§10.11](#1011-enterprise-single-sign-on)) prove the address without proving who set the account up. When one of them is the first proof, the account is handed over: its password (a reset sets a new one), linked logins, passkeys, authenticator, recovery codes, phone number and API keys are removed, its security stamp changes and its sessions and tokens are revoked.
- Two ways to verify an address keep the credentials. The link in the verification email is meant for the person who signed up. Opening it verifies nothing by itself, so mail scanners and previews that follow links do not verify an address that somebody else signed up with: the page names the address, asks to confirm it with a button, and says to ignore it otherwise. An administrator, or a backend through the Management API, who marks an address as verified vouches for whoever set the account up; the admin panel says so and points to a password reset for handing the account over. Accepting an invitation while signed in proves the account and the inbox at once, so it keeps them too.
- A verified account keeps its passkeys, authenticator and linked logins through a code or a reset, since access to the inbox must not get around the second factor. Only a reset of an account without a password unlinks the external accounts linked before, as it did.
- Accounts created through social login have no password. Their owners can set one, and they cannot unlink their last way to sign in themselves; an administrator can, after which a password reset restores access.
- Sessions that started at a provider report `fed` as their first factor in `amr`, followed by `otp` and `mfa` after a second factor.

### 10.4 Passkeys

Passkeys (WebAuthn) are a phishing-resistant way to sign in, built on the passkey support of ASP.NET Core Identity in .NET 10.

- **A sign-in of its own.** A passkey signs a person in without a password. Kimlik requires user verification (a PIN or biometric on the device), so a passkey sign-in counts as two factors: it meets the MFA requirements for administrators, organizations and the installation, and tokens report `amr` `["pop", "mfa"]`. A lockout after wrong passwords does not stop passkeys, which cannot be guessed.
- **The second step.** Whenever a sign-in with a password, an email code or another provider needs a second step, a person with a passkey can use it instead of an authenticator code, on the same page. An account that must use a second factor and has a passkey but no authenticator app verifies with the passkey, instead of being made to set up an app. Passkeys do not turn on two-step sign-in by themselves: an account without an authenticator app that is not required to use a second factor signs in with the first factor alone, or with the passkey on its own. Tokens then report `amr` `[first factor, "pop", "mfa"]`, the browser can be trusted as after a code, and failures are audited as failed second steps.
- **The relying party** is the host of `Kimlik:Server:PublicUrl`, and Kimlik accepts responses only from that origin. Passkeys are bound to the host, so moving Kimlik to another one leaves them unusable, and people sign in another way to add new ones. No attestation is requested: any authenticator, synced or device-bound, is accepted.
- **The sign-in page** offers a "Sign in with a passkey" button, and its email field offers the browser's saved passkeys as the person types (conditional UI). Without JavaScript or a browser that supports passkeys, the page works as before.
- **JavaScript.** One first-party script, `/js/passkeys.js`, runs the browser side: it asks Kimlik for options, calls the WebAuthn API and posts the result in the form. Only the pages that need it load it, under a content security policy that allows scripts with the request's nonce; every other page keeps `script-src 'none'`.
- **Adding passkeys.** People add, rename and remove passkeys on the account pages, up to 25 each. After a password sign-in, people without a passkey are offered once, and can skip, to add one. Adding a passkey takes a sign-in within the last ten minutes, so a stolen session cannot plant one; otherwise the person signs in again first.
- **Recovery.** Every account keeps another way to sign in, a password, a linked login or codes sent by email ([§10.5](#105-email-sign-in-codes)), so a lost passkey locks nobody out.
- **Management.** The Account API lists, renames and removes the user's passkeys (`/api/v1/me/passkeys`). The Management API, `Kimlik.Client` and the admin panel list and remove those of any user (`/api/v1/users/{id}/passkeys`), for example after a device is stolen. Passkeys are only created in the browser, on the hosted pages.
- **Storage.** Identity's passkey data (credential ID, public key, signature counter, transports, flags, name and creation time) is kept in `user_passkeys` through Kimlik's user store. A signature counter that goes backwards fails the sign-in, as it suggests a cloned authenticator.
- **Audit.** Adding, renaming and removing passkeys is audited, and sign-ins record `pop` as their method.
- **Testing.** End-to-end tests drive the ceremonies with a software authenticator that creates and signs real WebAuthn responses.

### 10.5 Email sign-in codes

People can sign in with a one-time code sent to their address instead of a password, and create accounts without a password at all.

- **A first factor.** The code proves access to the inbox, as a password reset already does, so it replaces the password and nothing more: a second factor that the account has, or must set up, follows as after a password. Tokens report `amr` `["email"]`, or `["email", "otp", "mfa"]` after a second factor; RFC 8176 has no value for email, so Kimlik uses `email`.
- **Codes** have six digits, work once and for ten minutes, and only the latest one sent to an account works. Wrong codes count toward the account's lockout, as wrong passwords and TOTP codes do, and a locked account accepts no code until the lockout ends. Requests for codes share the per-account cooldown of account emails and the per-address rate limit of sign-in.
- **No code at rest in the clear.** Asking for a code queues an email for the account; the outbox handler that sends it creates the code and keeps only a keyed hash of it, so the database never holds a usable code.
- **The sign-in page** offers "Email me a sign-in code" under the password field. After the person asks, the page for the code shows the same way whether an account has the address or not, and nothing is sent when none has, so the answer reveals no account. The address waits in a short-lived cookie, protected like the others, until the code is entered. A correct code also verifies an address that was not verified yet, and hands the account over ([§10.3](#103-social-login-and-account-linking)). Kimlik cannot tell the owner of the address from the person who signed up with it, even in the same browser, so it removes the password in every case. When there was something to remove, the person sees a page after signing in (`/signin/new-password`) that says why, and chooses a new password there or goes on without one. People who signed up without a password had nothing to remove and do not see it.
- **A link next to the code.** The email also carries a "Sign in" link that fills the code in for the person, who then selects "Sign in" once. Opening the link never signs anyone in by itself, so mail scanners that follow links neither use the code nor sign in. It works only in the browser that asked for the code, which holds the waiting sign-in and where it was going: opened elsewhere, the page shows the code to enter in that browser, so a link forwarded, or clicked by someone an attacker sent a code to, signs no other browser in.
- **Accounts without a password.** On the sign-up page the password is optional: without one, the account is created and a code is sent in place of the verification link, and entering it verifies the address and signs the person in. People who have a password can remove it on the account pages, confirming with it, and set one again later.
- **Turning it off.** `Kimlik:Accounts:EmailSignIn` is on by default. Off, the sign-in page offers no codes, sign-up takes a password, and passwords cannot be removed; accounts without one sign in with a passkey or another provider, or set a password through a reset.
- **Audit.** Sign-ins record `email` as their method, and wrong codes are recorded as failed sign-ins.

### 10.6 Administrative security

- The admin panel and the Management API require system permissions. The `kimlik-admin` role can only be granted through bootstrap or by another administrator.
- Callers cannot grant, or manage users, clients and roles holding, system permissions they do not hold themselves. Apps that get tokens for Kimlik's own API on behalf of the users who sign in, which carry an administrator's access when one signs in, take every installation-wide system permission to set up, to change, to have their secret replaced and to delete.
- Every administrative change is audited with the actor, the target and the changed fields.
- Administrators must use MFA by default. Accounts holding system permissions enroll at their next sign-in, and the admin panel accepts only sessions authenticated with MFA.
- **Impersonation.** For support, administrators with `kimlik.users:impersonate` sign in as a user from the user's page in the admin panel, after a confirmation page. The browser's session becomes the user's for at most 30 minutes; it is not persistent and is never extended, and it keeps how and when the administrator signed in. A banner on every hosted page names the user and offers to stop, which signs the browser out so the administrator signs in as themselves again.
  - Administrators cannot act as themselves, as suspended users or as users holding a system permission that they do not hold.
  - While impersonating, the account pages show but change nothing, the Account API refuses every change, and the admin panel, step-up and device approval are closed. Neither can administrators connect an account at another provider, set up an authenticator or accept an invitation for the user, so nothing they do meanwhile gives them access that outlasts the impersonation. An app that needs a second factor which the administrator did not use when signing in cannot be opened.
  - Tokens issued meanwhile carry `act` (`{"sub": "<administrator ID>"}`, RFC 8693, section 4.1) in the access and ID tokens, and `KimlikUser.ActorId` in the SDK. They expire with the impersonation and come without a refresh token. Consent given while impersonating applies to that sign-in only, and records no consent for the user.
  - The audit log records the start, and the end when the administrator stops, and names the administrator as the actor of everything done meanwhile.

### 10.7 Privacy (KVKK/GDPR)

- **Data minimization:** Kimlik stores only what identity and access require, plus metadata the developer defines.
- **Account deletion** is available both as self-service and to admins, and it removes personal data. Audit events reference only the user ID and are kept for a configurable retention period (365 days by default).
- **Personal data export.** People download what Kimlik holds about them as one JSON file from the account pages, after a sign-in within the last ten minutes: their profile with its public metadata, roles, organizations, linked logins, passkeys, signed-in applications, API keys (without secrets), subscriptions, and the audit events about them or by them. Events where an administrator or a client acted on the account name who did, by ID, but leave out their IP address and browser, which are personal data of somebody else. Administrators export the same, with the private metadata, through the Management API (`GET /api/v1/users/{id}/export`, `kimlik.users:read`), `Kimlik.Client` and the admin panel, to answer requests under KVKK article 11 and GDPR article 15. Every export is audited.

### 10.8 Supply chain

- The dependency policy in [§14.4](#144-dependency-policy).
- Dependabot, CodeQL and secret scanning.
- A `SECURITY.md` file with private vulnerability reporting.
- An SBOM and signed container images.

### 10.9 Phone numbers and SMS codes

People can add a phone number to their account and sign in with a code sent to it by text message.

- **Delivery.** Kimlik sends texts through Netgsm, İleti Merkezi or Twilio, chosen with `Kimlik:Sms:Provider` and the provider's credentials from configuration. Without a provider, nothing offers phone numbers or texts. Texts leave from the outbox, with its retries, and the handler that sends one creates its code, keeping only a keyed hash, as for email codes. They are short, in the account's language (English or Turkish), name the product and say not to share the code; Netgsm and İleti Merkezi send them as informational messages, outside İYS.
- **Phone numbers.** On the account pages, after a sign-in within the last ten minutes, people add or change their number by entering the code sent to it; a number is verified on one account at most. Numbers are kept in E.164; numbers written the national way are read with `Kimlik:Sms:DefaultCountryCode`, and `Kimlik:Sms:AllowedCountryCodes` limits where Kimlik sends texts, by default to that country alone, against SMS pumping fraud. Each account gets one text of each kind a minute and five an hour, each number five of each kind an hour whichever accounts ask, and each address a few requests a minute on the account pages. People remove their number on the account pages or through the Account API, and administrators see it and remove it, for example after a lost phone, through the Management API, `Kimlik.Client` and the admin panel. The `phone` scope adds `phone_number` and `phone_number_verified` to tokens, and data exports include the number.
- **Sign-in codes.** When texts are configured, the sign-in page offers to sign in with a phone number. Codes go only to verified numbers and follow the rules of email codes: six digits, ten minutes, once, the latest only, counted toward the lockout, one a minute per account, and the same answer whether an account has the number or not. A code is a first factor (`amr` `["sms"]`), followed by a second factor when the account has or needs one.
- **Not a second factor.** Texts are not offered as the second step: SIM swaps and interception make them weaker than authenticator apps and passkeys, and NIST SP 800-63B restricts them.
- **Audit.** Adding, verifying and removing numbers is audited, and sign-ins record `sms` as their method.

### 10.10 Bot protection

Kimlik can put a CAPTCHA on the forms bots go for, through Cloudflare Turnstile, hCaptcha or reCAPTCHA v2 (`Kimlik:Captcha`).

- **Forms.** Sign-up, password reset and asking for a sign-in code by email or text message by default; the sign-in form too when `Kimlik:Captcha:Forms` lists it. Asking for a new sign-in code takes the CAPTCHA too, and its widget shows on the code page only once someone asks, so entering a code takes none. Lockouts and rate limits keep guarding sign-in either way.
- **Pages.** The provider's widget renders with the provider's own script, without Kimlik's, and only the pages that can show it allow the provider's origins in their content security policy.
- **Checks.** Kimlik verifies the widget's answer with the provider's `siteverify` endpoint before handling the form. A missing or refused answer refuses the form; when the provider cannot be reached, the form goes through, with a warning in the log, so an outage does not lock people out.

### 10.11 Enterprise single sign-on

Organizations can have their people sign in through their own identity provider, such as Microsoft Entra ID, Okta or Google Workspace, over OpenID Connect.

- **Connections.** An SSO connection belongs to one organization. It holds the provider's issuer URL, a client ID and secret registered there, and the email domains it covers; a domain belongs to one connection at most. Kimlik discovers the provider's endpoints and keys from the issuer (`/.well-known/openid-configuration`) and signs in with the authorization code flow and PKCE through OpenIddict's client, as for social login. Connections are read from the database when a sign-in starts or returns, so they change without a restart, on every instance. The client secret is encrypted with the master key, and providers send people back to one address for every connection, `{PublicUrl}/signin/sso/callback`.
- **Who manages them.** A connection lets its provider sign in anyone with an address in its domains, administrators included. Managing connections therefore takes `kimlik.organizations:write` and every installation-wide system permission, like registering an app that signs users in to Kimlik's own API. Administrators claim domains on behalf of organizations, and Kimlik does not check DNS records, so they should claim only domains the organization owns. Domains are stored in their ASCII form (IDNA), so one written in other letters cannot claim the same domain again. Connections are managed through the Management API, `Kimlik.Client` and the admin panel. New connections start disabled, so they can be tested before they take over sign-in. Deleting an organization deletes its connections too, so it takes the same permissions when it has any, and each connection is audited as deleted.
- **Routing.** When an enabled connection exists, the sign-in page offers "Sign in with SSO", which uses the address typed in the form. An address in a connection's domains also goes to the provider when it is entered with a password, when it asks for an email code, and on the sign-up page. The provider receives the address as `login_hint`.
- **Enforcement.** While a connection is enabled, accounts with addresses in its domains, and accounts linked to it whatever their address is now, sign in only through it. A password, a code, a passkey or another provider still proves the first factor, but leads to the organization's provider instead of a session. Sessions that started earlier last until they end. A lockout after wrong passwords does not stop a sign-in at the provider, as it does not stop a passkey, since anyone could otherwise lock people out of their organization. Disabling the connection restores the other ways, which is also the way back in when the provider fails.
- **Accounts.** The first sign-in links the provider's subject to the account with the very address the provider vouches for, letter for letter (in any case only when both are plain ASCII), or creates a verified account, whatever the registration mode, since the provider vouches for addresses in the organization's domains. Later sign-ins find the account by the link. Signing in for the first time requires the provider to share an address in one of the connection's domains, and not to say it has not verified it (`email_verified` false). An account whose address only reads the same, such as with `ſ` for `s`, which Identity's lookup folds together, is not linked: the sign-in is refused and an administrator must look into it. When the existing account's address was not verified yet, the link is the first proof that the person owns it, as a password reset is ([§10.3](#103-social-login-and-account-linking)), and whoever registered it may not be that person: the account is handed over, as described there. Google signs in personal accounts too, so connections to Google (`https://accounts.google.com`) accept only sign-ins whose Workspace domain (`hd`) is one of theirs. The account joins the organization without organization roles if it is not a member yet, and the organization's administrators give roles as usual.
- **Factors.** Sessions report `fed` and name the connection as their provider. When the provider's ID token lists `mfa` in `amr`, as Okta does, the session counts as multi-factor. Otherwise Kimlik's MFA policies apply as after any other first factor.
- **Audit.** Creating, changing and deleting connections is audited, and sign-ins record the connection as their provider.
- **SAML 2.0.** Connections can use SAML instead, for providers such as AD FS or apps set up that way, through the ITfoxtec.Identity.Saml2 library (BSD-3-Clause). A SAML connection holds the provider's entity ID, its sign-on URL and the certificate it signs with, which are what providers show for a new app. Kimlik is one service provider for every connection, so its values are known before a connection exists: `{PublicUrl}/signin/sso/saml` is its entity ID, `…/acs` its assertion consumer service and `…/metadata` its metadata. The request the browser started names the connection. It sends unsigned authentication requests with the HTTP-Redirect binding and takes responses with the HTTP-POST binding. A response must be signed by the certificate, come from the entity ID, be meant for Kimlik's entity ID and assertion consumer service, and answer a request that the same browser started, which a short-lived cookie binds, so responses the provider starts on its own are refused. The signed assertion itself must confirm that request, for the assertion consumer service, since providers often sign only the assertion. The subject is the name ID, which the provider must keep the same for a person, as a persistent name ID is: with a transient one, sign-ins after the first are refused, since the account is linked to another subject already. The address comes from the `email` or `emailaddress` attribute, or from a name ID in the email format. SAML sign-ins are a first factor only.
- **Later.** Organizations' own administrators setting up connections after proving their domains through DNS. Signing out at the provider.

### 10.12 Login apps

Developers who want sign-in pages of their own, on their own domain and in their own look, can have Kimlik hand sign-ins to a login app, in the manner of Ory Hydra's login challenges. Kimlik stays the OpenID Connect provider: apps keep signing in through it and get the same tokens.

- **Handing over.** With `Kimlik:Interactions:LoginUrl` set, which an administrator can also set at runtime, an authorization request that needs a sign-in goes to the login app instead of the hosted sign-in page, as `{LoginUrl}?login_challenge={challenge}`. The challenge is a random value that Kimlik keeps for ten minutes, with the request to come back to. A cookie binds it to the browser that was sent, so only that browser can complete it. Consent, organization selection and the account pages stay hosted.
- **The login app's backend** calls the Management API as a service client with `kimlik.interactions:write`. It reads what the challenge asks for: the client, the scopes, `login_hint`, `acr_values` and `prompt`. Then it signs the person in its own way and ends the challenge:
  - **Accept** with the user's ID and the methods the person used, from `pwd`, `otp`, `fed`, `email`, `sms` and `pop`. Kimlik refuses an acceptance that falls short of what the request and Kimlik's policies need. A required second factor needs two methods or `pop`, and a phishing-resistant `acr_values` needs `pop`. Kimlik also refuses users who cannot sign in.
  - **Reject**, which sends the app an `access_denied` error.
  - Either answer carries a URL on Kimlik to send the browser to. There Kimlik checks the cookie, starts the session with the accepted methods in `amr`, and resumes the authorization request.
- **Credentials kept by Kimlik.** A login app can check a person's password and their authenticator or recovery code against Kimlik, through endpoints tied to a pending challenge. A challenge takes ten checks, counted in one statement so that checks sent at once cannot go past them. They count toward Kimlik's lockout as the hosted pages do: a right password does not clear wrong codes when a second factor follows, as Identity does not after a password. They give the same answer for unknown addresses and wrong passwords. Passkeys stay on the hosted pages, since they belong to Kimlik's domain.
- **Audit.** Sign-ins through a login app record `login_app` as their method next to the accepted ones, and name the service client.

---

## 11. Non-functional requirements

These are initial targets. They are validated with k6 load tests before the first release.

| Area | Target |
|---|---|
| Token endpoint (refresh, client credentials) | p95 < 50 ms |
| Discovery, JWKS | p95 < 10 ms, cacheable through `Cache-Control` |
| Management API reads | p95 < 100 ms |
| Password sign-in | Dominated by hashing cost (about 100–200 ms by design) |
| Scalability | Stateless instances behind a load balancer; all state in PostgreSQL |
| Footprint | Container image < 200 MB, idle memory < 250 MB |
| Availability | Rolling upgrades with backward-compatible (expand/contract) migrations |
| Compatibility | PostgreSQL 16+, evergreen browsers for the hosted pages |
| Accessibility | WCAG 2.2 AA for the hosted pages |

**Performance practices:**

- Compiled queries on hot paths such as token issuance.
- Projections and `AsNoTracking` for reads, and keyset pagination.
- Effective permissions cached per (user, organization).
- HTTP caching for discovery and JWKS.
- System.Text.Json source generation.

Native AOT is not a goal because EF Core, Razor and Blazor do not fully support it.

---

## 12. Developer experience and SDK

The code below sketches the intended API. Final names are settled during implementation.

### 12.1 Resource-server integration (`Kimlik.AspNetCore`)

```csharp
builder.Services.AddKimlik(options =>
{
    options.Authority = "https://id.example.com";
    options.Audience = "orders-api";
    options.ApiKeys.Enabled = true; // accept Kimlik API keys alongside JWTs
});

app.MapGet("/invoices", ListInvoices).RequirePermission("invoices:read");
app.MapPost("/exports", CreateExport).RequireFeature("export_pdf");

app.MapPost("/projects", async (CreateProjectRequest request, KimlikUser user, IEntitlements entitlements) =>
{
    long? maxProjects = await entitlements.GetLimitAsync(user, "max_projects"); // null = unlimited
    // ...
});
```

MVC controllers get the equivalent attributes, such as `[RequirePermission("invoices:read")]`.

### 12.2 Management client (`Kimlik.Client`)

```csharp
builder.Services.AddKimlikClient(options =>
{
    options.Authority = "https://id.example.com";
    options.ClientId = "backend";
    options.ClientSecret = builder.Configuration["Kimlik:ClientSecret"];
});

var user = await kimlik.Users.CreateAsync(new CreateUserRequest { Email = "ada@example.com" }, cancellationToken);
```

### 12.3 Webhook verification

```csharp
if (!KimlikWebhook.TryVerify(request.Headers, body, secret, out var webhookEvent))
{
    return Results.Unauthorized();
}
```

### 12.4 Provisioning file

```json
{
  "permissions": [
    { "key": "invoices:read", "description": "Read invoices" },
    { "key": "invoices:write", "description": "Create and update invoices" }
  ],
  "roles": [
    { "key": "accountant", "scope": "organization", "permissions": ["invoices:read", "invoices:write"] },
    { "key": "billing-service", "scope": "global", "permissions": ["invoices:read"] }
  ],
  "features": [
    { "key": "export_pdf", "type": "boolean" },
    { "key": "max_projects", "type": "limit" }
  ],
  "plans": [
    { "key": "free", "name": "Free", "features": { "export_pdf": false, "max_projects": 3 } },
    { "key": "pro", "name": "Pro", "features": { "export_pdf": true, "max_projects": null } }
  ],
  "clients": [
    { "clientId": "web", "type": "spa", "redirectUris": ["https://app.example.com/callback"] },
    { "clientId": "billing-worker", "type": "service", "roles": ["billing-service"] }
  ]
}
```

- Applying the file is idempotent: it creates and updates what is declared and deletes nothing unless pruning is requested explicitly.
- A JSON Schema ships with Kimlik for editor completion.

### 12.6 JavaScript and TypeScript (`@kimlik/node`)

Node.js backends get the same integration as ASP.NET Core APIs, from one package, `@kimlik/node`, in `sdk/js`. Its npm name is settled before it is first published ([§17.1](#171-open-questions)).

- **Form.** ES modules for Node.js 20 and later, written in TypeScript and published with its types. It has two runtime dependencies, `jose` (MIT) for tokens and keys and `openapi-fetch` (MIT) for the Management API.
- **Resource servers.** `createKimlik({ authority, audience })` validates access tokens as RFC 9068 JWTs. It checks the signature against the keys the authority publishes (`jwks_uri` from discovery), and checks the issuer, audience, lifetime (`exp` is required) and `at+jwt` type. The discovery document must name the authority as its issuer, and Kimlik's addresses must use HTTPS unless they are on the local machine or `requireHttps` is false; a discovery document that cannot be read or does not fit is read again on the next call. The caller comes back as a `KimlikUser`, the same as in `Kimlik.AspNetCore`: subject, client, user ID, roles, permissions, organization, plan, custom entitlements and the acting administrator. With service client credentials, it also takes API keys (`Bearer kmk_…`), which it verifies through the Management API and caches for a minute, by their SHA-256 hash and only when well formed; failures to verify are not cached.
- **Express and the like.** `kimlikMiddleware(kimlik)` puts the caller on `req.kimlik` and answers 401 without one, and `requirePermission("invoices:read")` answers 403 without the permission. They take the `(req, res, next)` form, so Express, Connect and similar frameworks use them without an adapter.
- **Entitlements.** `kimlik.entitlementsOf(user)` gives the features and limits of the caller's subscriber, the organization in an organization context and the user otherwise. It reads them through the Management API and caches them for a minute.
- **Management API.** `kimlik.client` is a client typed from Kimlik's OpenAPI document. It gets client credentials tokens by itself, renews them before they expire, and gets a new one once when Kimlik answers 401.
- **Webhooks.** `verifyWebhook({ headers, body, secret })` checks a Standard Webhooks signature and timestamp, as `KimlikWebhook` does, and returns the event or `null`. Both throw on a secret shorter than 16 bytes, such as an empty one from a missing setting, which would let anyone sign.
- **Tests.** Vitest tests check token validation against keys made in the test, the API key and entitlement caches, the token renewal and webhook signatures. CI builds, type-checks and tests the package on every change.

### 12.7 Organization components (`@kimlik/elements`)

Apps that want organization management inside their own pages, instead of linking to `/account/organizations/{id}`, put Kimlik's web components there. They are custom elements, so they work in any framework or none, and they call the Account API from the browser with the user's access token.

- **The `kimlik.organizations` scope.** A token with it can reach the Account API's organization endpoints (`/api/v1/me/organizations…`) and nothing else. Within them, the user's organization roles decide what it may do, as on the hosted pages; Kimlik reads those roles at every call. The scope has an audience of its own, also named `kimlik.organizations`, which Kimlik's API accepts on those endpoints only. Its tokens carry no system permissions, since those travel only to the `kimlik` audience. So any app that signs users in can be allowed the scope without the full access that `kimlik` takes to set up. The consent page names it as "Manage your organizations", and first-party apps show it too the first time, as for `kimlik`, so that whoever may register apps cannot manage users' organizations without their knowing. The scope and its audience are reserved, as are all names that start with `kimlik.`, for scopes, audiences and client IDs.
- **Its tokens.** Kimlik's API takes a token for one of its audiences only with the scope of the same name. An app should ask for the components' token on its own: one that also carries an API's scope has both audiences, and that API could use it on the user's organizations.
- **Taking a scope away.** A refresh token carries the scopes of its sign-in. When an administrator takes one of them from the client, or deletes it, the client's refreshes for those sign-ins are refused, and the app asks again for what it may still have.
- **The `kimlik` audience** stays required for the Management API and for the rest of the Account API, so a token for the organization endpoints cannot change a password, delete an account or call the Management API.
- **CORS.** The organization endpoints answer cross-origin requests from the origins of the redirect URIs of clients allowed the scope. They answer without credentials, since calls carry a bearer token rather than cookies. Other origins get no CORS headers, and neither do an organization's API keys. Answers say `Vary: Origin`, so that caches keep origins apart.
- **Roles.** `GET /api/v1/me/organizations/{id}/roles` lists the roles members of the organization can hold, for members with `kimlik.org.members:read`, so that the components can offer them. A member who is the last to manage the others cannot give that up by changing their own roles, as they cannot by leaving.
- **Invitations by status.** `?status=pending` lists only the invitations still open, on the Account API and the Management API.
- **Components:**
  - `<kimlik-organizations>` lists the user's organizations and the invitations to them. Users accept or decline invitations there, and create organizations when the installation allows it. Choosing an organization fires `kimlik-organization-select` with its ID.
  - `<kimlik-organization-members organization="…">` shows members and pending invitations. With the matching permissions, users invite people, send invitations again, revoke them, change members' roles and remove members, within the roles they hold.
  - `<kimlik-organization-settings organization="…">` renames the organization, changes its short name, logo and MFA requirement, and deletes it after the short name is typed. Members leave it there too.
  - Each component shows only what the user's permissions in the organization allow, and the API checks every change again.
- **Setting up.** `configureKimlik({ authority, accessToken })` gives the components Kimlik's address and a function that returns a current access token with the scope, such as one from the app's OpenID Connect library.
- **State.** A component makes one change at a time, and ignores a second click while the first is under way. It shows the organization asked for last, whichever answer arrives last, and each change names the organization that is shown. What the user typed stays when Kimlik refuses it. When Kimlik answers "not found" or "conflict", the view was out of date, so it loads again under the message. Events tell the page what happened: an organization chosen, created, joined, updated, left or deleted.
- **Look and language.** Components render in a shadow root, take the page's font and colors, and follow CSS custom properties such as `--kimlik-color-primary` and `--kimlik-radius`. Their main parts are styleable through `::part()`. Text is in English or Turkish, from the closest `lang` attribute. They use native buttons and forms, ask for confirmation in place before removing a member or leaving, label every field and name each row's buttons after the member or invitation. Focus follows the user: into a form that opens, back to its button on cancel, and to the announcement when the control is gone. Results are announced in live regions that stay in place.
- **Form.** An ES module package for browsers, written in TypeScript without a framework or runtime dependencies, and published with its types. Importing it on a server does nothing, and two copies on one page share their configuration. Releases carry it as a tarball until it is on npm, like `@kimlik/node`. Its npm name is settled before it is first published.
- **Tests.** Server tests cover the scope, its audience, the refused endpoints, CORS and the roles endpoint. Vitest tests with happy-dom render each component against a fake Account API and check what it shows and sends for different permissions.

### 12.5 Documentation and samples

- Documentation: a getting-started guide, concept guides, an API reference generated from OpenAPI, and SDK docs.
- Samples: an ASP.NET Core API, a React SPA and a background worker.

---

## 13. Deployment and operations

- **Distribution:** a multi-arch container image on GitHub Container Registry. It runs as non-root on a chiseled base image and is built with the .NET SDK container tooling. SDK packages are published on NuGet.
- **Compose:** `compose.yaml` at the repository root runs PostgreSQL and Mailpit (a local inbox for development email); its `app` profile adds the released Kimlik image, or the one `KIMLIK_IMAGE` names. It is for the machine it runs on, so that trying Kimlik takes one file and no settings, and its master key and administrator password are public. `compose.production.yaml` runs Kimlik and PostgreSQL on one host behind a proxy on that host: every secret comes from the environment and Compose stops when one is missing, administrators need MFA, and the port is published on `127.0.0.1` only, since Kimlik believes the forwarded headers of whoever reaches it.
- **Published defaults:** unless `PublicUrl` is a loopback address or a name under `localhost`, Kimlik refuses to start with the published administrator password or master key, and says what to do. An installation that already stored data under the published key cannot simply change it, since the key cannot be rotated in place; `Kimlik:Security:AllowPublishedMasterKey` lets it start, with a warning in the log each time, until the operator replaces the key as the deployment guide describes. The password needs no such setting, since it only ever creates the first administrator.
- **Kubernetes:** a Helm chart in `charts/kimlik`, versioned with Kimlik, which releases attach as a package.
  - **What it installs:** a Deployment, a Service and, when asked, an Ingress, a migration Job and a PodDisruptionBudget. It brings no PostgreSQL: the database is the operator's, as are its backups.
  - **Secrets:** the connection string and the master key come from a Secret, with the SMTP and bootstrap passwords when there are any. Operators name one they made (`secret.existingSecret`), or give the values and let the chart make it, which suits trying it out. The chart never makes up a master key, since a key that is lost with the release takes the installation's data with it.
  - **Settings:** every other setting is a value under `settings`, written as its environment variable. A provisioning document under `provisioning` is mounted and applied.
  - **Migrations:** at startup by default, as elsewhere. With `migration.job.enabled`, a Job runs `migrate` before each install and upgrade, and the instances leave the database alone; that takes a Secret that exists before the release.
  - **Pods:** run as the image's non-root user with a read-only root file system, no privilege escalation and no capabilities. Probes use `/health/live` and `/health/ready`.
  - **Several instances:** `replicaCount`, with a PodDisruptionBudget. The admin panel needs sticky sessions at the ingress, or `admin.enabled: false` on public instances.
  - **Checks:** CI lints the chart and renders it with each example of values.
- **Bootstrap:** `Kimlik__Bootstrap__AdminEmail` and `Kimlik__Bootstrap__AdminPassword` create the first administrator once, if no administrator exists yet. Under the default policy, this administrator enrolls MFA at first sign-in.
- **Migrations:** applied at startup by default. EF Core takes a database lock while migrating, so instances that start together do not apply migrations twice. For controlled deployments they can run separately with the `migrate` command.
- **Reverse proxy:** forwarded headers are configured for TLS termination. The public issuer URL is set explicitly in configuration.
- **Health:** `/health/live` and `/health/ready`. The `healthcheck` command asks the instance in the same container for its readiness, because container engines check health by running a command and the image has no shell.
- **Scaling:** add instances. Configure Redis for a shared cache, and sticky sessions for the admin panel.
- **Backups:** PostgreSQL backups are the operator's responsibility. Back up the master key separately, because encrypted data cannot be recovered without it.

---

## 14. Engineering conventions

### 14.1 Code

- Follow the .NET naming guidelines and use intention-revealing names. Avoid abbreviations other than well-known ones (`Id`, `Url`, `Api`).
- Use file-scoped namespaces and nullable reference types. Classes are `sealed` by default. Use primary constructors where they improve clarity, and `required`/`init` for models.
- Use async all the way with `CancellationToken`, and never block on async code.
- Get time from `TimeProvider`; never call `DateTime.Now`.
- Prefer source generators to reflection where they exist (JSON, logging, regex).
- Write comments that explain *why*, not *what*.
- Centralize build settings:
  - `Directory.Build.props`: warnings as errors and the latest recommended analyzers.
  - `Directory.Packages.props`: package versions.
  - `global.json`: the pinned SDK version.
  - `.editorconfig` and `dotnet format`: code style, enforced in CI.

### 14.2 Testing

| Level | Scope | Tools |
|---|---|---|
| Unit | Domain rules, pure logic | xUnit v3, Shouldly |
| Integration | Use cases and endpoints against a real PostgreSQL | Testcontainers, `WebApplicationFactory` |
| Protocol end-to-end | Code + PKCE, refresh rotation, client credentials, revocation | HTTP-level tests |
| Contract | OpenAPI document snapshot | Verify |
| UI components | Admin panel components | bUnit |
| Architecture | Project dependency rules | NetArchTest or ArchUnitNET |
| Load | Critical endpoints, before releases | k6 |

The EF Core in-memory provider is not used. Data access is always tested against PostgreSQL.

### 14.3 Workflow

- Trunk-based development with short-lived branches and pull requests. CI runs the build, the format check, the .NET and JavaScript tests and the Helm chart's checks.
- Commit messages say what the change does in the imperative, with the why in the body. Semantic Versioning (0.x until the API stabilizes), with a changelog and GitHub Releases.
- ADRs in MADR format in `docs/adr/` for significant decisions.
- Local prerequisites: the .NET 10 SDK, a container engine with a Docker-compatible API (Docker Desktop, OrbStack, or Podman 5+ with a rootful machine) and Docker Compose v2. They run PostgreSQL, the Compose environment and the integration tests.

### 14.4 Dependency policy

- Only permissive licenses are allowed (MIT, Apache-2.0, BSD, PostgreSQL), and every new dependency is justified in its pull request.
- Kimlik does not use libraries that moved to commercial licensing: Duende IdentityServer, and recent versions of MediatR, AutoMapper, FluentAssertions and MassTransit.

---

## 15. Technology stack

| Concern | Choice | License |
|---|---|---|
| Runtime and language | .NET 10 (LTS), C# 14 | MIT |
| Web | ASP.NET Core 10: Minimal APIs, Razor Pages, Blazor | MIT |
| OpenID Connect / OAuth | OpenIddict 7.x: server, validation, client, EF Core stores | Apache-2.0 |
| Credentials | ASP.NET Core Identity | MIT |
| SAML 2.0 | ITfoxtec.Identity.Saml2, for SAML SSO connections | BSD-3-Clause |
| Data access | EF Core 10, Npgsql provider, EFCore.NamingConventions | MIT, PostgreSQL, Apache-2.0 |
| Database | PostgreSQL 16+ | PostgreSQL |
| Caching | HybridCache, optional Redis-compatible server | MIT |
| Validation | Built-in .NET 10 validation | MIT |
| API documentation | Microsoft.AspNetCore.OpenApi (OpenAPI 3.1), Scalar | MIT |
| Admin UI components | MudBlazor | MIT |
| Email | MailKit (SMTP), Fluid (Liquid templates) | MIT |
| Observability | OpenTelemetry .NET | Apache-2.0 |
| Testing | xUnit v3 on Microsoft.Testing.Platform, Shouldly, Testcontainers, Verify, bUnit | Apache-2.0, BSD, MIT |

---

## 16. Roadmap

Each milestone is independently shippable. The admin panel grows alongside the features from M2 on.

| Milestone | Content | Exit criteria |
|---|---|---|
| **M0: Foundation** | Repository, solution skeleton, build settings, CI, Docker Compose, PostgreSQL and migrations, error handling, logging, health checks | CI is green; the app starts against PostgreSQL in Compose |
| **M1: Identity and OIDC core** | Users (Identity); hosted sign-up, sign-in, verification and reset pages, with the sign-in flow built as a sequence of steps so that MFA and later factors plug in; OpenIddict (code + PKCE, refresh, client credentials, discovery, JWKS, userinfo, end session, introspection, revocation); key management spike; rate limiting, lockout, audit basics | Protocol end-to-end tests cover code + PKCE, refresh rotation and reuse detection, consent, client credentials, introspection, revocation and end session ✅ |
| **M2: Access control and Management API** | Permissions, roles, assignments, token claims; Management API (users, roles, clients); bootstrap admin; provisioning file; SDK v0 (`AddKimlik`, `RequirePermission`) | A sample SPA and API complete the full flow; the sample API authorizes by permission through the SDK ✅ |
| **M3: Organizations** | Organizations, memberships, invitations, organization roles, organization context in tokens, Account API self-service | Users switch organizations and receive context-specific permissions ✅ |
| **M4: Plans and entitlements** | Features, plans, subscriptions, expiration job, `plan` claim, entitlements API, SDK `RequireFeature` and limits | The sample API gates a feature and enforces a limit ✅ |
| **M5: Account security and social login** | MFA (TOTP, recovery codes, policies for administrators, organizations and the installation, `amr` claim); Google, Microsoft, Apple and GitHub, with account linking; account pages; Account API | MFA enrollment, challenge and recovery, and social sign-up, sign-in and linking, pass end-to-end tests ✅ |
| **M6: API keys and webhooks** | API keys and verification, outbox, webhook delivery and retries, delivery log, SDK API key handler and webhook verification | Webhooks are delivered reliably under failure injection ✅ |
| **M7: Admin panel completion** | All remaining MVP screens | Every MVP management task can be done in the UI ✅ (product settings come from configuration, [ADR 0001](adr/0001-product-settings-from-configuration.md)) |
| **M8: Hardening and v0.1.0** | Security review, load tests, documentation, samples, container image. NuGet publishing waits until the `Kimlik.*` prefix is reserved ([§17.1](#171-open-questions)) | v0.1.0 released ✅ (container image and GitHub release, 2026-10-08) |
| **M9: Passkeys** | Passkey sign-in with conditional UI; adding passkeys on the account pages and after sign-in; passkeys in the Account and Management APIs, the SDK and the admin panel ([§10.4](#104-passkeys)) | A passkey created in the browser signs in and meets MFA requirements, in end-to-end tests with a software authenticator ✅ |
| **M10: Email sign-in codes** | Sign-in with one-time email codes, sign-up without a password, and removing a password ([§10.5](#105-email-sign-in-codes)) | People sign up and sign in without a password, and a required second factor still follows, in end-to-end tests ✅ |
| **M11: Personal data export** | Exports of a user's data for the user and for administrators ([§10.7](#107-privacy-kvkkgdpr)) | Exports cover every kind of personal data Kimlik stores, in end-to-end tests ✅ |
| **M12: Device authorization and breached passwords** | The device authorization grant ([§8.8](#88-device-authorization)) and breached-password checks ([§10.2](#102-credentials)) | A command-line tool signs a person in through the browser, and breached passwords are refused, in end-to-end tests ✅ |
| **M13: Admin impersonation** | Administrators sign in as a user for support, with `act` in tokens ([§10.6](#106-administrative-security)) | An administrator acts as a user in the hosted pages and apps, changes nothing on the account, and stops, in end-to-end tests ✅ |
| **M14: Keys and pushed authorization requests** | `private_key_jwt` client authentication and PAR, in the Management API, the provisioning file and the admin panel ([§8.2](#82-grants-and-client-authentication)) | A client signs in users through PAR and gets tokens with a signed assertion instead of a secret, in end-to-end tests ✅ |
| **M15: Passkeys as the second step** | Passkeys verify the second step after a password, an email code or another provider ([§10.4](#104-passkeys)) | A password sign-in that needs a second factor completes with a passkey, in end-to-end tests with a software authenticator ✅ |
| **M16: Sign-in links** | A "Sign in" link next to the code in sign-in emails, bound to the browser that asked ([§10.5](#105-email-sign-in-codes)) | The link signs in only the browser that asked for the code, in end-to-end tests ✅ (M9 to M16 released as v0.2.0, 2026-10-10) |
| **M17: Phone numbers and SMS codes** | Netgsm, İleti Merkezi and Twilio adapters; verified phone numbers on accounts; sign-in with SMS codes ([§10.9](#109-phone-numbers-and-sms-codes)) | A person adds a number and signs in with a code sent to it, in end-to-end tests with a fake provider, and each adapter sends the request its provider documents ✅ |
| **M18: Token exchange** | Delegation to other APIs with RFC 8693 token exchange ([§8.9](#89-token-exchange)) | A service exchanges a user's access token for one to another API, with `act`, in end-to-end tests ✅ |
| **M19: Back-channel logout** | Logout tokens to web clients when a session or all of a user's sessions end ([§8.10](#810-back-channel-logout)) | Signing out sends the apps of that session a signed logout token, and signing out everywhere those of every session, in end-to-end tests ✅ |
| **M20: Add-ons and overrides** | Add-on plans with quantities and per-subscription feature overrides, in the API, SDK, provisioning and admin panel ([§5.7](#57-add-ons-and-custom-deals)) | A subscriber's entitlements combine its plan, add-ons and overrides, in the API and the SDK, in end-to-end tests ✅ |
| **M21: CAPTCHA and authentication context** | Turnstile, hCaptcha and reCAPTCHA on the forms bots go for, and `acr_values` step-up to a second factor or a passkey ([§10.10](#1010-bot-protection), [§8.11](#811-authentication-context)) | Forms refuse missing CAPTCHA answers, and requested policies lead to the second step, with `acr` in tokens, in end-to-end tests ✅ |
| **M22: Usage metering** | Metered limits, recorded and enforced per subscriber and month, in the API, the SDK and the admin panel ([§5.8](#58-usage-metering)) | A backend consumes a subscriber's monthly allowance until it runs out, through the SDK, in end-to-end tests ✅ |
| **M23: Secret rotation** | A new client secret can leave the previous one working for up to 30 days ([§8.2](#82-grants-and-client-authentication)) | Both secrets work until the previous one expires, in end-to-end tests ✅ |
| **M24: Enterprise SSO** | OpenID Connect connections per organization, routed and enforced by email domain, in the Management API, the SDK and the admin panel ([§10.11](#1011-enterprise-single-sign-on)) | People with an address in an organization's domain sign in through its provider, join the organization, and cannot sign in another way, in end-to-end tests with a fake provider ✅ |
| **M25: Organization pages** | Organizations on the hosted account pages: memberships, invitations, creating and leaving organizations, and managing settings, members and invitations as organization roles allow ([§6.4](#64-hosted-ui)) | A member creates an organization, invites someone who accepts, changes their roles and removes them, and members without the permissions cannot, in end-to-end tests ✅ |
| **M26: SAML connections** | SSO connections over SAML 2.0, with service provider metadata, in the Management API, the SDK and the admin panel ([§10.11](#1011-enterprise-single-sign-on)) | People sign in through a SAML provider whose signed responses answer their own requests, and forged, unsigned, misdirected or unsolicited responses are refused, in end-to-end tests ✅ (M17 to M26 released as v0.3.0, 2026-10-11) |
| **M27: Settings at runtime** | Product settings in the database, changed from the admin panel and the API without a restart, with environment variables fixed ([ADR 0002](adr/0002-product-settings-in-the-database.md), [§6.8](#68-configuration)) | An administrator opens registration and requires MFA at runtime, invalid values are refused, and values set in the environment cannot change, in end-to-end tests ✅ |
| **M28: Social providers at runtime** | Google, Microsoft, GitHub and Apple sign-in set up from the admin panel and the API without a restart ([ADR 0002](adr/0002-product-settings-in-the-database.md)) | A provider set up at runtime appears on the sign-in page at once and disappears when removed, in end-to-end tests ✅ |
| **M29: Login apps** | Sign-in pages of developers' own, through login challenges that a login app accepts or rejects through the Management API and the SDK ([§10.12](#1012-login-apps)) | A login app signs a person in, with their Kimlik password and second factor, and the app gets tokens with the accepted methods; challenges cannot be completed by another browser or below the required factors, in end-to-end tests ✅ (M27 to M29 released as v0.4.0, 2026-10-11) |
| **M30: JavaScript SDK** | `@kimlik/node` for Node.js backends: token and API key validation, permission middleware, entitlements, a typed Management API client and webhook verification ([§12.6](#126-javascript-and-typescript-kimliknode)) | A Node.js API validates Kimlik tokens and permissions and verifies webhooks, in tests that run in CI ✅ (released as v0.5.0, 2026-10-11) |
| **M31: Organization components** | Web components that put organization management inside apps' own pages, calling the Account API with tokens for the `kimlik.organizations` scope ([§12.7](#127-organization-components-kimlikelements)) | An app's page lists the user's organizations, invites a member and changes their roles through the components, which show only what the user may do; tokens for the scope reach no other endpoint, in server and component tests ✅ |
| **M32: Certification readiness** | What the OpenID Foundation's Basic, Form Post, Config, RP-Initiated Logout and Back-Channel Logout OP plans test, and what a run needs ([§8.12](#812-openid-certification)) | The plans' checks pass against the test server in CI, and `conformance/` sets up a run of the suite ✅ (M31 and M32 released as v0.6.0, 2026-10-14) |
| **M33: Helm chart** | A chart that installs Kimlik on Kubernetes against the operator's PostgreSQL ([§13](#13-deployment-and-operations)) | The chart passes `helm lint --strict` and renders with every example of values, in CI; its pod settings were tried with the image under Podman ✅ (released as v0.7.0, 2026-11-06) |
| **M34: DPoP** | Tokens bound to clients' keys (RFC 9449), at the token endpoint, Kimlik's API and UserInfo, in the SDKs, and required per client ([§8.13](#813-dpop)) | A client gets bound tokens and uses them with proofs, and a bound token without a proof by its key, or a proof used twice, is refused, in end-to-end tests ✅ (released as v0.8.0, 2026-12-24) |

---

## 17. Open questions and risks

### 17.1 Open questions

1. **Names and namespaces.** The GitHub organization, reserving the `Kimlik.*` package ID prefix on NuGet, where the packages are since 0.8.0, the npm names of the JavaScript packages (`@kimlik/node` and `@kimlik/elements` while unpublished), and the documentation domain.
2. **Hosted UI customization.** The MVP offers theming through configuration. Are template overrides needed early?
3. **Defaults.** Should registration default to open or invite-only? Should any user be able to create organizations, or only admins?
4. **Network separation.** Should the Management API and admin panel be bindable to a separate port, so they can be exposed internally only?

### 17.2 Risks

| Risk | Mitigation |
|---|---|
| The MVP scope is large for a first release | Each milestone is independently releasable; the admin panel grows with each milestone |
| OpenIddict relies heavily on a single core maintainer | Apache-2.0 license, a standards-based design and Kimlik's own domain model on top; forking remains possible |
| Signing key auto-rotation may not fit OpenIddict's configuration model | Spike in M1. Fallback: generate the next key in advance and rotate on restart |
| Large permission sets inflate tokens | Recommend coarse-grained permissions and warn on size. Later, add an optional permission resolution endpoint |
| The Blazor Server admin panel needs sticky sessions | Document it; the admin panel can run on a single internal instance |
| Social account linking is a common account-takeover vector | No automatic linking to existing accounts ([§10.3](#103-social-login-and-account-linking)) |
