# Google Play Billing — Server-Side Redemption

**Date:** 2026-09-21
**Status:** Draft for review
**Unblocks:** `CoinsViewModel.PurchasingEnabled`, hardcoded `false` since the coins screen shipped

## Why

The app can already sell. `IBillingService`, `PlayBillingService`, `AnalysisPackCatalog`,
`StorePriceResolver`, `CoinsViewModel.BuyAsync` and `ICoinLedgerClient.RedeemPurchaseAsync` are
written, wired and tested. Real, localised, tax-inclusive Play prices render on the coins screen
today. The buttons are inert for exactly one reason: `POST /api/billing/redeem` does not exist, so
there is nowhere to turn a paid purchase into coins.

This spec adds that endpoint. The client changes in two small ways only: `PurchasingEnabled` flips
to `true`, and the final `ConsumeAsync` in `BuyAsync` gains a `try`/`catch` (see §7).

## The contract is already fixed

`CoreChoiceApiClient.RedeemPurchaseAsync` posts:

```json
{ "deviceId": "<guid>", "productId": "corechoice.analyses.10", "purchaseToken": "<opaque>" }
```

and deserialises the reply into `GrantDto(DeviceId, Balance, Granted, Reason)` — structurally
identical to the server's existing `GrantResponse` (`Contracts.cs:119`), which this endpoint
therefore reuses rather than duplicating.

**The constraint that shapes the whole design:** billing goes through `SendAsync`, not
`SendRawAsync` as promo redemption does. `SendAsync` throws on any non-2xx. So every *expected*
refusal must return **200 with `granted: false`** and a reason string. Only genuine transport
failure may be non-2xx.

This is not a stylistic choice. `CoinsViewModel.BuyAsync` treats a thrown exception as "purchase
not completed, leave the ticket un-consumed for Google to refund or for a later retry", and a
`granted: false` reply as "refused, show the reason". Inverting the two would consume tickets that
should have been left alone, and strand tickets that were genuinely refused.

## 1. The port — `IPlayPurchaseValidator`

`Services/PlayPurchaseValidator.cs`:

```csharp
internal sealed record PurchaseValidation(
    bool Found, int PurchaseState, int ConsumptionState, string? OrderId);

internal interface IPlayPurchaseValidator
{
    Task<PurchaseValidation> ValidateAsync(string productId, string purchaseToken, CancellationToken ct = default);
    Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default);
}
```

Implemented by `GooglePlayPurchaseValidator` over `Google.Apis.AndroidPublisher.v3`, authenticating
as a service account. `purchaseState` follows Google's encoding: `0` purchased, `1` cancelled,
`2` pending.

Everything Google-shaped stops at this interface. The endpoint and the store below are tested
against a substitute, so no test ever needs a network, a key or a Play Console.

## 2. The store — `IBillingStore`

`Services/BillingStore.cs`, modelled directly on `SqlitePromoStore.RedeemAsync`:

1. Validate through the port. A `purchaseState` other than `0`, or a token Google does not know,
   refuses here — before anything is written.
2. Insert the `PurchaseRedemptions` marker row and `SaveChangesAsync`. A `DbUpdateException` means
   the token was already redeemed; see §3 for how the two replay cases diverge.
3. Grant the coins with `CancellationToken.None`.
4. Consume through the port, also with `CancellationToken.None`.

Steps 3 and 4 are uncancellable for the reason already documented three times in this codebase
(`DeviceSeed`, `ProfileGrant`, `PromoRedemption`): the marker row is committed by then, so a
cancellation landing in that window would record the purchase as redeemed while the coins never
arrive, and every retry would find the row and refuse forever.

**Coins per product come from `AnalysisPackCatalog.Entries`.** The server already references
`CoreChoice.Core`. That catalog exists specifically so two lists of product ids cannot drift apart;
making the server a third independent list would defeat the reason it was written. A `productId`
absent from the catalog is a refusal, never a default grant. The client's view of how many
analyses a pack contains is never consulted — it arrives over the wire and is not evidence.

## 3. Replay — the primary key is the rule

