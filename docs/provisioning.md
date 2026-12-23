# Provisioning: configuration as code

Permissions, roles, API resources, clients, features and plans can be declared in a JSON file and kept in version control. The `$schema` line gives you completion and checks in your editor:

```json
{
  "$schema": "https://raw.githubusercontent.com/motorkiran/kimlik/main/docs/schemas/provisioning.schema.json",
  "permissions": [{ "key": "invoices:read" }, { "key": "invoices:write" }],
  "roles": [{ "key": "billing-service", "name": "Billing service", "permissions": ["invoices:read"] }],
  "apiResources": [{ "scope": "invoices", "audience": "invoices-api", "displayName": "Manage your invoices" }],
  "clients": [
    { "clientId": "web", "displayName": "Web app", "type": "spa", "redirectUris": ["https://app.example.com/callback"], "scopes": ["openid", "profile", "invoices"] },
    { "clientId": "billing-worker", "displayName": "Billing worker", "type": "service", "scopes": ["invoices"], "roles": ["billing-service"], "clientSecret": "${Billing:WorkerSecret}" }
  ]
}
```

Set `Kimlik__Provisioning__FilePath` and Kimlik applies the file whenever it prepares the database: it creates what is missing and updates what differs, in one transaction, and never deletes. `${Some:Setting}` reads a client secret from configuration, such as the environment variable `Some__Setting`, so secrets stay out of the file. The same document can be applied with `POST /api/v1/provisioning`, and `GET /api/v1/provisioning` exports the current model.

The [sample's file](../samples/provisioning.json) declares features and plans too.

## When it is applied

Kimlik prepares the database when it starts: it applies migrations, creates the first administrator and applies the provisioning file. With `Kimlik__Database__MigrateOnStartup=false` it does none of that at startup, and the `migrate` command does all of it as a deployment step of its own; see [deployment](deployment.md#database-migrations).
