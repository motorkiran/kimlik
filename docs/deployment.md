# Deploying Kimlik

Kimlik is one ASP.NET Core application and a PostgreSQL database. This guide covers what a production installation needs; [configuration.md](configuration.md) lists every setting.

## What you need

- PostgreSQL 16 or later, with a database and a user that owns it. Kimlik creates its tables in the `kimlik` schema.
- A container runtime, or the .NET 10 runtime to run the published application.
- A domain with TLS, such as `https://id.example.com`, usually terminated by a reverse proxy or load balancer.
- An SMTP relay for verification, password reset and invitation emails.
- A 256-bit master key: `openssl rand -base64 32`. Store it in your secret manager and back it up with the database.

## The image

Each release publishes an image for amd64 and arm64: `ghcr.io/motorkiran/kimlik:<version>`, such as `ghcr.io/motorkiran/kimlik:0.8.3`. It is a chiseled Ubuntu image that runs as a non-root user and listens on port 8080. Pin a version, and read the [changelog](../CHANGELOG.md) before moving to another.

To build one from source instead:

```bash
dotnet publish src/Kimlik.Server -c Release -t:PublishContainer
```

This builds `kimlik:latest`. Push it to your registry, or use `-p:ContainerRegistry=…` to publish straight to one.

## Run it

```bash
docker run -d --name kimlik -p 127.0.0.1:8080:8080 \
  -e ConnectionStrings__Kimlik="Host=db;Database=kimlik;Username=kimlik;Password=…" \
  -e Kimlik__Server__PublicUrl=https://id.example.com/ \
  -e Kimlik__Security__MasterKey=… \
  -e Kimlik__Email__FromAddress=no-reply@example.com \
  -e Kimlik__Email__Smtp__Host=smtp.example.com \
  -e Kimlik__Email__Smtp__Username=… -e Kimlik__Email__Smtp__Password=… \
  -e Kimlik__Bootstrap__AdminEmail=you@example.com \
  -e Kimlik__Bootstrap__AdminPassword=… \
  -e ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
  ghcr.io/motorkiran/kimlik:0.8.3
```

`-p 127.0.0.1:8080:8080` keeps the port to the machine itself, where the reverse proxy runs. Without the address, Docker opens it on every network interface, often past the host's firewall, and callers could go around the proxy: see [Behind a reverse proxy](#behind-a-reverse-proxy).

On the first start Kimlik creates its tables, its signing and encryption keys and the bootstrap administrator. Sign in at `https://id.example.com/admin`: administrators set up two-factor authentication first. Then remove the bootstrap password from the configuration.

## With Compose

[`compose.production.yaml`](../compose.production.yaml) runs Kimlik and PostgreSQL on one host, behind a reverse proxy on that host. It takes every secret from the environment and stops when one is missing, keeps two-factor authentication on for administrators, and publishes Kimlik on `127.0.0.1:8080` only. Do not use `compose.yaml` for this: its key and passwords are public, and Kimlik refuses to start with them on a public address.

Put the settings in a file named `.env` next to it, which only you can read (`chmod 600 .env`), or let your secret manager set them:

```bash
KIMLIK_PUBLIC_URL=https://id.example.com/
KIMLIK_MASTER_KEY='…'          # openssl rand -base64 32
KIMLIK_POSTGRES_PASSWORD='…'   # openssl rand -hex 32; without ; ' or ", which the connection string would need quoted
KIMLIK_EMAIL_FROM=no-reply@example.com
KIMLIK_SMTP_HOST=smtp.example.com
KIMLIK_SMTP_USERNAME='…'
KIMLIK_SMTP_PASSWORD='…'
KIMLIK_ADMIN_EMAIL=you@example.com
KIMLIK_ADMIN_PASSWORD='…'
```

```bash
docker compose -f compose.production.yaml up -d
```

`KIMLIK_PORT` and `KIMLIK_SMTP_PORT` change the ports from 8080 and 587. After the first sign-in, leave `KIMLIK_ADMIN_EMAIL` and `KIMLIK_ADMIN_PASSWORD` in the file with nothing after the `=`. Other [settings](configuration.md) go in a second file that you add with `-f`, so that a new version of this one replaces the old without losing them.

## On Kubernetes

The Helm chart in [`charts/kimlik`](../charts/kimlik) installs Kimlik against a PostgreSQL that you run. Each release carries it as a package, `kimlik-<version>.tgz`.

```bash
helm install kimlik kimlik-<version>.tgz \
  --set publicUrl=https://id.example.com/ \
  --set secret.existingSecret=kimlik-secrets
```

The Secret holds the connection string and the master key. The chart's [README](../charts/kimlik/README.md) covers settings, the ingress, several instances and running migrations in a Job before each rollout. The rest of this guide applies there too.

## Behind a reverse proxy

