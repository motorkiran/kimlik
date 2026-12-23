<p align="center">
  <img src="docs/images/logo.svg" width="96" height="96" alt="">
</p>

<h1 align="center">Kimlik</h1>

<p align="center">
  The self-hosted identity server with organizations, roles and plans built in.<br>
  Standards-compliant OpenID Connect from one .NET application and a PostgreSQL database.
</p>

<p align="center">
  <a href="https://github.com/motorkiran/kimlik/actions/workflows/ci.yml"><img src="https://github.com/motorkiran/kimlik/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI"></a>
  <a href="https://github.com/motorkiran/kimlik/releases/latest"><img src="https://img.shields.io/github/v/release/motorkiran/kimlik?color=4f46e5" alt="Latest release"></a>
  <a href="https://www.nuget.org/packages/Kimlik.AspNetCore"><img src="https://img.shields.io/nuget/v/Kimlik.AspNetCore?label=nuget&color=4f46e5" alt="NuGet"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/motorkiran/kimlik?color=4f46e5" alt="Apache 2.0 license"></a>
</p>

<p align="center">
  <a href="docs/getting-started.md">Getting started</a> ·
  <a href="docs/README.md">Documentation</a> ·
  <a href="samples/README.md">Samples</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

![The admin panel's list of users](docs/images/admin-users.png)

Kimlik ("identity" in Turkish) signs people in to your apps and tells your APIs what they may do. It covers what a product needs around that too: teams with invitations, roles and permissions, plans with features and limits, API keys, webhooks and an audit log. Your apps talk to it over OpenID Connect, so they can be written in anything.

## Try it

With Docker (or Podman) and Compose, in an empty folder:

```bash
curl -O https://raw.githubusercontent.com/motorkiran/kimlik/main/compose.yaml
docker compose --profile app up -d
```

Open http://localhost:8080/admin and sign in as `admin@kimlik.localhost` with `development-only-password`. Emails arrive in Mailpit at http://localhost:8025, and the API reference is at http://localhost:8080/scalar/v1.

From there, [Getting started](docs/getting-started.md) protects an API in a few minutes, and the [sample](samples/README.md) is a complete single-page app with its API. These settings are for your own machine: the [deployment guide](docs/deployment.md) covers production, with the container image or the [Helm chart](charts/kimlik/README.md).

## What you get

- **Sign-in.** Hosted pages in English and Turkish, with your logo and colors: passwords checked against known breaches, passkeys, email codes and links, SMS codes, authenticator apps and recovery codes. Google, Microsoft, Apple and GitHub. Enterprise single sign-on over OpenID Connect or SAML for each organization. Or [sign-in pages of your own](docs/sign-in.md#sign-in-pages-of-your-own).
- **Organizations.** Teams with members, invitations and their own roles, and the active organization in the token. People manage them on Kimlik's pages, or inside your app with [web components](docs/sdks.md#web-components).
- **Access.** Roles become `permissions` in access tokens, so an API decides without a call to Kimlik. API keys for users and organizations give it the same caller, with the same permissions.
- **Plans.** Features, limits, add-ons, per-customer overrides and usage metering. Your billing system tells Kimlik who is on which plan, and your APIs gate features by it.
- **Standards.** Authorization code with PKCE, refresh token rotation with reuse detection, client credentials, device authorization, token exchange, pushed authorization requests, `private_key_jwt`, DPoP, step-up authentication, RP-initiated and back-channel logout, and more, as the current best practice (RFC 9700) has them.
- **Operations.** An admin panel, a REST API with an OpenAPI document, [configuration as code](docs/provisioning.md), signed webhooks, an audit log, impersonation for support, personal data export and OpenTelemetry.

<table>
  <tr>
    <td width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/sign-in-dark.png">
        <img src="docs/images/sign-in-light.png" alt="The hosted sign-in page with a password, a passkey, an email code and social providers">
      </picture>
    </td>
    <td width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/organization-dark.png">
        <img src="docs/images/organization-light.png" alt="An organization's page, where its administrator manages members and invitations">
      </picture>
    </td>
  </tr>
  <tr>
    <td align="center">Hosted sign-in</td>
    <td align="center">People manage their own organizations</td>
  </tr>
</table>

## How it fits in

```mermaid
flowchart LR
    apps["Your apps<br>web, mobile, command line"]
    apis["Your APIs"]
    kimlik["<b>Kimlik</b>"]
    db[("PostgreSQL")]
    idp["Google, Microsoft,<br>Okta and others"]

    apps -- "sign-in, tokens" --> kimlik
    apps -- "access token" --> apis
    kimlik -- "signing keys, webhooks" --> apis
    kimlik --- db
    idp -. "optional" .- kimlik
```

One Kimlik serves one product and all of its apps and APIs; a separate product gets a Kimlik of its own. It needs no cache or message broker, and several instances can share a database.

It is not a payment system, an LDAP directory or a relationship-based authorization engine. The [design](docs/design.md#1-vision) says where the line is, and why.

## Use Kimlik from .NET

```bash
dotnet add package Kimlik.AspNetCore   # protects APIs; brings Kimlik.Client with it
```

```csharp
builder.Services.AddKimlik(options =>
{
    options.Authority = new Uri("https://id.example.com/");
    options.Audience = "invoices-api";
});

app.MapGet("/invoices", (KimlikUser caller) => ...).RequirePermission("invoices:read");
app.MapGet("/invoices/export", ...).RequireFeature("export_pdf");
```

`RequireFeature` asks for a plan that has the feature, and needs `AddKimlikEntitlements()`. `Kimlik.Client` manages users, roles and clients from a backend, and `KimlikWebhook` checks incoming webhooks. The packages need .NET 10; keep them at the version of your Kimlik server or older. The [SDK guide](docs/sdks.md#net) has the details, with API keys and DPoP.

## Use Kimlik from Node.js

```js
import { createKimlik, kimlikMiddleware, requirePermission } from "@kimlik/node";

const kimlik = createKimlik({
  authority: "https://id.example.com/",
  audience: "invoices-api",
});

app.use(kimlikMiddleware(kimlik));
app.get("/invoices", requirePermission("invoices:read"), (req, res) => {
  res.json({ caller: req.kimlik.userId });
});
```

`@kimlik/node` is not on npm yet: install the tarball attached to each [release](https://github.com/motorkiran/kimlik/releases). The [SDK guide](docs/sdks.md#nodejs) has the rest.

Other languages need no SDK. Any OpenID Connect library signs people in, any JWT library checks the tokens, and the OpenAPI document describes the Management API.

## Documentation

| | |
| --- | --- |
| [Getting started](docs/getting-started.md) | Run Kimlik and protect your first API |
| [SDKs](docs/sdks.md) | .NET, Node.js and web components |
| [Sign-in options](docs/sign-in.md) | Social providers, enterprise single sign-on, and pages of your own |
| [Provisioning](docs/provisioning.md) | Permissions, roles, clients and plans as code |
| [Deployment](docs/deployment.md) | Production: the image, proxies, migrations, backups, hardening |
| [Configuration](docs/configuration.md) | Every setting |
| [Design](docs/design.md) | Scope, architecture, protocol design and roadmap |

The [documentation index](docs/README.md) lists the rest.

## Status

Kimlik covers the scope of its design, and CI tests it end to end against PostgreSQL. It is young, though: until 1.0, minor versions may change its APIs, so pin a version and read the [changelog](CHANGELOG.md) before you move to another.

It is prepared for the OpenID Foundation's Basic, Form Post, Config and logout certification profiles, but not certified yet. [Running the conformance suite](docs/certification.md) is documented.

## Contributing

Issues and pull requests are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) explains how to propose a change, [docs/development.md](docs/development.md) how to run Kimlik from source, and the [code of conduct](CODE_OF_CONDUCT.md) applies. If Kimlik is useful to you, a star helps others find it.

Report vulnerabilities privately, as [SECURITY.md](SECURITY.md) describes.

## License

[Apache License 2.0](LICENSE)
