# Developing Kimlik

How to run Kimlik from source and test it. [CONTRIBUTING.md](../CONTRIBUTING.md) has the conventions and how changes get in.

## Prerequisites

- The [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A container engine with a Docker-compatible API (Docker Desktop, OrbStack, or Podman 5+ with a rootful machine) and Docker Compose v2
- Node.js 20 or later, only for the JavaScript packages

## Run from source

```bash
docker compose up -d                      # PostgreSQL and Mailpit (or: podman compose up -d)
dotnet run --project src/Kimlik.Server
```

| URL | Purpose |
| --- | --- |
| http://localhost:5080/admin | Admin panel, for accounts with a system permission such as the development administrator |
| http://localhost:5080/account | Account pages: profile, password, two-factor authentication, signed-in applications |
| http://localhost:5080/scalar/v1 | Management API reference; the OpenAPI document is at `/openapi/v1.json` |
| http://localhost:5080/health/live | Liveness probe |
| http://localhost:5080/health/ready | Readiness probe (checks the database) |
| http://localhost:8025 | Mailpit inbox for development email |

In development, the first start creates the administrator `admin@kimlik.localhost` with the password `development-only-password`. Administrators need a second factor, so the first sign-in sets one up; `Kimlik__Mfa__RequireForAdministrators=false` skips that.

The development database listens on port 5433 so that it does not clash with a locally installed PostgreSQL. To use another port, set `KIMLIK_POSTGRES_PORT` and update `ConnectionStrings:Kimlik` in `src/Kimlik.Server/appsettings.Development.json`.

## Run your build as a container

```bash
dotnet publish src/Kimlik.Server -t:PublishContainer   # builds the kimlik:latest image
KIMLIK_IMAGE=kimlik:latest docker compose --profile app up -d
```

Kimlik then listens on http://localhost:8080. Without `KIMLIK_IMAGE`, Compose runs the latest release.

## Test

```bash
dotnet test
```

Integration tests start a disposable PostgreSQL container with Testcontainers, so the container engine must be running.

A snapshot of the OpenAPI document guards the Management API against accidental breaking changes. After an intended API change, update it with `KIMLIK_UPDATE_SNAPSHOTS=1 dotnet test` and commit the new snapshot.

The JavaScript packages have their own tests: `npm ci && npm test` in `sdk/js` and `sdk/elements`.

## Database migrations

Migrations run at startup by default, followed by the bootstrap administrator and the provisioning file. To run all of it as a separate step instead, set `Kimlik__Database__MigrateOnStartup=false` and run:

```bash
dotnet run --project src/Kimlik.Server -- migrate
```

## Find your way around

| Folder | What is in it |
| --- | --- |
| `src/Kimlik.Server` | The application: hosted pages, protocol endpoints, the REST API |
| `src/Kimlik.Admin` | The admin panel (Blazor) |
| `src/Kimlik.Application`, `src/Kimlik.Domain` | Use cases, and the model and its rules |
| `src/Kimlik.Infrastructure` | PostgreSQL, OpenIddict, email, SMS, webhooks and keys |
| `src/Kimlik.Contracts` | The API's request and response types, shared with the .NET SDK |
| `sdk` | The .NET and JavaScript packages |
| `samples` | A single-page app and API protected by Kimlik |
| `charts/kimlik` | The Helm chart |
| `conformance`, `tools` | The OpenID conformance suite's configuration, and the load test |

The [design](design.md) explains the architecture and why it is so, and [decision records](adr) hold the larger choices.
