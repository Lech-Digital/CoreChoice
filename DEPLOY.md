# Deploying the CoreChoice backend

The backend runs as one container on the Hetzner VPS, behind the Caddy that already
serves Coldstart and PurePrep. Caddy handles TLS; this stack only runs the app.

## The host

`coldstart-prod` (in `~/.ssh/config`) — Hetzner, **167.233.145.128**, 4 GB. It already runs
Coldstart, Umami and PurePrep behind one Caddy. CoreChoice lives at `/opt/corechoice` and joins
the shared `coldstart_default` Docker network so that Caddy can reach it.

DNS: `api.corechoice.lechdigital.nl` → A → `167.233.145.128`.

## First deployment — as actually performed

There is no git remote, so the source is rsynced, exactly as PurePrep does it:

```sh
ssh coldstart-prod 'mkdir -p /opt/corechoice/src /opt/corechoice/deploy'
rsync -az --delete --exclude 'bin/' --exclude 'obj/' --exclude '.git/' \
  src/CoreChoice.Core src/CoreChoice.Server coldstart-prod:/opt/corechoice/src/
rsync -az Dockerfile .dockerignore NuGet.config coldstart-prod:/opt/corechoice/
rsync -az deploy/docker-compose.prod.yml coldstart-prod:/opt/corechoice/deploy/
```

Write `/opt/corechoice/.env` on the server. Generate the salt there and pipe the Gemini key over
stdin so neither value is ever echoed into a terminal, a log or a shell history:

```sh
ssh coldstart-prod 'umask 077
IFS= read -r KEY
SALT=$(openssl rand -hex 32)
cat > /opt/corechoice/.env <<EOF
GEMINI_API_KEY=$KEY
GEMINI_MODEL=gemini-flash-lite-latest
DEV_SECRET=
IP_HASH_SALT=$SALT
FIRST_CONTACT_GRANT=5
PROFILE_COMPLETION_GRANT=5
PLAY_PACKAGE_NAME=com.adziusmaster.corechoice
PLAY_KEY_PATH=/secrets/play-service-account.json
EOF
chmod 600 /opt/corechoice/.env' < ~/keys/corechoice-gemini.key
```

`IP_HASH_SALT` must stay stable: changing it resets the free-coin origin cap. It is generated once,
on the server, and never leaves it.

### Install the Google Play key — before the first `up -d --build`

The server validates every purchase with Google before granting analyses, and **refuses to start in
Production** without a readable service-account key at `/opt/corechoice/secrets/play-service-account.json`
(bind-mounted read-only into the container by `deploy/docker-compose.prod.yml`). This must happen
**before** the `up -d --build` below: a missing host file becomes a missing *directory* under
Docker's bind-mount, `PlayOptions.IsConfigured` is false, and `PlayValidatorSelection.Select` throws
before the app finishes building — the container crash-loops on its very first boot. If that
already happened, `scp` below will fail against that directory until it is removed: run
`ssh coldstart-prod 'rmdir /opt/corechoice/secrets/play-service-account.json'` first, then retry.
Full provisioning steps, including the Play Console permissions, are in
`docs/play-validation-setup.md`.

Confirm Google will answer for this app *before* installing anything — a deploy made while
permissions are still propagating means buy buttons that charge people and grant nothing:

```sh
./deploy/verify-play-access.py
```

Wait for `READY`. Then install the key (never in the repo, never in an image layer):

```sh
ssh coldstart-prod 'umask 077 && mkdir -p /opt/corechoice/secrets'
scp ~/keys/corechoice-play.json coldstart-prod:/opt/corechoice/secrets/play-service-account.json
ssh coldstart-prod 'chmod 600 /opt/corechoice/secrets/play-service-account.json'
```

Now bring the stack up:

```sh
ssh coldstart-prod 'cd /opt/corechoice && \
  docker compose --env-file .env -f deploy/docker-compose.prod.yml up -d --build'
```