```sql
CREATE TABLE IF NOT EXISTS "PurchaseRedemptions" (
    "PurchaseToken" TEXT    NOT NULL CONSTRAINT "PK_PurchaseRedemptions" PRIMARY KEY,
    "DeviceId"      TEXT    NOT NULL,
    "ProductId"     TEXT    NOT NULL,
    "CoinsGranted"  INTEGER NOT NULL,
    "RedeemedAt"    INTEGER NOT NULL
);
```

A Play purchase token is globally unique, so making it the primary key makes once-only redemption a
database guarantee rather than a check-then-act race two concurrent requests could both pass.

The two replay cases are not the same event and must not answer the same way:

| Case | Answer | Why |
|------|--------|-----|
| Same device, same token | `granted: true`, current balance | A dropped response being retried. The coins are on the ledger; reporting failure would be a lie that costs the person a purchase. |
| Different device, same token | `granted: false`, `already-redeemed` | A token moved between devices. This is the case worth refusing. |

Distinguishing them requires reading the marker row's `DeviceId` after the insert collides, which
is why the row stores it.

## 4. Schema

The `CREATE TABLE IF NOT EXISTS` above is appended to `SchemaInitializer`, as an explicit
idempotent statement.

`EnsureCreated` does not alter a database that already exists. That file documents this lesson
twice — once for `PromoCodes` ("which is exactly what happened on the deploy that introduced
them") and once for `FramingReceipts`. A table added only to the entity model builds, deploys, and
then throws `no such table` on the first real purchase. On this endpoint that failure would land
between a person's payment and their coins.

## 5. Configuration and soft-degrade

Two settings, both in `docker-compose.prod.yml` and `DEPLOY.md`:

- `Play__PackageName` — the app id as published.
- `Play__ServiceAccountJsonPath` — path to the key, mounted read-only into the container. A path,
  not the JSON itself: a multi-line private key in an `.env` is awkward to write safely and ends up
  in `docker inspect` output.

**In Production, the composition root refuses to start when either is missing or the key file
cannot be read.** Not a 404 on the route — a hard startup failure naming the missing setting.

This deliberately breaks with how `Dev__Secret` and `Admin__Secret` soft-degrade in this codebase.
Those gate *admin* routes, where absent configuration sensibly means "feature off". Billing is
customer-facing money, and the two cases are not alike.

It follows PurePrep's `docs/adrs/0001-fail-closed-play-purchase-validation.md`, which was written
after a live vulnerability: a dev validator returning `Valid = true` for any non-empty string,
registered unconditionally, with comments in two separate places asserting it was never used in
production. The lesson recorded there is that the dangerous state must be unreachable *by
configuration rather than by convention*, and that misconfiguration must fail loudly.

A 404 would also be fail-closed in the narrow sense — no route, no grants. It is rejected because
it is **silent**. `PurchasingEnabled` is compiled into the shipped APK, so a server that lost its
key would leave live buy buttons in front of people: each purchase is charged by Google, fails to
redeem, is left un-consumed and auto-refunded days later. The money returns, but the operator is
told nothing while it happens. A server that will not start is noticed immediately.

Accepted cost, stated plainly: Production gains a hard dependency on the service-account key. A
missing or expired key is an outage, not a degraded mode. That is the same trade PurePrep accepted,
and it is smaller here than it looks — every analysis in CoreChoice is server-side, so a server that
cannot serve is already an outage for everything except cached history.

Selection lives in a pure function (`PlayValidatorSelection.Select`, after PurePrep) with a test
asserting that Production-without-credentials throws. The rule cannot then drift away from the
comment describing it, which is exactly how the original defect survived review.

## 6. Failure mapping

All of these are **200** with `granted: false`:

| Condition | `reason` |
|-----------|----------|
| `purchaseState == 1` (cancelled) | `purchase-cancelled` |
| `purchaseState == 2` (pending) | `purchase-pending` |
| Token unknown to Google (404) | `purchase-not-found` |
| `productId` not in the catalog | `unknown-product` |
| Token already redeemed by another device | `already-redeemed` |

Non-2xx, deliberately:

| Condition | Status |
|-----------|--------|
| Play Developer API unreachable, timing out, or 5xx | **502** |
| Missing or malformed request fields | **400** |

502 is the one case the client *should* read as transport: the ticket stays un-consumed and the
person can retry once Google is reachable again.

**A consume failure after the coins are granted returns `granted: true`.** The purchase was real,
the money moved, the analyses are on the ledger. A failed consume means the product cannot be
repurchased until Google's own auto-refund window resolves it — a problem to log and fix, not one
to report to someone who has already paid and already received what they paid for.

## 7. Acknowledgement moves to the server

Today `CoinsViewModel.BuyAsync` consumes the ticket client-side after the grant returns. Google
auto-refunds any purchase left unacknowledged for three days, and consuming is what acknowledges
it. So an app killed between the grant and the consume yields a refunded purchase whose coins were
kept.

Once the server holds Developer API credentials it can close that window: consume in the same
request, immediately after granting, uncancellable.

The client's `ConsumeAsync` call stays where it is rather than being deleted, so the app keeps
working unchanged against a server that has not yet deployed this. On a token the server has
already consumed, `PlayBillingService.ConsumeAsync` discards the `BillingResult` it gets back
(`PlayBillingService.cs:149`), so the redundant call is silently ignored rather than raising.

It is not, however, currently guarded. `CoinsViewModel.BuyAsync` awaits that final consume outside
any `try`/`catch`, so anything it *did* throw — a disposed client, a connection failure — would
propagate out of `BuyAsync` after the coins were already granted and the balance already updated,
turning a completed purchase into a visible error. That is a latent fault today and a slightly more
reachable one once the server consumes first, so this work wraps it:

```csharp
try { await billing.ConsumeAsync(ticket.PurchaseToken, CancellationToken.None); }
catch (Exception) { /* Coins are granted; the server has already consumed. Nothing to tell. */ }
```

This is the only client change beyond the constant.

## 8. Testing

xUnit, NSubstitute, FluentAssertions. `IPlayPurchaseValidator` is substituted — it is an outbound
port. `IBillingStore` is never mocked in endpoint tests; the real store runs against SQLite, as
`PromoStoreTests` already does.

Store tests:

- Valid purchase grants exactly the catalog's coin count for that product.
- Same device replaying the same token grants nothing further and reports the unchanged balance as
  a success.
- A second device presenting the same token is refused.
- `purchaseState` 1 and 2 each refuse and grant nothing.
- A token Google does not recognise refuses and grants nothing.
- A `productId` outside the catalog refuses and grants nothing.
- Two concurrent redemptions of one token grant exactly once.
- A caller disconnecting after the marker row commits still receives the coins.
- A consume that throws after a successful grant still reports `granted: true`.

Endpoint tests:

- Every refusal above answers **200** with `granted: false`, never a 4xx — the regression that
  would silently invert the client's consume logic.
- A validator that throws answers 502.
- An empty `deviceId` or blank `purchaseToken` answers 400.
Selection test:

- `PlayValidatorSelection.Select` throws when Production has no readable key — both the unset case
  and the likelier one, a path that is set but points at nothing because a volume mount is missing.
  This is the test that keeps §5's rule from drifting away from the comment describing it.

Client test (`CoinsViewModelTests`):

- A `ConsumeAsync` that throws after a successful grant still leaves `Balance` updated and
  `Message` null — the purchase succeeded and the person is told nothing alarming.

## 9. Out of scope

- **Refunds and chargebacks are not clawed back.** Doing so needs Real-time Developer Notifications
  over Pub/Sub, an inbound webhook, and a policy for a negative balance. That is its own subsystem
  and its own spec.
- **Subscriptions.** The catalog is three one-off consumable packs.
- **Receipt history or restore-purchases UI.** Consumables are consumed; there is nothing to
  restore.
- **iOS.** There is no iOS build.

## 10. Prerequisites outside the codebase

These gate the deploy, not the implementation, and belong to the maintainer:

1. A GCP project with the **Google Play Android Developer API** enabled.
2. A service account in that project, with a JSON key.
3. That service account invited in Play Console under **Users and permissions**, granted **View
   financial data** and **Manage orders and subscriptions**. Propagation is slow — commonly hours.
4. The three products from `AnalysisPackCatalog` **Active** in Play Console.
5. Testers added as **license testers**, or purchases charge real money.

Then `PurchasingEnabled = true`, and the buy buttons come alive.
