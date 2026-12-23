# SDKs

Kimlik speaks OpenID Connect and OAuth 2.0, so any standard library can sign users in with it and check its tokens. These packages do the rest: permissions, plans, API keys, webhooks and the Management API.

| Package | For | Get it from |
| --- | --- | --- |
| `Kimlik.AspNetCore` | Protecting ASP.NET Core APIs | [NuGet](https://www.nuget.org/packages/Kimlik.AspNetCore) |
| `Kimlik.Client` | Calling the Management API from .NET | [NuGet](https://www.nuget.org/packages/Kimlik.Client) |
| `@kimlik/node` | Both, for Node.js backends | the tarball on each [release](https://github.com/motorkiran/kimlik/releases) |
| `@kimlik/elements` | Organization management in your own pages, as web components | the tarball on each [release](https://github.com/motorkiran/kimlik/releases) |

The JavaScript packages are not on npm yet. In every other language, use the Management API directly: each Kimlik serves its OpenAPI document at `/openapi/v1.json` and a reference at `/scalar/v1`.

## .NET

```bash
dotnet add package Kimlik.AspNetCore   # protects APIs; brings Kimlik.Client with it
dotnet add package Kimlik.Client       # only calls the Management API
```

They need .NET 10. Keep them at the version of your Kimlik server or older.

Protect an API with `Kimlik.AspNetCore`: it validates Kimlik access tokens for the API's audience and checks permissions.

```csharp
builder.Services.AddKimlik(options =>
{
    options.Authority = new Uri("https://id.example.com/");
    options.Audience = "invoices-api";
});

app.MapGet("/invoices", (KimlikUser caller) => ...).RequirePermission("invoices:read");
app.MapGet("/invoices/export", ...).RequireFeature("export_pdf");   // with AddKimlikEntitlements()
```

With `options.ApiKeys.Enabled = true`, the API also accepts Kimlik API keys (`Authorization: Bearer kmk_…`) that users and organizations create through the Account API. The caller looks the same as with an access token, and the SDK verifies keys through `Kimlik.Client`, as a service client holding `kimlik.api_keys:verify`, caching each answer for 30 seconds.

Access tokens that clients bound to their keys with DPoP (RFC 9449) are accepted as `Authorization: DPoP …` with a proof, and refused as bearer tokens; `@kimlik/node` does the same. A client gets them by sending a proof with its token requests, and an administrator can require that of a client (`requireDpop`).

Manage users, roles and clients from a backend with `Kimlik.Client`, as a service client that holds the `kimlik` scope and an administrative role. It gets and renews its tokens by itself.

```csharp
builder.Services.AddKimlikClient(options =>
{
    options.Authority = new Uri("https://id.example.com/");
    options.ClientId = "backend";
    options.ClientSecret = builder.Configuration["Kimlik:ClientSecret"];
});

var user = await kimlik.Users.CreateAsync(new CreateUserRequest { Email = "ada@example.com" }, cancellationToken);
```

Receive Kimlik's webhooks, such as `user.created` or `subscription.updated`, at an endpoint registered with `POST /api/v1/webhooks/endpoints`. They follow the [Standard Webhooks](https://www.standardwebhooks.com/) specification, so any of its libraries can check them too:

```csharp
app.MapPost("/webhooks/kimlik", async (HttpRequest request) =>
{
    if (await KimlikWebhook.ReadAsync(request, secret) is not { } webhookEvent)
    {
        return Results.Unauthorized();
    }

    // webhookEvent.Type, webhookEvent.Data.SubjectId…; delivery is at least once, so handle each webhook-id once.
    return Results.Ok();
});
```

The [samples](../samples/README.md) show a single-page app and its API working with Kimlik end to end.

## Node.js

`@kimlik/node`, in [`sdk/js`](../sdk/js), does the same for Node.js backends. It is not on npm yet; until it is, install the tarball attached to each [release](https://github.com/motorkiran/kimlik/releases).

```js
import express from "express";
import { createKimlik, kimlikMiddleware, requirePermission, verifyWebhook } from "@kimlik/node";

const kimlik = createKimlik({
  authority: "https://id.example.com/",
  audience: "invoices-api",
  // Only for API keys, entitlements and the Management API:
  clientId: "invoices-api",
  clientSecret: process.env.KIMLIK_CLIENT_SECRET,
});

app.get("/invoices", kimlikMiddleware(kimlik), requirePermission("invoices:read"), (req, res) => {
  res.json({ caller: req.kimlik.userId, organization: req.kimlik.organizationId });
});

const { data: user } = await kimlik.client.GET("/api/v1/users/{id}", { params: { path: { id } } });
const event = verifyWebhook({ headers: req.headers, body: rawBody, secret }); // null unless Kimlik signed it
```

## Web components

`@kimlik/elements`, in [`sdk/elements`](../sdk/elements), is a set of web components for apps that want organization management inside their own pages rather than on Kimlik's. They list the user's organizations and invitations, manage members, roles and invitations, and change or delete an organization, as the user's roles allow. They call Kimlik with the user's token for the `kimlik.organizations` scope, which reaches nothing else. Releases carry it as a tarball until it is on npm.

```html
<kimlik-organization-members organization="0199c3a1-1111-7d3c-8b4a-5e6f70819203"></kimlik-organization-members>
<script type="module">
  import { configureKimlik } from "@kimlik/elements";
  configureKimlik({ authority: "https://id.example.com/", accessToken: () => getAccessToken() });
</script>
```