Terminate TLS at the proxy and forward to port 8080. With `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, Kimlik takes the client address and scheme from the `X-Forwarded-For` and `X-Forwarded-Proto` headers; rate limits, the audit log and the secure cookies depend on them.

Kimlik believes these headers from whoever connects, so only the proxy may reach its port; anybody else could make up an address. Publish the port on `127.0.0.1` when the proxy runs on the same host. When it runs in a container, put both on a Docker network of their own and publish no port for Kimlik. When it runs on another host, publish the port on a private address and let only the proxy through the firewall. The proxy must add the client's address to `X-Forwarded-For` itself, and set `X-Forwarded-Proto` instead of passing on what the client sent.

The proxy must pass WebSocket connections on `/_blazor` through, for the admin panel.

`Kimlik:Server:PublicUrl` must be the address people see. Kimlik never derives it from request headers, so a wrong `Host` header cannot change the token issuer or the links in emails. Passkeys belong to its host too: moving Kimlik to another host leaves them unusable, and people sign in another way to add new ones.

## Database migrations

By default Kimlik migrates the database at startup, under a PostgreSQL advisory lock, so several instances can start at once. To migrate as a separate deployment step instead, set `Kimlik__Database__MigrateOnStartup=false` and run the image with the `migrate` argument before rolling out:

```bash
docker run --rm -e ConnectionStrings__Kimlik=… -e Kimlik__Security__MasterKey=… -e Kimlik__Server__PublicUrl=… ghcr.io/motorkiran/kimlik:0.8.3 migrate
```

## Upgrading

1. Read the [changelog](../CHANGELOG.md) from your version on; until 1.0, minor versions may break compatibility.
2. Back up the database.
3. Start the new image. It migrates the database, and is ready once `/health/ready` answers 200. Sessions, tokens and keys survive.

To go back, start the old image again. If it does not run on the migrated database, restore the backup first.

Security fixes come only in new releases, some of them because the .NET runtime in the image was updated. Watch the repository's releases on GitHub (**Watch**, **Custom**, **Releases**), so that you hear of them.

## Several instances

Instances share everything through PostgreSQL: Data Protection keys, token keys, the outbox and webhook deliveries. Background work (key rotation, subscription expiry, token pruning, audit retention, email and webhook delivery) is safe to run on every instance; locks make sure each job runs once.

The admin panel keeps a live connection per browser (Blazor Server), so a load balancer in front of several instances needs sticky sessions for `/admin` and `/_blazor`. Alternatively, serve the panel from one internal instance and set `Kimlik__Admin__Enabled=false` on the public ones.

Rate limits are kept per instance, so with *n* instances a client can make up to *n* times the configured requests.

## Health and monitoring

- `GET /health/live` answers while the process runs.
- `GET /health/ready` answers once the database is reachable and the token keys are loaded; route traffic only to ready instances.
- `dotnet /app/Kimlik.Server.dll healthcheck` asks the instance in the same container for `/health/ready` and answers with its exit code. The image has no shell or `curl`, so use it for the health checks of Docker, Podman and Compose. It takes the port from `ASPNETCORE_HTTP_PORTS`; give the address, such as `http://127.0.0.1:9000/`, if Kimlik listens elsewhere.

  ```yaml
  healthcheck:
    test: ["CMD", "dotnet", "/app/Kimlik.Server.dll", "healthcheck"]
    interval: 30s
    timeout: 10s
    start_period: 60s
  ```
- Set `OTEL_EXPORTER_OTLP_ENDPOINT` to export traces, metrics and logs to an OpenTelemetry Collector.

## Backups and recovery

Back up the PostgreSQL database, and keep the master key safe but apart from the backups. A restored database needs the same master key: without it, the token keys, the Data Protection key ring, authenticator secrets and webhook secrets cannot be decrypted, and the installation does not become ready.

### Replacing the published master key

The key in `compose.yaml` and `appsettings.Development.json` is public, so whoever gets a copy of a database encrypted with it, such as a backup, can read its secrets. Kimlik refuses to start with it unless `Kimlik:Server:PublicUrl` is the machine itself. The key cannot be rotated in place: data encrypted with one key is unreadable with another.

If your installation already runs with the published key, set `Kimlik__Security__AllowPublishedMasterKey=true` to keep it running, with a warning in the log at each start, and plan a maintenance window to replace the key. Users, passwords, passkeys, roles, organizations and clients stay. What was encrypted is lost:

- Everyone signs in again, in every app, and APIs fetch the new signing keys.
- Everyone who uses an authenticator app sets it up again, with new recovery codes. That includes administrators, so somebody who learned a password meanwhile could set theirs up first: ask people to sign in soon, and reset passwords you doubt.
- You enter secrets again: those of OpenID Connect connections for single sign-on, and those set at runtime under **Settings**. You rotate the secret of each webhook endpoint and give the new one to its receiver.

1. Note the single sign-on connections, webhook endpoints and runtime secrets you have. Stop every instance and back up the database.
2. Remove what only the old key can read:

   ```sql
   BEGIN;
   DELETE FROM kimlik.token_keys;
   DELETE FROM kimlik.data_protection_keys;
   DELETE FROM kimlik.oidc_tokens;
   DELETE FROM kimlik.user_tokens;
   UPDATE kimlik.users SET two_factor_enabled = false;
   DELETE FROM kimlik.settings WHERE is_secret;
   COMMIT;
   ```
3. Generate a key with `openssl rand -base64 32`, set it as `Kimlik__Security__MasterKey`, remove `Kimlik__Security__AllowPublishedMasterKey` and start Kimlik.
4. Sign in, enter the secrets again, and rotate the webhook secrets.

Backups from before still hold the old secrets under the published key: delete them once you no longer need them. If the database or a backup may have reached somebody else, treat the secrets in it as known to them, and replace them at the identity providers too.

## Hardening checklist

- [ ] Only the reverse proxy can reach Kimlik's port: from outside, `http://<host>:8080` does not answer.
- [ ] TLS everywhere, and `Kimlik:Server:RequireHttps` left on.
- [ ] The master key from a secret manager, not from a file in the image, and never the one in `compose.yaml`.
- [ ] Registration set to `InviteOnly` or `Disabled` unless anyone may sign up.
- [ ] The bootstrap password removed after the first sign-in.
- [ ] The admin panel reachable only from where administrators work, or served from an internal instance.
- [ ] Email delivery configured and tested, so that verification and password resets work.
- [ ] Database backups, restore tested, with the master key kept apart.
- [ ] OTLP export, or at least the logs, collected somewhere you look.
