# Getting started

In this guide you run Kimlik on your machine, describe an API to it, and protect that API with permissions. It takes a few minutes and needs Docker (or Podman) with Compose, the [.NET 10 SDK](https://dotnet.microsoft.com/download), and `curl` and `jq` for the last step.

## 1. Run Kimlik

In an empty folder:

```bash
curl -O https://raw.githubusercontent.com/motorkiran/kimlik/main/compose.yaml
docker compose --profile app up -d
```

| Address | What it is |
| --- | --- |
| http://localhost:8080/admin | The admin panel. Sign in as `admin@kimlik.localhost` with `development-only-password`. |
| http://localhost:8080/account | The pages where people manage their own account |
| http://localhost:8080/scalar/v1 | The Management API reference |
| http://localhost:8025 | Mailpit, which catches every email that Kimlik sends |

The keys and passwords in this file are public. Use it to try Kimlik out, and follow the [deployment guide](deployment.md) for anything else.

## 2. Describe your API

You can create permissions, roles and clients in the admin panel. A file is easier to repeat, so put this next to `compose.yaml` as `kimlik.json`:

```json
{
  "$schema": "https://raw.githubusercontent.com/motorkiran/kimlik/main/docs/schemas/provisioning.schema.json",
  "permissions": [{ "key": "invoices:read" }, { "key": "invoices:write" }],
  "roles": [
    { "key": "billing-service", "name": "Billing service", "permissions": ["invoices:read"] }
  ],
  "apiResources": [
    { "scope": "invoices", "audience": "invoices-api", "displayName": "Manage your invoices" }
  ],
  "clients": [
    {
      "clientId": "billing-worker",
      "displayName": "Billing worker",
      "type": "service",
      "scopes": ["invoices"],
      "roles": ["billing-service"],
      "clientSecret": "${Billing:WorkerSecret}"
    }
  ]
}
```

It says that there is an API, `invoices-api`, with two permissions, and a background worker that may call it and only read. Give the file to Kimlik with a `compose.override.yaml`, which Compose picks up by itself:

```yaml
services:
  kimlik:
    environment:
      Kimlik__Provisioning__FilePath: /config/kimlik.json
      Billing__WorkerSecret: a-development-secret-of-32-characters
    volumes:
      - ./kimlik.json:/config/kimlik.json:ro
```

```bash
docker compose --profile app up -d
```

The role, the permissions and the client are now in the admin panel. [Provisioning](provisioning.md) has more about the file.

## 3. Protect the API

```bash
dotnet new web -n InvoicesApi
cd InvoicesApi
dotnet add package Kimlik.AspNetCore
```

Replace `Program.cs` with:

```csharp
using Kimlik.AspNetCore;
using Kimlik.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddKimlik(options =>
{
    options.Authority = new Uri("http://localhost:8080/");
    options.Audience = "invoices-api";
    options.RequireHttpsMetadata = false; // Only because this Kimlik runs without TLS.
});

var app = builder.Build();
app.MapGet("/invoices", (KimlikUser caller) => new { caller.Subject, caller.Permissions })
    .RequirePermission("invoices:read");
app.MapPost("/invoices", () => Results.NoContent())
    .RequirePermission("invoices:write");
app.Run();
```

```bash
dotnet run --urls http://localhost:5100
```

## 4. Call it

In another terminal, get a token as the worker and call the API with it:

```bash
TOKEN=$(curl -s http://localhost:8080/connect/token \
  -u billing-worker:a-development-secret-of-32-characters \
  -d grant_type=client_credentials -d scope=invoices | jq -r .access_token)

# 401: no token
curl -i http://localhost:5100/invoices

# 200: the worker may read
curl -i http://localhost:5100/invoices -H "Authorization: Bearer $TOKEN"

# 403: but not write
curl -i -X POST http://localhost:5100/invoices -H "Authorization: Bearer $TOKEN"
```

The API checked the token by itself, with the signing keys Kimlik publishes. Tick `invoices:write` for the role under [Roles](http://localhost:8080/admin/roles) in the admin panel, get a new token, and the last call answers 204.

## Next

- **Sign people in.** The [sample](../samples/README.md) is a single-page app and its API: sign-in, roles, plans, API keys and webhooks, end to end.
- **Use the SDKs.** [.NET, Node.js and web components](sdks.md).
- **Choose how people sign in.** [Google, Microsoft, Apple and GitHub, enterprise SSO, or pages of your own](sign-in.md).
- **Go to production.** [Deployment](deployment.md) and [every setting](configuration.md).

To remove everything again, run `docker compose --profile app down -v`.