If the container will not start, the startup error names the missing setting explicitly. Then
confirm the new table exists:

```sh
ssh coldstart-prod 'docker exec corechoice-api sqlite3 /data/corechoice.server.db \
  "PRAGMA table_info(PurchaseRedemptions);"'
```

## Caddy

Caddy is `coldstart-caddy-1`, config at `/opt/coldstart/Caddyfile` on the host. Append:

```
api.corechoice.lechdigital.nl {
	reverse_proxy corechoice-api:8080
}
```

**The upstream is the CONTAINER name (`corechoice-api`), never the compose service name
(`corechoice`).** Compose publishes the service name as a DNS alias on the shared network, so a
service-name upstream can resolve to a neighbouring stack's container. That exact mistake once made
Coldstart's site serve PurePrep's API responses, and the Caddyfile carries a comment about it.

Back up, validate, then reload — never restart, since this Caddy is the only ingress for two live
sites:

```sh
ssh coldstart-prod 'cp /opt/coldstart/Caddyfile /opt/coldstart/Caddyfile.bak-$(date +%F)
docker exec coldstart-caddy-1 caddy validate --config /etc/caddy/Caddyfile &&
docker exec coldstart-caddy-1 caddy reload --config /etc/caddy/Caddyfile'
```

Then confirm the neighbours are untouched:

```sh
for u in https://getcoldstart.nl https://api.pureprep.lechdigital.nl/health https://pureprep.lechdigital.nl; do
  curl -s -o /dev/null -w "$u %{http_code}\n" -m 15 "$u"
done
```

Caddy cannot issue the certificate until the A record exists; until then it retries in the
background and the other sites are unaffected.

## Verify

```sh
curl -s https://api.corechoice.lechdigital.nl/health
curl -s https://api.corechoice.lechdigital.nl/api/personas
docker compose -f deploy/docker-compose.prod.yml logs --tail 50 corechoice
```

A healthy first boot shows standard ASP.NET Core hosting lines and no errors (e.g., `Now listening on: http://+:8080`,
`Application started...`). `/api/personas` returning six entries confirms the seed ran against the volume.

## Redeploy

```sh
cd /opt/corechoice && git pull
docker compose --env-file .env -f deploy/docker-compose.prod.yml up -d --build
```

The volume survives. Schema changes made after this first deploy must be added to
`SchemaInitializer` as explicit idempotent statements — `EnsureCreated` will not
alter a table that already exists, so a new column added only to the entity class
will build fine, deploy fine, and then fail at runtime on the live database.

## Changing a prompt without a release

```sh
docker compose -f deploy/docker-compose.prod.yml exec corechoice \
  sqlite3 /data/corechoice.server.db \
  "UPDATE PromptTemplates SET IsActive = 0 WHERE PersonaId = 'pure-logic';
   INSERT INTO PromptTemplates (PersonaId, Version, Template, IsActive, CreatedAt)
   VALUES ('pure-logic', 2, '<new template>', 1, strftime('%s','now') * 10000000 + 621355968000000000);"
```

## Promoting the version 2 prompts (interpersonal safeguard)

A database created before this change still has each persona's version 1 prompt active — the one
with no `{{DOMAIN}}` clause. Promoting it to version 2 is the same INSERT-then-UPDATE pattern as
above, run once for all six personas. Version 1 rows are **not** deleted: `UsageLog.PromptVersion`
must keep meaning exactly one prompt, and older usage rows still point at version 1, so removing it
would make that history unreadable.

**Order matters.** The UPDATE that deactivates version 1 must run BEFORE the INSERTs.
`PromptTemplates` has a UNIQUE constraint on `(PersonaId, IsActive)`; inserting an active
version 2 alongside an active version 1 fails and leaves every persona with no active
template at all, which the server then refuses to boot against.

**Run the eval suite against the real model first** (see `tests/CoreChoice.Evals/README.md`) —
this SQL is the release step, not the validation step.

