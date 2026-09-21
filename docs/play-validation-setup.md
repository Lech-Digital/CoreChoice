# Setting up Google Play purchase validation

The server verifies every purchase with Google before granting analyses. It **will not start in
Production** until this is configured — without it, any forged purchase token would be accepted as
proof of payment, and `POST /api/billing/redeem` would mint analyses for free.

You need to do this once. Budget about 20 minutes, plus up to 24 hours for Google to propagate the
new permissions.

Live values for this project:

- GCP project: `corechoice`
- Service account: `corechoice-play-billing@corechoice.iam.gserviceaccount.com`
- Package name: `com.adziusmaster.corechoice`
- Products: `corechoice.analyses.10`, `corechoice.analyses.30`, `corechoice.analyses.100`

---

## 1. Enable the API and create a service account

1. Open the [Google Cloud console](https://console.cloud.google.com/) with the same Google account
   that owns the Play Console developer profile.
2. Select the `corechoice` project (or create it, if it does not exist yet).
3. Go to **APIs & Services → Library**, search for **Google Play Android Developer API**, open it
   and press **Enable**.
4. Go to **IAM & Admin → Service Accounts → Create service account**.
   - Name: `corechoice-play-billing`
   - Skip the optional role and user-access steps — permissions are granted in the Play Console,
     not here.
5. Open the new service account → **Keys → Add key → Create new key → JSON**. A `.json` file
   downloads. **This is the credential. Treat it like a password.**
6. Copy the service account's email address:
   `corechoice-play-billing@corechoice.iam.gserviceaccount.com`.

## 2. Link it in the Play Console

1. Open the [Play Console](https://play.google.com/console/) → **Users and permissions → Invite new
   users**.
2. Paste the service account email address.
3. Under **App permissions**, add **CoreChoice**, then grant:
   - **View financial data**
   - **Manage orders and subscriptions**

   These two, granted at the app level for CoreChoice, are what the validator needs. You do not
   need to touch **Account permissions** — the app-level grant is sufficient on its own; this is
   what was actually used to bring this service account live. Do not grant release or publishing
   permissions.
4. **Invite user**, then confirm.

> Permission changes can take up to 24 hours to take effect. Until then the API returns `401` even
> though everything above is configured correctly — the key is fine, the grant just has not
> propagated yet. If you see this, **waiting is the fix**. Re-cutting a new key does not help; it
> is not a credential problem. Purchases made during that window are not lost: the app leaves them
> un-consumed and Google auto-refunds an un-consumed purchase, so nobody is charged for nothing.

### Check whether the link is live yet

**Do this before installing the key on the server.** Deploying while permissions are still
propagating means real customers are charged and receive nothing.

```bash
./deploy/verify-play-access.py
```

This talks to Google directly — it needs no arguments and does not require the server to build.

| Result | Meaning |
|---|---|
| `READY` | Google accepted the credential and answered for this app. Safe to deploy. |
| `NOT READY` | The key is valid but has no access to the app yet — still propagating, or the Play Console grant is incomplete. Re-run later. |
| `BAD KEY` | Google rejected the credential. Create a fresh JSON key. |

Re-run it until it says `READY`.

## 3. Install the key on the server

If the stack was ever brought up before this key existed, Docker's bind-mount will have created a
*directory* at `/opt/corechoice/secrets/play-service-account.json` in its place (see DEPLOY.md's
crash-loop note) — `scp` below fails against a directory, so remove it first:
`ssh coldstart-prod 'rmdir /opt/corechoice/secrets/play-service-account.json'`.

```bash
ssh coldstart-prod 'umask 077 && mkdir -p /opt/corechoice/secrets'
scp ~/keys/corechoice-play.json coldstart-prod:/opt/corechoice/secrets/play-service-account.json
ssh coldstart-prod 'chmod 600 /opt/corechoice/secrets/play-service-account.json'
```

Then make sure `/opt/corechoice/.env` has:

```bash
PLAY_PACKAGE_NAME=com.adziusmaster.corechoice
PLAY_KEY_PATH=/secrets/play-service-account.json
```

`Play__PackageName` and `Play__ServiceAccountJsonPath` are the config keys the server reads
(`PLAY_KEY_PATH` here is the path *inside* the container — `deploy/docker-compose.prod.yml` mounts
`/opt/corechoice/secrets/play-service-account.json` on the host to `/secrets/play-service-account.json`
in the container, read-only).

Redeploy:

```bash
ssh coldstart-prod 'cd /opt/corechoice && \
  docker compose --env-file .env -f deploy/docker-compose.prod.yml up -d --build'
```

## 4. Verify the deployment

```bash
# Should return {"status":"ok"} — if the container is not running, the key is missing, unreadable,
# or corrupt. Production refuses to boot in that case; it does not start up and degrade quietly.
curl -s https://api.corechoice.lechdigital.nl/health

# A forged token must be rejected. Expect HTTP 200 with "granted":false and
# "reason":"purchase-not-found" in the body — refusals are 200 by design (BillingEndpoint returns
# 200 for every *expected* refusal; the app tells "refused" from "nothing completed, leave it
# un-consumed" by reading the body, not the status code). 400 means the *request* was malformed
# (a missing field), which this well-formed-but-forged request is not.
curl -s -w '\n%{http_code}\n' \
  -X POST https://api.corechoice.lechdigital.nl/api/billing/redeem \
  -H 'Content-Type: application/json' \
  -d '{"deviceId":"00000000-0000-0000-0000-000000000001","productId":"corechoice.analyses.10","purchaseToken":"forged"}'
```

If the container fails to start, check the logs — the startup error names the missing or broken
setting explicitly. This is true both when `Play__ServiceAccountJsonPath` is unset or the file does
not exist, and when the file exists but Google's client library cannot parse it as a service-account
key:

```bash
docker compose -f deploy/docker-compose.prod.yml logs corechoice | tail -20
```

## Rotating the key

Create a second key on the same service account, replace the file, redeploy, then delete the old
key in the Cloud console. No Play Console change is needed.