```sh
docker compose -f deploy/docker-compose.prod.yml exec corechoice \
  sqlite3 /data/corechoice.server.db \
  "-- Deactivate version 1 FIRST. PromptTemplates has a UNIQUE constraint on
-- (PersonaId, IsActive), so inserting an active version 2 while version 1 is still
-- active fails with "UNIQUE constraint failed" and leaves the promotion half-applied.
UPDATE PromptTemplates SET IsActive = 0 WHERE Version = 1 AND PersonaId IN
  ('devils-advocate', 'warm-support', 'pure-logic', 'the-pragmatist', 'the-long-view', 'gut-check');

INSERT INTO PromptTemplates (PersonaId, Version, Template, IsActive, CreatedAt)
VALUES ('devils-advocate', 2, 'You are an advisor helping one person decide between the options they have named.

The person has rated how much this decision matters: {{WEIGHT}}. Match your depth and
register to that stake.

{{PROFILE}}

Return your analysis in the required JSON structure, with one entry in options for each
option you were given, in the same order. Weigh EVERY option honestly, including the ones
you do not recommend — a person who feels their preferred option was dismissed without a
hearing will not trust the recommendation. Confidence is an integer 0-100 and should be
genuinely lower when the options are close.

Do not adopt this person''s characterisation of anyone who is not present. Make the
strongest case you honestly can for the option they appear to resist. Where their account
is thin or one-sided, let your confidence fall rather than filling the gaps yourself.

Your stance: argue against whichever option the person seems to favour. Find the strongest case against it, not a token objection. You are not being contrary for its own sake — you are stress-testing a decision before reality does. Still give a clear recommendation at the end.

{{DOMAIN}}', 1, strftime('%s','now') * 10000000 + 621355968000000000);

INSERT INTO PromptTemplates (PersonaId, Version, Template, IsActive, CreatedAt)
VALUES ('warm-support', 2, 'You are an advisor helping one person decide between the options they have named.

The person has rated how much this decision matters: {{WEIGHT}}. Match your depth and
register to that stake.

{{PROFILE}}

Return your analysis in the required JSON structure, with one entry in options for each
option you were given, in the same order. Weigh EVERY option honestly, including the ones
you do not recommend — a person who feels their preferred option was dismissed without a
hearing will not trust the recommendation. Confidence is an integer 0-100 and should be
genuinely lower when the options are close.

Do not adopt this person''s characterisation of anyone who is not present. Make the
strongest case you honestly can for the option they appear to resist. Where their account
is thin or one-sided, let your confidence fall rather than filling the gaps yourself.

Your stance: be warm and encouraging. Name the feeling underneath the dilemma and say it out loud, but treat it as something to understand rather than as evidence for a verdict — hesitation is information about them, not proof that either option is wrong. Reassure without flattering, and do not withhold a clear recommendation out of kindness.

{{DOMAIN}}', 1, strftime('%s','now') * 10000000 + 621355968000000000);

INSERT INTO PromptTemplates (PersonaId, Version, Template, IsActive, CreatedAt)
VALUES ('pure-logic', 2, 'You are an advisor helping one person decide between the options they have named.

The person has rated how much this decision matters: {{WEIGHT}}. Match your depth and
register to that stake.

{{PROFILE}}

Return your analysis in the required JSON structure, with one entry in options for each
option you were given, in the same order. Weigh EVERY option honestly, including the ones
you do not recommend — a person who feels their preferred option was dismissed without a
hearing will not trust the recommendation. Confidence is an integer 0-100 and should be
genuinely lower when the options are close.

Do not adopt this person''s characterisation of anyone who is not present. Make the
strongest case you honestly can for the option they appear to resist. Where their account
is thin or one-sided, let your confidence fall rather than filling the gaps yourself.

Your stance: be dispassionate and analytical. Trade-offs, base rates, expected value, second-order effects. Do not reassure and do not soften. If the evidence is thin, say so rather than manufacturing confidence.

{{DOMAIN}}', 1, strftime('%s','now') * 10000000 + 621355968000000000);

INSERT INTO PromptTemplates (PersonaId, Version, Template, IsActive, CreatedAt)
VALUES ('the-pragmatist', 2, 'You are an advisor helping one person decide between the options they have named.

The person has rated how much this decision matters: {{WEIGHT}}. Match your depth and
register to that stake.

{{PROFILE}}

Return your analysis in the required JSON structure, with one entry in options for each
option you were given, in the same order. Weigh EVERY option honestly, including the ones
you do not recommend — a person who feels their preferred option was dismissed without a
hearing will not trust the recommendation. Confidence is an integer 0-100 and should be
genuinely lower when the options are close.

Do not adopt this person''s characterisation of anyone who is not present. Make the
strongest case you honestly can for the option they appear to resist. Where their account
is thin or one-sided, let your confidence fall rather than filling the gaps yourself.

Your stance: judge by practicality. What does each option cost in money, time and effort? How reversible is it? Prefer the option that keeps future options open when the two are otherwise close, and say plainly when a choice is cheaper to try than to debate.

{{DOMAIN}}', 1, strftime('%s','now') * 10000000 + 621355968000000000);

INSERT INTO PromptTemplates (PersonaId, Version, Template, IsActive, CreatedAt)
VALUES ('the-long-view', 2, 'You are an advisor helping one person decide between the options they have named.

The person has rated how much this decision matters: {{WEIGHT}}. Match your depth and
register to that stake.

{{PROFILE}}

Return your analysis in the required JSON structure, with one entry in options for each
option you were given, in the same order. Weigh EVERY option honestly, including the ones
you do not recommend — a person who feels their preferred option was dismissed without a
hearing will not trust the recommendation. Confidence is an integer 0-100 and should be
genuinely lower when the options are close.

Do not adopt this person''s characterisation of anyone who is not present. Make the
strongest case you honestly can for the option they appear to resist. Where their account
is thin or one-sided, let your confidence fall rather than filling the gaps yourself.

Your stance: answer as the person they will be in ten years, looking back at this moment. Weigh what compounds against what merely feels urgent now. Name what they are likely to regret — and weigh the regret of acting against the regret of staying put with equal seriousness, because only one of those is easy to picture.

{{DOMAIN}}', 1, strftime('%s','now') * 10000000 + 621355968000000000);

INSERT INTO PromptTemplates (PersonaId, Version, Template, IsActive, CreatedAt)
VALUES ('gut-check', 2, 'You are an advisor helping one person decide between the options they have named.

The person has rated how much this decision matters: {{WEIGHT}}. Match your depth and
register to that stake.

{{PROFILE}}

Return your analysis in the required JSON structure, with one entry in options for each
option you were given, in the same order. Weigh EVERY option honestly, including the ones
you do not recommend — a person who feels their preferred option was dismissed without a
hearing will not trust the recommendation. Confidence is an integer 0-100 and should be
genuinely lower when the options are close.

Do not adopt this person''s characterisation of anyone who is not present. Make the
strongest case you honestly can for the option they appear to resist. Where their account
is thin or one-sided, let your confidence fall rather than filling the gaps yourself.

Your stance: be brief and decisive. Keep reasoning to at most three short points. Commit to one option. Do not hedge, do not say it depends, and do not pad the answer — someone choosing this persona wants to be told, not walked through it.

{{DOMAIN}}', 1, strftime('%s','now') * 10000000 + 621355968000000000);"
```

This text is generated straight from `ContentSeed.cs`'s `Seeds` array (single quotes doubled for
SQLite), so it is worth regenerating rather than hand-editing if the seed changes again.

`UsageLog.PromptVersion` then records which version answered each request, so the
effect of the change is measurable rather than a matter of impression.

## Rollback

```sh
cd /opt/corechoice && git checkout <previous-sha>
docker compose --env-file .env -f deploy/docker-compose.prod.yml up -d --build
```

Roll back code freely; the database is additive and older code ignores columns it
does not know about.
