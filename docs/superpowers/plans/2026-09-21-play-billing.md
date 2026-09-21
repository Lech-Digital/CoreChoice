# Google Play Billing Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn a paid Google Play purchase into analyses on the coin ledger, so the coins screen's buy buttons can be switched on.

**Architecture:** A thin adapter over the Google Play Developer API (`androidpublisher` v3) is split from the rules that decide which purchase states earn coins, so those rules are testable without the SDK or a network. `POST /api/billing/redeem` validates the token with Google, writes a `PurchaseRedemptions` marker row whose primary key *is* the once-only rule, grants the coins, then consumes the purchase with Google. Production refuses to start without readable Play credentials.

**Tech Stack:** .NET 10, ASP.NET Core Minimal APIs, EF Core + SQLite, `Google.Apis.AndroidPublisher.v3`, xUnit + NSubstitute + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-09-21-play-billing-design.md`

## Global Constraints

- **Package name:** `com.adziusmaster.corechoice`
- **Product ids** (from `AnalysisPackCatalog`, already live in Play Console): `corechoice.analyses.10` → 10, `corechoice.analyses.30` → 30, `corechoice.analyses.100` → 100. The server reads these from `AnalysisPackCatalog.Entries`; it never trusts a coin count sent by the client.
- **`Google.Apis.AndroidPublisher.v3` version `1.75.0.4246`** — same version PurePrep runs in production on this host.
- **Every expected refusal returns HTTP 200 with `granted: false`.** The client calls this route through `SendAsync`, which throws on any non-2xx. Only `ValidationUnavailable` (502) and malformed input (400) are non-2xx. Inverting this makes a refused purchase look like a network error and a network error look like a refusal — which is the flag deciding whether a paid ticket is consumed or left for Google to refund.
- **All new server types are `internal`.** `InternalsVisibleTo` already covers `CoreChoice.Server.Tests`.
- **Modern C#:** file-scoped namespaces, primary constructors, records for DTOs and value objects.
- **Async all the way**, `CancellationToken` on every IO signature. The two calls *after* the marker row commits (grant, consume) deliberately pass `CancellationToken.None`.
- **Test naming:** `MethodName_StateUnderTest_ExpectedBehavior`, strict AAA with `// Arrange` / `// Act` / `// Assert` comments. Mock only outbound ports; never mock `IBillingStore` or domain types.
- **Commit messages:** no `Co-Authored-By` trailer, no "Generated with" line.

---

## File Structure

**Created:**

| File | Responsibility |
|---|---|
| `src/CoreChoice.Server/Services/PlayOptions.cs` | Play config + `IsConfigured` |
| `src/CoreChoice.Server/Services/PlayValidatorSelection.cs` | Pure function choosing real vs dev validator; throws in Production when unconfigured |
| `src/CoreChoice.Server/Services/PlayPurchaseValidator.cs` | `IPlayPurchaseValidator`, verdict rules, `DevPlayPurchaseValidator` |
| `src/CoreChoice.Server/Services/AndroidPublisherLookup.cs` | `IPlayPurchaseLookup` + the Google SDK adapter |
| `src/CoreChoice.Server/Services/BillingStore.cs` | `IBillingStore` — validate, marker row, grant, consume |
| `src/CoreChoice.Server/Endpoints/BillingEndpoint.cs` | `POST /api/billing/redeem` |
| `docs/play-validation-setup.md` | Provisioning and rotation, mirroring PurePrep's |
| `tests/CoreChoice.Server.Tests/Services/PlayValidatorSelectionTests.cs` | |
| `tests/CoreChoice.Server.Tests/Services/PlayPurchaseValidatorTests.cs` | |
| `tests/CoreChoice.Server.Tests/Services/BillingStoreTests.cs` | |
| `tests/CoreChoice.Server.Tests/Endpoints/BillingEndpointTests.cs` | |

**Modified:**

| File | Change |
|---|---|
| `src/CoreChoice.Server/CoreChoice.Server.csproj` | Add the Google package reference |
| `src/CoreChoice.Server/Data/Entities.cs` | Add `PurchaseRedemption` |
| `src/CoreChoice.Server/Data/ServerDbContext.cs` | `DbSet` + key/ticks config |
| `src/CoreChoice.Server/Data/SchemaInitializer.cs` | Idempotent `CREATE TABLE IF NOT EXISTS` |
| `src/CoreChoice.Server/Endpoints/Contracts.cs` | `RedeemPurchaseRequest` |
| `src/CoreChoice.Server/Program.cs` | Options, selection, registrations, rate-limit policy, route |
| `src/CoreChoice/Presentation/CoinsViewModel.cs` | `PurchasingEnabled = true`; guard `ConsumeAsync` |
| `tests/CoreChoice.Server.Tests/TestSupport/CoreChoiceAppFactory.cs` | Allow a substituted validator |
| `tests/CoreChoice.App.Tests/Presentation/CoinsViewModelTests.cs` | Consume-throws-after-grant test |
| `deploy/docker-compose.prod.yml` | Play env vars + secrets mount |
| `DEPLOY.md` | Play configuration section |

---

### Task 1: Play configuration and fail-closed selection

No Google SDK involved. A pure function decides which validator runs, and a test pins the Production-without-credentials case — the rule cannot then drift from the comment describing it, which is exactly how PurePrep's original defect survived review.

**Files:**
- Create: `src/CoreChoice.Server/Services/PlayOptions.cs`
- Create: `src/CoreChoice.Server/Services/PlayValidatorSelection.cs`
- Test: `tests/CoreChoice.Server.Tests/Services/PlayValidatorSelectionTests.cs`

**Interfaces:**
- Produces: `PlayOptions` (`SectionName`, `PackageName`, `ServiceAccountJsonPath`, `IsConfigured`); `PlayValidatorChoice { GooglePlay, Development }`; `PlayValidatorSelection.Select(bool isProduction, PlayOptions options) -> PlayValidatorChoice`.

- [ ] **Step 1: Write the failing test**

```csharp
using CoreChoice.Server.Services;
using FluentAssertions;

namespace CoreChoice.Server.Tests.Services;

public sealed class PlayValidatorSelectionTests
{
    [Fact]
    public void Select_InProductionWithNoKeyConfigured_ShouldThrowRatherThanRunUnvalidated()
    {
        // Arrange
        var options = new PlayOptions { ServiceAccountJsonPath = null };

        // Act
        var act = () => PlayValidatorSelection.Select(isProduction: true, options);

        // Assert — the whole point of the rule: a misconfigured production server must not boot.
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Play__ServiceAccountJsonPath*");
    }

    [Fact]
    public void Select_InProductionWithAKeyPathThatDoesNotExist_ShouldThrow()
    {
        // Arrange — a path that is set but unreadable is the likelier production failure: a
        // missing volume mount, not a missing setting.
        var options = new PlayOptions { ServiceAccountJsonPath = "/nonexistent/play.json" };

        // Act
        var act = () => PlayValidatorSelection.Select(isProduction: true, options);

        // Assert
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Select_OutsideProductionWithNoKey_ShouldChooseTheDevelopmentValidator()
    {
        // Arrange
        var options = new PlayOptions { ServiceAccountJsonPath = null };

        // Act
        var choice = PlayValidatorSelection.Select(isProduction: false, options);

        // Assert
        choice.Should().Be(PlayValidatorChoice.Development);
    }

    [Fact]
    public void Select_WithAReadableKeyFile_ShouldChooseGooglePlayEvenOutsideProduction()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"play-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{}");
        try
        {
            var options = new PlayOptions { ServiceAccountJsonPath = path };

            // Act
            var choice = PlayValidatorSelection.Select(isProduction: false, options);

            // Assert
            choice.Should().Be(PlayValidatorChoice.GooglePlay);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter PlayValidatorSelectionTests`
Expected: FAIL — `PlayOptions` and `PlayValidatorSelection` do not exist (compile error).

- [ ] **Step 3: Write minimal implementation**

`src/CoreChoice.Server/Services/PlayOptions.cs`:

```csharp
namespace CoreChoice.Server.Services;

/// <summary>Google Play Developer API configuration. Bound from the "Play" configuration section.</summary>
internal sealed class PlayOptions
{
    public const string SectionName = "Play";

    /// <summary>The app's Play package name. Must match the AAB uploaded to the Play Console.</summary>
    public string PackageName { get; set; } = "com.adziusmaster.corechoice";

    /// <summary>Path to the mounted service-account JSON key file.</summary>
    public string? ServiceAccountJsonPath { get; set; }

    /// <summary>True only when real Google validation can actually be performed.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ServiceAccountJsonPath) && File.Exists(ServiceAccountJsonPath);
}
```

`src/CoreChoice.Server/Services/PlayValidatorSelection.cs`:

```csharp
namespace CoreChoice.Server.Services;

internal enum PlayValidatorChoice
{
    GooglePlay,
    Development,
}

/// <summary>
/// Chooses the purchase validator. A pure function rather than an inline branch in the composition
/// root, so the rule that Production must never run unvalidated is covered by a test instead of by
/// a comment. PurePrep's ADR 0001 records what happens otherwise: a dev validator returning true
/// for any token, registered unconditionally, with two separate comments asserting it was never
/// used in production.
/// </summary>
internal static class PlayValidatorSelection
{
    public static PlayValidatorChoice Select(bool isProduction, PlayOptions options)
    {
        if (options.IsConfigured)
            return PlayValidatorChoice.GooglePlay;

        if (isProduction)
            throw new InvalidOperationException(
                "Google Play purchase validation is not configured. Set Play__ServiceAccountJsonPath " +
                "to a readable service-account JSON key with Android Publisher access. Refusing to " +
                "start: without it the server would have no way to tell a real purchase from a " +
                "forged token, and POST /api/billing/redeem mints analyses.");

        return PlayValidatorChoice.Development;
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter PlayValidatorSelectionTests`
Expected: PASS, 4 tests.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice.Server/Services/PlayOptions.cs \
        src/CoreChoice.Server/Services/PlayValidatorSelection.cs \
        tests/CoreChoice.Server.Tests/Services/PlayValidatorSelectionTests.cs
git commit -m "Refuse to start in Production without Play credentials"
```

---

### Task 2: The Google adapter

A deliberately thin translation layer over the SDK, holding no rules. It is the only file that references `Google.Apis`, and it is not unit-tested: there is nothing to assert that would not just be re-asserting the SDK. `deploy/verify-play-access.py` already proves the credential path end-to-end against the real API.

**Files:**
- Modify: `src/CoreChoice.Server/CoreChoice.Server.csproj`
- Create: `src/CoreChoice.Server/Services/AndroidPublisherLookup.cs`

**Interfaces:**
- Consumes: `PlayOptions` (Task 1).
- Produces: `PlayPurchase(int PurchaseState, int ConsumptionState, string? OrderId)`; `IPlayPurchaseLookup.GetProductPurchaseAsync(string productId, string purchaseToken, CancellationToken) -> Task<PlayPurchase?>`; `IPlayPurchaseLookup.ConsumeAsync(string productId, string purchaseToken, CancellationToken) -> Task`.

- [ ] **Step 1: Add the package reference**

In `src/CoreChoice.Server/CoreChoice.Server.csproj`, inside the existing `<ItemGroup>` that holds `PackageReference` entries:

```xml
<PackageReference Include="Google.Apis.AndroidPublisher.v3" Version="1.75.0.4246" />
```

- [ ] **Step 2: Verify it restores**

Run: `dotnet build src/CoreChoice.Server --nologo`
Expected: Build succeeded.

- [ ] **Step 3: Write the adapter**

`src/CoreChoice.Server/Services/AndroidPublisherLookup.cs`:

```csharp
using Google.Apis.AndroidPublisher.v3;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Microsoft.Extensions.Options;

namespace CoreChoice.Server.Services;

/// <summary>The fields of a Google Play product purchase this server makes decisions on.</summary>
internal sealed record PlayPurchase(int PurchaseState, int ConsumptionState, string? OrderId);

/// <summary>
/// Looks a purchase token up with Google, and consumes it. Split from the validator so the rules
/// about which purchase states earn coins can be tested without the Google SDK or a network.
/// </summary>
internal interface IPlayPurchaseLookup
{
    /// <summary>The purchase Google has on record, or <c>null</c> when it knows nothing about the token.</summary>
    Task<PlayPurchase?> GetProductPurchaseAsync(string productId, string purchaseToken, CancellationToken ct = default);

    /// <summary>Consumes the purchase, which also acknowledges it and stops Google's auto-refund clock.</summary>
    Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default);
}

/// <summary>Thin adapter over the Google Play Developer API (androidpublisher v3).</summary>
internal sealed class AndroidPublisherLookup : IPlayPurchaseLookup, IDisposable
{
    private readonly AndroidPublisherService _service;
    private readonly string _packageName;

    public AndroidPublisherLookup(IOptions<PlayOptions> options)
    {
        var settings = options.Value;
        _packageName = settings.PackageName;

        var credential = GoogleCredential
            .FromFile(settings.ServiceAccountJsonPath!)
            .CreateScoped(AndroidPublisherService.Scope.Androidpublisher);

        _service = new AndroidPublisherService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "CoreChoice",
        });
    }

    public async Task<PlayPurchase?> GetProductPurchaseAsync(
        string productId, string purchaseToken, CancellationToken ct = default)
    {
        try
        {
            var purchase = await _service.Purchases.Products
                .Get(_packageName, productId, purchaseToken)
                .ExecuteAsync(ct);

            return new PlayPurchase(
                purchase.PurchaseState ?? -1,
                purchase.ConsumptionState ?? -1,
                purchase.OrderId);
        }
        catch (Google.GoogleApiException ex) when (
            ex.HttpStatusCode is System.Net.HttpStatusCode.NotFound
                              or System.Net.HttpStatusCode.BadRequest)
        {
            // Google knows this app but not this token. 404 means no such purchase; 400 ("Invalid
            // Value") means the token is not even well-formed. Both mean the same thing here — the
            // purchase is not real — and neither is a server fault. Anything else (401/403
            // permissions, 5xx, network) propagates and is treated as "cannot validate right now".
            return null;
        }
    }

    public Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default) =>
        _service.Purchases.Products.Consume(_packageName, productId, purchaseToken).ExecuteAsync(ct);

    public void Dispose() => _service.Dispose();
}
```

- [ ] **Step 4: Verify it builds**

Run: `dotnet build src/CoreChoice.Server --nologo`
Expected: Build succeeded, no warnings about the new file.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice.Server/CoreChoice.Server.csproj \
        src/CoreChoice.Server/Services/AndroidPublisherLookup.cs
git commit -m "Add the Google Play Developer API adapter"
```

---

### Task 3: Purchase validation rules

**Files:**
- Create: `src/CoreChoice.Server/Services/PlayPurchaseValidator.cs`
- Test: `tests/CoreChoice.Server.Tests/Services/PlayPurchaseValidatorTests.cs`

**Interfaces:**
- Consumes: `IPlayPurchaseLookup`, `PlayPurchase` (Task 2).
- Produces: `PurchaseVerdict { Valid, NotFound, Cancelled, Pending, AlreadyConsumed, Unavailable }`; `PurchaseValidation(PurchaseVerdict Verdict, string? OrderId)`; `IPlayPurchaseValidator.ValidateAsync(string productId, string purchaseToken, CancellationToken) -> Task<PurchaseValidation>` and `.ConsumeAsync(string productId, string purchaseToken, CancellationToken) -> Task`.

- [ ] **Step 1: Write the failing test**

```csharp
using CoreChoice.Server.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.Server.Tests.Services;

public sealed class PlayPurchaseValidatorTests
{
    private static IPlayPurchaseLookup LookupReturning(PlayPurchase? purchase)
    {
        var lookup = Substitute.For<IPlayPurchaseLookup>();
        lookup.GetProductPurchaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(purchase);
        return lookup;
    }

    [Fact]
    public async Task ValidateAsync_WhenGoogleReportsAPurchasedUnconsumedOrder_ShouldBeValid()
    {
        // Arrange
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(0, 0, "GPA.1234")));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.Valid);
        result.OrderId.Should().Be("GPA.1234");
    }

    [Fact]
    public async Task ValidateAsync_WhenGoogleKnowsNothingAboutTheToken_ShouldReportNotFound()
    {
        // Arrange
        var validator = new PlayPurchaseValidator(LookupReturning(null));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "forged");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.NotFound);
    }

    [Theory]
    [InlineData(1, PurchaseVerdict.Cancelled)]
    [InlineData(2, PurchaseVerdict.Pending)]
    public async Task ValidateAsync_WhenThePurchaseIsNotInThePurchasedState_ShouldReportThatState(
        int purchaseState, PurchaseVerdict expected)
    {
        // Arrange
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(purchaseState, 0, "GPA.1")));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(expected);
    }

    [Fact]
    public async Task ValidateAsync_WhenThePurchaseWasAlreadyConsumed_ShouldRefuse()
    {
        // Arrange — consumed elsewhere. Our own replays never reach here: the marker row answers first.
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(0, 1, "GPA.1")));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.AlreadyConsumed);
    }

    [Fact]
    public async Task ValidateAsync_WhenThePurchaseCarriesNoOrderId_ShouldRefuse()
    {
        // Arrange
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(0, 0, null)));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.NotFound);
    }

    [Fact]
    public async Task ValidateAsync_WhenGoogleIsUnreachable_ShouldReportUnavailableRatherThanInvalid()
    {
        // Arrange — an outage must never mint coins, but it must also not be reported to the person
        // as "your purchase was refused": the ticket has to stay un-consumed and retryable.
        var lookup = Substitute.For<IPlayPurchaseLookup>();
        lookup.GetProductPurchaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<PlayPurchase?>>(_ => throw new HttpRequestException("network down"));
        var validator = new PlayPurchaseValidator(lookup);

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.Unavailable);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter PlayPurchaseValidatorTests`
Expected: FAIL — `PlayPurchaseValidator` does not exist.

- [ ] **Step 3: Write minimal implementation**

`src/CoreChoice.Server/Services/PlayPurchaseValidator.cs`:

```csharp
namespace CoreChoice.Server.Services;

internal enum PurchaseVerdict
{
    /// <summary>Google confirms a purchased, unconsumed order. The only verdict that earns coins.</summary>
    Valid,
    /// <summary>Google does not recognise the token, or it carries no order id.</summary>
    NotFound,
    Cancelled,
    Pending,
    AlreadyConsumed,
    /// <summary>Google could not be asked. Not a refusal — the caller must let the person retry.</summary>
    Unavailable,
}

internal sealed record PurchaseValidation(PurchaseVerdict Verdict, string? OrderId);

internal interface IPlayPurchaseValidator
{
    Task<PurchaseValidation> ValidateAsync(string productId, string purchaseToken, CancellationToken ct = default);
    Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default);
}

/// <summary>
/// Decides which Google purchase states earn coins. Coins are granted only for a purchase Google
/// confirms is <b>Purchased</b>, <b>not yet consumed</b>, and carrying an order id.
/// </summary>
internal sealed class PlayPurchaseValidator(
    IPlayPurchaseLookup lookup,
    ILogger<PlayPurchaseValidator>? logger = null) : IPlayPurchaseValidator
{
    private const int Purchased = 0;
    private const int NotConsumed = 0;

    public async Task<PurchaseValidation> ValidateAsync(
        string productId, string purchaseToken, CancellationToken ct = default)
    {
        PlayPurchase? purchase;
        try
        {
            purchase = await lookup.GetProductPurchaseAsync(productId, purchaseToken, ct);
        }
        catch (Exception ex)
        {
            // Distinct from a refusal on purpose. No coins are granted either way, but the caller
            // turns this into 502 so the client leaves the ticket un-consumed and retries, rather
            // than telling someone who paid that their purchase was rejected.
            logger?.LogError(ex, "Play validation could not be completed for {ProductId}.", productId);
            return new PurchaseValidation(PurchaseVerdict.Unavailable, null);
        }

        if (purchase is null || string.IsNullOrWhiteSpace(purchase.OrderId))
            return new PurchaseValidation(PurchaseVerdict.NotFound, null);

        if (purchase.PurchaseState != Purchased)
            return new PurchaseValidation(
                purchase.PurchaseState == 2 ? PurchaseVerdict.Pending : PurchaseVerdict.Cancelled, null);

        if (purchase.ConsumptionState != NotConsumed)
            return new PurchaseValidation(PurchaseVerdict.AlreadyConsumed, null);

        return new PurchaseValidation(PurchaseVerdict.Valid, purchase.OrderId);
    }

    public Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default) =>
        lookup.ConsumeAsync(productId, purchaseToken, ct);
}

/// <summary>
/// Local-development validator, used only where <see cref="PlayValidatorSelection"/> permits it —
/// never in Production, which refuses to start rather than select this. Treats any non-empty token
/// as a real purchase so the redeem flow can be exercised without Google credentials.
/// </summary>
internal sealed class DevPlayPurchaseValidator : IPlayPurchaseValidator
{
    public Task<PurchaseValidation> ValidateAsync(
        string productId, string purchaseToken, CancellationToken ct = default) =>
        Task.FromResult(string.IsNullOrWhiteSpace(purchaseToken)
            ? new PurchaseValidation(PurchaseVerdict.NotFound, null)
            : new PurchaseValidation(PurchaseVerdict.Valid, $"DEV-{purchaseToken}"));

    public Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default) =>
        Task.CompletedTask;
}
```

Add `using Microsoft.Extensions.Logging;` if the file does not resolve `ILogger<>` through implicit usings.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter PlayPurchaseValidatorTests`
Expected: PASS, 7 tests (the `[Theory]` contributes 2).

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice.Server/Services/PlayPurchaseValidator.cs \
        tests/CoreChoice.Server.Tests/Services/PlayPurchaseValidatorTests.cs
git commit -m "Grant coins only for a purchased, unconsumed order"
```

---

### Task 4: The PurchaseRedemptions table

**Files:**
- Modify: `src/CoreChoice.Server/Data/Entities.cs`
- Modify: `src/CoreChoice.Server/Data/ServerDbContext.cs`
- Modify: `src/CoreChoice.Server/Data/SchemaInitializer.cs`

**Interfaces:**
- Produces: `PurchaseRedemption` entity; `ServerDbContext.PurchaseRedemptions`.

- [ ] **Step 1: Add the entity**

Append to `src/CoreChoice.Server/Data/Entities.cs`:

```csharp
/// <summary>
/// Records that a Play purchase token has been redeemed. A purchase token is globally unique, so
/// using it as the primary key makes once-only redemption a database guarantee rather than a
/// check-then-act race two concurrent requests could both pass. <see cref="DeviceId"/> is stored
/// because the two replay cases are not the same event: the same device retrying a dropped
/// response must be answered with success, while a different device presenting the same token
/// must be refused.
/// </summary>
internal sealed class PurchaseRedemption
{
    public string PurchaseToken { get; set; } = string.Empty;
    public Guid DeviceId { get; set; }
    public string ProductId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public int CoinsGranted { get; set; }
    public DateTimeOffset RedeemedAt { get; set; }
}
```

- [ ] **Step 2: Configure it**

In `src/CoreChoice.Server/Data/ServerDbContext.cs`, add the set beside the existing ones:

```csharp
public DbSet<PurchaseRedemption> PurchaseRedemptions => Set<PurchaseRedemption>();
```

and, inside `OnModelCreating` after the `PromoRedemption` block:

```csharp
b.Entity<PurchaseRedemption>(e =>
{
    // The token IS the once-only rule. A second insert for the same token fails at the
    // database, which is what makes two concurrent redeems grant exactly once rather than
    // racing past a prior read.
    e.HasKey(x => x.PurchaseToken);
    e.Property(x => x.RedeemedAt).HasConversion(Ticks.To, Ticks.From);
});
```

- [ ] **Step 3: Add the idempotent migration statement**

In `src/CoreChoice.Server/Data/SchemaInitializer.cs`, below the existing post-first-deploy statements:

```csharp
// Purchase redemptions, added after the first deploy. Same reasoning as the promo and framing
// tables above: EnsureCreated does nothing for a database that already exists. Without this the
// live server starts cleanly and then throws "no such table: PurchaseRedemptions" on the first
// real purchase — which lands between someone's payment and their analyses.
await db.Database.ExecuteSqlRawAsync(
    """
    CREATE TABLE IF NOT EXISTS "PurchaseRedemptions" (
        "PurchaseToken" TEXT    NOT NULL CONSTRAINT "PK_PurchaseRedemptions" PRIMARY KEY,
        "DeviceId"      TEXT    NOT NULL,
        "ProductId"     TEXT    NOT NULL,
        "OrderId"       TEXT    NOT NULL,
        "CoinsGranted"  INTEGER NOT NULL,
        "RedeemedAt"    INTEGER NOT NULL
    );
    """, ct);
```

- [ ] **Step 4: Verify the suite still passes**

Run: `dotnet test tests/CoreChoice.Server.Tests --nologo`
Expected: PASS, 163 tests (unchanged — this task adds schema only).

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice.Server/Data/
git commit -m "Add PurchaseRedemptions, keyed on the purchase token"
```

---

### Task 5: The billing store

The heart of it. Real SQLite, no mocked store.

**Files:**
- Create: `src/CoreChoice.Server/Services/BillingStore.cs`
- Test: `tests/CoreChoice.Server.Tests/Services/BillingStoreTests.cs`

**Interfaces:**
- Consumes: `IPlayPurchaseValidator`, `PurchaseVerdict` (Task 3); `PurchaseRedemption` (Task 4); `ICoinStore.GrantAsync(Guid, int, CancellationToken) -> Task<int>`, `.GetBalanceAsync(Guid, CancellationToken) -> Task<int>`; `AnalysisPackCatalog.Entries` from `CoreChoice.Application`.
- Produces: `BillingOutcome { Granted, AlreadyRedeemedElsewhere, PurchaseNotFound, PurchaseCancelled, PurchasePending, PurchaseAlreadyConsumed, UnknownProduct, ValidationUnavailable }`; `BillingRedemption(BillingOutcome Outcome, int CoinsGranted, int Balance)`; `IBillingStore.RedeemAsync(Guid deviceId, string productId, string purchaseToken, CancellationToken) -> Task<BillingRedemption>`.

- [ ] **Step 1: Write the failing test**

```csharp
using CoreChoice.Application;
using CoreChoice.Server.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.Server.Tests.Services;

public sealed class BillingStoreTests
{
    private const string Token = "play-token-abc";
    private const string TenPack = AnalysisPackCatalog.TenAnalysesProductId;

    private static IPlayPurchaseValidator ValidatorReturning(PurchaseVerdict verdict)
    {
        var validator = Substitute.For<IPlayPurchaseValidator>();
        validator.ValidateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PurchaseValidation(verdict, verdict == PurchaseVerdict.Valid ? "GPA.1" : null));
        return validator;
    }

    private static SqliteBillingStore StoreOver(TestDb db, IPlayPurchaseValidator validator) =>
        new(db.Factory, new SqliteCoinStore(db.Factory), validator);

    [Fact]
    public async Task RedeemAsync_WithAValidPurchase_ShouldGrantExactlyTheCatalogCountAndConsumeIt()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var validator = ValidatorReturning(PurchaseVerdict.Valid);
        var store = StoreOver(db, validator);
        var device = Guid.NewGuid();

        // Act
        var result = await store.RedeemAsync(device, TenPack, Token);

        // Assert
        result.Outcome.Should().Be(BillingOutcome.Granted);
        result.CoinsGranted.Should().Be(10);
        result.Balance.Should().Be(10);
        await validator.Received(1).ConsumeAsync(TenPack, Token, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RedeemAsync_WhenTheSameDeviceReplaysTheSameToken_ShouldReportSuccessAndGrantNothingMore()
    {
        // Arrange — a dropped response being retried. Reporting failure here would be a lie that
        // costs the person a purchase they already paid for.
        await using var db = await TestDb.CreateAsync();
        var store = StoreOver(db, ValidatorReturning(PurchaseVerdict.Valid));
        var device = Guid.NewGuid();
        await store.RedeemAsync(device, TenPack, Token);

        // Act
        var result = await store.RedeemAsync(device, TenPack, Token);

        // Assert
        result.Outcome.Should().Be(BillingOutcome.Granted);
        result.Balance.Should().Be(10);
    }

    [Fact]
    public async Task RedeemAsync_WhenADifferentDevicePresentsTheSameToken_ShouldRefuseAndGrantNothing()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = StoreOver(db, ValidatorReturning(PurchaseVerdict.Valid));
        await store.RedeemAsync(Guid.NewGuid(), TenPack, Token);
        var other = Guid.NewGuid();

        // Act
        var result = await store.RedeemAsync(other, TenPack, Token);

        // Assert
        result.Outcome.Should().Be(BillingOutcome.AlreadyRedeemedElsewhere);
        (await new SqliteCoinStore(db.Factory).GetBalanceAsync(other)).Should().Be(0);
    }

    [Theory]
    [InlineData(PurchaseVerdict.NotFound, BillingOutcome.PurchaseNotFound)]
    [InlineData(PurchaseVerdict.Cancelled, BillingOutcome.PurchaseCancelled)]
    [InlineData(PurchaseVerdict.Pending, BillingOutcome.PurchasePending)]
    [InlineData(PurchaseVerdict.AlreadyConsumed, BillingOutcome.PurchaseAlreadyConsumed)]
    [InlineData(PurchaseVerdict.Unavailable, BillingOutcome.ValidationUnavailable)]
    public async Task RedeemAsync_WhenGoogleDoesNotConfirmThePurchase_ShouldGrantNothing(
        PurchaseVerdict verdict, BillingOutcome expected)
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = StoreOver(db, ValidatorReturning(verdict));
        var device = Guid.NewGuid();

        // Act
        var result = await store.RedeemAsync(device, TenPack, Token);

        // Assert
        result.Outcome.Should().Be(expected);
        (await new SqliteCoinStore(db.Factory).GetBalanceAsync(device)).Should().Be(0);
    }

    [Fact]
    public async Task RedeemAsync_WithAProductIdOutsideTheCatalog_ShouldRefuseWithoutAskingGoogle()
    {
        // Arrange — the client's claimed pack arrives over the wire and is not evidence.
        await using var db = await TestDb.CreateAsync();
        var validator = ValidatorReturning(PurchaseVerdict.Valid);
        var store = StoreOver(db, validator);

        // Act
        var result = await store.RedeemAsync(Guid.NewGuid(), "corechoice.analyses.99999", Token);

        // Assert
        result.Outcome.Should().Be(BillingOutcome.UnknownProduct);
        await validator.DidNotReceive()
            .ValidateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RedeemAsync_WhenConsumeThrowsAfterTheCoinsAreGranted_ShouldStillReportSuccess()
    {
        // Arrange — the money moved and the analyses are on the ledger. A failed consume is ours
        // to log, not theirs to see.
        await using var db = await TestDb.CreateAsync();
        var validator = ValidatorReturning(PurchaseVerdict.Valid);
        validator.ConsumeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new HttpRequestException("consume failed"));
        var store = StoreOver(db, validator);
        var device = Guid.NewGuid();

        // Act
        var result = await store.RedeemAsync(device, TenPack, Token);

        // Assert
        result.Outcome.Should().Be(BillingOutcome.Granted);
        result.Balance.Should().Be(10);
    }

    [Fact]
    public async Task RedeemAsync_WhenTheCallerDisconnectsAfterTheMarkerRowCommits_ShouldStillGrantTheCoins()
    {
        // Same shape as PromoStoreTests' equivalent regression. The PurchaseRedemption marker row
        // is written and committed with the caller's token; the coin grant then runs on a separate
        // connection. If that token is cancelled the instant the marker row lands — the realistic
        // shape of a dropped connection — a store that passed the caller's token to GrantAsync
        // loses the grant entirely: the token is recorded as redeemed while the device holds none
        // of the coins it paid for, and every retry replays as success forever. This is the window
        // the CancellationToken.None calls must survive.
        var connection = new SqliteConnection("Filename=:memory:");
        await connection.OpenAsync();
        try
        {
            var plainFactory = new OptionsFactory(
                new DbContextOptionsBuilder<ServerDbContext>().UseSqlite(connection).Options);
            await SchemaInitializer.InitializeAsync(plainFactory);
            var coins = new SqliteCoinStore(plainFactory);

            using var cts = new CancellationTokenSource();
            var interceptor = new CancelAfterFirstWriteInterceptor(cts);
            var interceptingFactory = new OptionsFactory(
                new DbContextOptionsBuilder<ServerDbContext>()
                    .UseSqlite(connection).AddInterceptors(interceptor).Options);
            var store = new SqliteBillingStore(
                interceptingFactory, coins, ValidatorReturning(PurchaseVerdict.Valid));
            var device = Guid.NewGuid();

            // Act
            var result = await store.RedeemAsync(device, TenPack, Token, cts.Token);

            // Assert — the grant the committed marker row promised actually landed.
            result.Outcome.Should().Be(BillingOutcome.Granted);
            (await coins.GetBalanceAsync(device)).Should().Be(10);
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }

    [Fact]
    public async Task RedeemAsync_WhenTwoConcurrentRedeemsRaceForTheSameToken_ShouldGrantExactlyOnce()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = StoreOver(db, ValidatorReturning(PurchaseVerdict.Valid));
        var device = Guid.NewGuid();

        // Act
        var both = await Task.WhenAll(
            store.RedeemAsync(device, TenPack, Token),
            store.RedeemAsync(device, TenPack, Token));

        // Assert
        both.Should().OnlyContain(r => r.Outcome == BillingOutcome.Granted);
        (await new SqliteCoinStore(db.Factory).GetBalanceAsync(device)).Should().Be(10);
    }
}
```

> Follow the existing `TestDb` usage in `tests/CoreChoice.Server.Tests/Services/PromoStoreTests.cs`. If its factory method or disposal differs from `TestDb.CreateAsync()` above, match that file rather than this snippet.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter BillingStoreTests`
Expected: FAIL — `SqliteBillingStore` does not exist.

- [ ] **Step 3: Write minimal implementation**

`src/CoreChoice.Server/Services/BillingStore.cs`:

```csharp
using CoreChoice.Application;
using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

internal enum BillingOutcome
{
    Granted,
    AlreadyRedeemedElsewhere,
    PurchaseNotFound,
    PurchaseCancelled,
    PurchasePending,
    PurchaseAlreadyConsumed,
    UnknownProduct,
    ValidationUnavailable,
}

internal sealed record BillingRedemption(BillingOutcome Outcome, int CoinsGranted, int Balance);

internal interface IBillingStore
{
    Task<BillingRedemption> RedeemAsync(
        Guid deviceId, string productId, string purchaseToken, CancellationToken ct = default);
}

internal sealed class SqliteBillingStore(
    IDbContextFactory<ServerDbContext> factory,
    ICoinStore coins,
    IPlayPurchaseValidator validator,
    ILogger<SqliteBillingStore>? logger = null) : IBillingStore
{
    public async Task<BillingRedemption> RedeemAsync(
        Guid deviceId, string productId, string purchaseToken, CancellationToken ct = default)
    {
        // How many analyses a pack contains is decided here, from the catalog both the app and this
        // server read. The count the client sent is not consulted — it arrived over the wire.
        var pack = AnalysisPackCatalog.Entries.FirstOrDefault(e => e.ProductId == productId);
        if (pack.ProductId is null)
            return await RefusedAsync(BillingOutcome.UnknownProduct, deviceId, ct);

        await using var db = await factory.CreateDbContextAsync(ct);

        var existing = await db.PurchaseRedemptions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PurchaseToken == purchaseToken, ct);
        if (existing is not null)
            return await ReplayAsync(existing, deviceId, ct);

        var validation = await validator.ValidateAsync(productId, purchaseToken, ct);
        if (validation.Verdict != PurchaseVerdict.Valid)
            return await RefusedAsync(Map(validation.Verdict), deviceId, ct);

        db.PurchaseRedemptions.Add(new PurchaseRedemption
        {
            PurchaseToken = purchaseToken,
            DeviceId = deviceId,
            ProductId = productId,
            OrderId = validation.OrderId!,
            CoinsGranted = pack.Analyses,
            RedeemedAt = DateTimeOffset.UtcNow,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Lost the race to redeem this token. Whoever won it wrote the row; re-read it and
            // answer on the same terms a sequential replay would get.
            await using var reread = await factory.CreateDbContextAsync(ct);
            var winner = await reread.PurchaseRedemptions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.PurchaseToken == purchaseToken, ct);
            return winner is null
                ? await RefusedAsync(BillingOutcome.ValidationUnavailable, deviceId, ct)
                : await ReplayAsync(winner, deviceId, ct);
        }

        // The marker row above is committed. If this grant were cancelled by the caller's token,
        // the token would be recorded as redeemed while the coins never arrived, and every retry
        // would find the row and return success forever — the record and the grant would have
        // diverged. CancellationToken.None, matching DeviceSeed, ProfileGrant and PromoRedemption.
        var balance = await coins.GrantAsync(deviceId, pack.Analyses, CancellationToken.None);

        // Consuming acknowledges the purchase and stops Google's three-day auto-refund clock. Done
        // here rather than on the client so that an app killed between the grant and the consume
        // cannot leave a refunded purchase whose coins were kept. A failure is logged, never
        // surfaced: the person paid and holds what they paid for.
        try
        {
            await validator.ConsumeAsync(productId, purchaseToken, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex,
                "Coins granted but the Play purchase could not be consumed. Order {OrderId}, " +
                "product {ProductId}. The product cannot be repurchased until this resolves.",
                validation.OrderId, productId);
        }

        return new BillingRedemption(BillingOutcome.Granted, pack.Analyses, balance);
    }

    private async Task<BillingRedemption> ReplayAsync(
        PurchaseRedemption row, Guid deviceId, CancellationToken ct) =>
        row.DeviceId == deviceId
            ? new BillingRedemption(
                BillingOutcome.Granted, row.CoinsGranted, await coins.GetBalanceAsync(deviceId, ct))
            : await RefusedAsync(BillingOutcome.AlreadyRedeemedElsewhere, deviceId, ct);

    private async Task<BillingRedemption> RefusedAsync(
        BillingOutcome outcome, Guid deviceId, CancellationToken ct) =>
        new(outcome, 0, await coins.GetBalanceAsync(deviceId, ct));

    private static BillingOutcome Map(PurchaseVerdict verdict) => verdict switch
    {
        PurchaseVerdict.Cancelled => BillingOutcome.PurchaseCancelled,
        PurchaseVerdict.Pending => BillingOutcome.PurchasePending,
        PurchaseVerdict.AlreadyConsumed => BillingOutcome.PurchaseAlreadyConsumed,
        PurchaseVerdict.Unavailable => BillingOutcome.ValidationUnavailable,
        _ => BillingOutcome.PurchaseNotFound,
    };
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter BillingStoreTests`
Expected: PASS, 12 tests (the `[Theory]` contributes 5). The cancellation test needs the same usings as `PromoStoreTests` — `Microsoft.Data.Sqlite`, `Microsoft.EntityFrameworkCore`, `CoreChoice.Server.Data`, and the `OptionsFactory` + `CancelAfterFirstWriteInterceptor` helpers from `TestSupport`.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice.Server/Services/BillingStore.cs \
        tests/CoreChoice.Server.Tests/Services/BillingStoreTests.cs
git commit -m "Redeem a Play purchase once, and only for what the catalog says"
```

---

### Task 6: The endpoint and wiring

**Files:**
- Create: `src/CoreChoice.Server/Endpoints/BillingEndpoint.cs`
- Modify: `src/CoreChoice.Server/Endpoints/Contracts.cs`
- Modify: `src/CoreChoice.Server/Program.cs`
- Modify: `tests/CoreChoice.Server.Tests/TestSupport/CoreChoiceAppFactory.cs`
- Test: `tests/CoreChoice.Server.Tests/Endpoints/BillingEndpointTests.cs`

**Interfaces:**
- Consumes: `IBillingStore`, `BillingOutcome` (Task 5); `IPlayPurchaseValidator`, `DevPlayPurchaseValidator` (Task 3); `PlayValidatorSelection` (Task 1); `AndroidPublisherLookup` (Task 2); existing `GrantResponse(Guid DeviceId, int Balance, bool Granted, string? Reason)`.
- Produces: `RedeemPurchaseRequest(Guid DeviceId, string ProductId, string PurchaseToken)`; route `POST /api/billing/redeem`.

- [ ] **Step 1: Write the failing test**

```csharp
using System.Net;
using System.Net.Http.Json;
using CoreChoice.Application;
using CoreChoice.Server.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.Server.Tests.Endpoints;

public sealed class BillingEndpointTests
{
    private static object Body(Guid device, string product = AnalysisPackCatalog.TenAnalysesProductId,
        string token = "play-token") =>
        new { deviceId = device, productId = product, purchaseToken = token };

    private static IPlayPurchaseValidator ValidatorReturning(PurchaseVerdict verdict)
    {
        var validator = Substitute.For<IPlayPurchaseValidator>();
        validator.ValidateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PurchaseValidation(verdict, verdict == PurchaseVerdict.Valid ? "GPA.1" : null));
        return validator;
    }

    [Fact]
    public async Task Redeem_WithAValidPurchase_ShouldGrantTheAnalyses()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(new FakeGeminiClient())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Valid),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.NewGuid()));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await response.Content.ReadFromJsonAsync<GrantDto>();
        dto!.Granted.Should().BeTrue();
        dto.Balance.Should().Be(10);
    }

    [Theory]
    [InlineData(PurchaseVerdict.NotFound)]
    [InlineData(PurchaseVerdict.Cancelled)]
    [InlineData(PurchaseVerdict.Pending)]
    [InlineData(PurchaseVerdict.AlreadyConsumed)]
    public async Task Redeem_WhenGoogleRefusesThePurchase_ShouldAnswer200WithGrantedFalse(
        PurchaseVerdict verdict)
    {
        // Arrange — the client reads this route through SendAsync, which throws on any non-2xx.
        // A 4xx here would be read as a transport failure and the paid ticket consumed wrongly.
        using var factory = new CoreChoiceAppFactory(new FakeGeminiClient())
        {
            PlayValidator = ValidatorReturning(verdict),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.NewGuid()));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await response.Content.ReadFromJsonAsync<GrantDto>();
        dto!.Granted.Should().BeFalse();
        dto.Reason.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Redeem_WhenGoogleCannotBeReached_ShouldAnswer502SoTheTicketStaysUnconsumed()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(new FakeGeminiClient())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Unavailable),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.NewGuid()));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task Redeem_WithAnEmptyDeviceId_ShouldReturnBadRequest()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(new FakeGeminiClient())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Valid),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.Empty));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Redeem_WithABlankPurchaseToken_ShouldReturnBadRequest()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(new FakeGeminiClient())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Valid),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/billing/redeem", Body(Guid.NewGuid(), token: "   "));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private sealed record GrantDto(Guid DeviceId, int Balance, bool Granted, string? Reason);
}
```

> Match how sibling endpoint tests construct `CoreChoiceAppFactory` and their Gemini fake — see `tests/CoreChoice.Server.Tests/Endpoints/PromoEndpointTests.cs`. Use whatever fake client that file uses rather than `FakeGeminiClient` if the name differs.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter BillingEndpointTests`
Expected: FAIL — `PlayValidator` is not a member of `CoreChoiceAppFactory`, and the route does not exist.

- [ ] **Step 3: Let the factory substitute a validator**

In `tests/CoreChoice.Server.Tests/TestSupport/CoreChoiceAppFactory.cs`, add the property and honour it. An `init` property rather than a constructor parameter because the constructor already ends in `params IInterceptor[]`:

```csharp
/// <summary>Replaces the Play validator, so an endpoint test can choose Google's answer.</summary>
public IPlayPurchaseValidator? PlayValidator { get; init; }
```

and inside `ConfigureWebHost`'s `ConfigureServices` callback, after the Gemini replacement:

```csharp
if (PlayValidator is not null)
{
    services.RemoveAll(typeof(IPlayPurchaseValidator));
    services.AddSingleton(PlayValidator);
}
```

Add `using CoreChoice.Server.Services;` to that file if it is not already present.

- [ ] **Step 4: Add the request contract**

In `src/CoreChoice.Server/Endpoints/Contracts.cs`, beside `RedeemCodeRequest`:

```csharp
internal sealed record RedeemPurchaseRequest(Guid DeviceId, string ProductId, string PurchaseToken);
```

- [ ] **Step 5: Write the endpoint**

`src/CoreChoice.Server/Endpoints/BillingEndpoint.cs`:

```csharp
using CoreChoice.Server.Services;

namespace CoreChoice.Server.Endpoints;

/// <summary>
/// Turns a paid Google Play purchase into analyses.
///
/// <para><b>Every expected refusal answers 200 with <c>granted: false</c>.</b> The app calls this
/// through <c>CoreChoiceApiClient.SendAsync</c>, which throws on any non-2xx, and
/// <c>CoinsViewModel.BuyAsync</c> reads a thrown exception as "nothing completed, leave the ticket
/// un-consumed for Google to refund" but a <c>granted: false</c> reply as "refused, show why".
/// Returning 4xx for a refusal would swap those two meanings, and with them the decision about
/// whether someone's paid ticket is thrown away.</para>
/// </summary>
internal static class BillingEndpoint
{
    public static async Task<IResult> Redeem(
        RedeemPurchaseRequest request, IBillingStore billing, CancellationToken ct)
    {
        if (request.DeviceId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.ProductId)
            || string.IsNullOrWhiteSpace(request.PurchaseToken))
        {
            return Results.BadRequest(new { error = "deviceId, productId and purchaseToken are required." });
        }

        var result = await billing.RedeemAsync(request.DeviceId, request.ProductId, request.PurchaseToken, ct);

        // The one refusal that is NOT the person's fault and NOT final. 502 keeps the ticket
        // un-consumed so they can try again once Google is reachable.
        if (result.Outcome == BillingOutcome.ValidationUnavailable)
            return Results.StatusCode(StatusCodes.Status502BadGateway);

        var granted = result.Outcome == BillingOutcome.Granted;
        return Results.Ok(new GrantResponse(
            request.DeviceId, result.Balance, granted, granted ? null : Reason(result.Outcome)));
    }

    private static string Reason(BillingOutcome outcome) => outcome switch
    {
        BillingOutcome.PurchaseCancelled => "purchase-cancelled",
        BillingOutcome.PurchasePending => "purchase-pending",
        BillingOutcome.PurchaseAlreadyConsumed => "purchase-already-consumed",
        BillingOutcome.AlreadyRedeemedElsewhere => "already-redeemed",
        BillingOutcome.UnknownProduct => "unknown-product",
        _ => "purchase-not-found",
    };
}
```

- [ ] **Step 6: Wire it up**

In `src/CoreChoice.Server/Program.cs`:

Options, beside the other `Configure` calls:

```csharp
builder.Services.Configure<PlayOptions>(builder.Configuration.GetSection(PlayOptions.SectionName));
```

Stores, beside the other `AddScoped` registrations:

```csharp
builder.Services.AddScoped<IBillingStore, SqliteBillingStore>();
```

Validator selection, after the stores block:

```csharp
// ---- Play validation ------------------------------------------------------------------------
// Production refuses to start without a readable service-account key: see PlayValidatorSelection.
var playOptions = builder.Configuration.GetSection(PlayOptions.SectionName).Get<PlayOptions>() ?? new PlayOptions();
if (PlayValidatorSelection.Select(builder.Environment.IsProduction(), playOptions) == PlayValidatorChoice.GooglePlay)
{
    builder.Services.AddSingleton<IPlayPurchaseLookup, AndroidPublisherLookup>();
    builder.Services.AddScoped<IPlayPurchaseValidator, PlayPurchaseValidator>();
}
else
{
    builder.Services.AddScoped<IPlayPurchaseValidator, DevPlayPurchaseValidator>();
}
```

Rate limit, inside `AddRateLimiter`, after the `Promo` policy:

```csharp
// A purchase token is unguessable, so this is not a brute-force target like Promo. The budget
// exists to bound retries from a client stuck in a redeem loop.
options.AddPolicy(RateLimitPolicies.Billing, PerClient(limit: 10, window: TimeSpan.FromMinutes(1)));
```

Add to `RateLimitPolicies`:

```csharp
public const string Billing = "billing";
```

Route, after the promo route:

```csharp
app.MapPost("/api/billing/redeem", BillingEndpoint.Redeem)
    .RequireRateLimiting(RateLimitPolicies.Billing);
```

- [ ] **Step 7: Run tests to verify they pass**

Run: `dotnet test tests/CoreChoice.Server.Tests --nologo`
Expected: PASS. 163 pre-existing + 4 selection + 7 validator + 12 store + 8 endpoint = **194**.

- [ ] **Step 8: Commit**

```bash
git add src/CoreChoice.Server/ tests/CoreChoice.Server.Tests/
git commit -m "Add POST /api/billing/redeem"
```

---

### Task 7: Switch purchasing on in the app

**Files:**
- Modify: `src/CoreChoice/Presentation/CoinsViewModel.cs`
- Test: `tests/CoreChoice.App.Tests/Presentation/CoinsViewModelTests.cs`

**Interfaces:**
- Consumes: nothing new. The client has called `POST /api/billing/redeem` since it was written.

- [ ] **Step 1: Write the failing test**

Add to `CoinsViewModelTests`:

```csharp
[Fact]
public async Task BuyAsync_WhenConsumeThrowsAfterASuccessfulGrant_ShouldKeepTheBalanceAndSayNothing()
{
    // Arrange — the server consumes the purchase itself now, so the client's own consume is a
    // redundant retry. It must never turn a completed purchase into a visible error.
    var billing = Substitute.For<IBillingService>();
    billing.IsSupported.Returns(true);
    billing.BuyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
        .Returns(new PurchaseTicket(CoinsViewModel.TenAnalysesProductId, "token"));
    billing.ConsumeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
        .Returns<Task>(_ => throw new InvalidOperationException("already consumed"));

    var ledger = Substitute.For<ICoinLedgerClient>();
    ledger.RedeemPurchaseAsync(Arg.Any<PurchaseTicket>(), Arg.Any<CancellationToken>())
        .Returns(new GrantResult(true, 10, null));

    var vm = new CoinsViewModel(billing, ledger);

    // Act
    await vm.BuyAsync(CoinsViewModel.TenAnalysesProductId);

    // Assert
    vm.Balance.Should().Be(10);
    vm.Message.Should().BeNull();
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/CoreChoice.App.Tests --filter BuyAsync_WhenConsumeThrowsAfterASuccessfulGrant`
Expected: FAIL — the exception escapes `BuyAsync`.

- [ ] **Step 3: Guard the consume**

In `src/CoreChoice/Presentation/CoinsViewModel.cs`, replace the final line of `BuyAsync`:

```csharp
        await billing.ConsumeAsync(ticket.PurchaseToken, CancellationToken.None);
```

with:

```csharp
        // The server consumes the purchase as part of redeeming it, so this is a redundant retry
        // kept for the case where an older server has not deployed that yet. On an already-consumed
        // token Play answers with a non-OK BillingResult, which this discards — but a disposed
        // client or a dead connection throws, and that must not become a visible failure for a
        // purchase whose coins are already granted and whose balance is already updated.
        try
        {
            await billing.ConsumeAsync(ticket.PurchaseToken, CancellationToken.None);
        }
        catch (Exception)
        {
            // Nothing to tell them: they paid, and they have what they paid for.
        }
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/CoreChoice.App.Tests --filter BuyAsync_WhenConsumeThrowsAfterASuccessfulGrant`
Expected: PASS.

- [ ] **Step 5: Turn purchasing on**

In the same file, change:

```csharp
    private const bool PurchasingEnabled = false;
```

to:

```csharp
    private const bool PurchasingEnabled = true;
```

Update the class doc comment above it, which currently says the constant is "hardcoded false … flip that constant once the endpoint ships". Replace that paragraph with:

```csharp
/// <para>Purchasing is live: <c>POST /api/billing/redeem</c> validates each purchase against the
/// Google Play Developer API before granting. <see cref="CanBuy"/> still defers to
/// <see cref="IBillingService.IsSupported"/>, so a build or device without billing hides buying
/// entirely.</para>
```

- [ ] **Step 6: Run the full app suite**

Run: `dotnet test tests/CoreChoice.App.Tests --nologo`
Expected: PASS, 795 tests (794 pre-existing + 1 new). If any test asserted `CanBuy` is false, update it — that assertion encoded the temporary gate, not a requirement.

- [ ] **Step 7: Commit**

```bash
git add src/CoreChoice/Presentation/CoinsViewModel.cs \
        tests/CoreChoice.App.Tests/Presentation/CoinsViewModelTests.cs
git commit -m "Turn purchasing on"
```

---

### Task 8: Deployment configuration and docs

**Files:**
- Modify: `deploy/docker-compose.prod.yml`
- Modify: `DEPLOY.md`
- Create: `docs/play-validation-setup.md`

- [ ] **Step 1: Add the env vars and the key mount**

In `deploy/docker-compose.prod.yml`, inside `environment:`:

```yaml
      # Google Play purchase validation. Production REFUSES TO START without a readable key:
      # without it the server cannot tell a real purchase from a forged token, and
      # POST /api/billing/redeem mints analyses. See docs/play-validation-setup.md.
      Play__PackageName: ${PLAY_PACKAGE_NAME:-com.adziusmaster.corechoice}
      Play__ServiceAccountJsonPath: ${PLAY_KEY_PATH:-/secrets/play-service-account.json}
```

and in `volumes:`, beside the data volume:

```yaml
      # Read-only, and mounted from outside the build context so the key is never in an image layer.
      - /opt/corechoice/secrets/play-service-account.json:/secrets/play-service-account.json:ro
```

- [ ] **Step 2: Document it in DEPLOY.md**

Add a section after the `.env` block, and add `PLAY_PACKAGE_NAME` / `PLAY_KEY_PATH` to the documented `.env` contents:

````markdown
## Google Play purchase validation

The server validates every purchase with Google before granting analyses, and **refuses to start in
Production** without a readable service-account key. Full provisioning steps, including the Play
Console permissions, are in `docs/play-validation-setup.md`.

Install the key (never in the repo, never in an image layer):

```sh
ssh coldstart-prod 'umask 077 && mkdir -p /opt/corechoice/secrets'
scp ~/keys/corechoice-play.json coldstart-prod:/opt/corechoice/secrets/play-service-account.json
ssh coldstart-prod 'chmod 600 /opt/corechoice/secrets/play-service-account.json'
```

Confirm Google will answer for this app *before* deploying — a deploy made while permissions are
still propagating means buy buttons that charge people and grant nothing:

```sh
./deploy/verify-play-access.py
```

Wait for `READY`. Then redeploy, and confirm the new table exists:

```sh
ssh coldstart-prod 'docker exec corechoice-api sqlite3 /data/corechoice.server.db \
  "PRAGMA table_info(PurchaseRedemptions);"'
```

If the container will not start, the startup error names the missing setting explicitly.
````

- [ ] **Step 3: Write the setup doc**

Use `~/Code/private/PurePrep/docs/play-validation-setup.md` as the template — it is the same
procedure against the same Play account — and substitute CoreChoice's values throughout. Replace its
`verify-play-access.sh` invocation with `./deploy/verify-play-access.py`, which needs no arguments
and does not require the server to build.

Create `docs/play-validation-setup.md` covering: enabling the Google Play Android Developer API; creating the `corechoice-play-billing` service account and its JSON key; inviting that account in Play Console under **Users and permissions** with app access to CoreChoice plus **View financial data** and **Manage orders and subscriptions**; the up-to-24-hour propagation window and what it looks like (`401`, no grants, purchases left un-consumed and auto-refunded, nothing lost); running `./deploy/verify-play-access.py` until `READY`; installing the key on the server; and key rotation — create a second key on the same service account, replace the file, redeploy, then delete the old key, with no Play Console change needed.

State the live values: project `corechoice`, service account `corechoice-play-billing@corechoice.iam.gserviceaccount.com`, package `com.adziusmaster.corechoice`, products `corechoice.analyses.10` / `.30` / `.100`.

- [ ] **Step 4: Verify the compose file parses**

Run: `docker compose -f deploy/docker-compose.prod.yml config >/dev/null && echo OK`
Expected: `OK`. (Warnings about unset variables are expected locally — the `.env` lives on the server.)

- [ ] **Step 5: Commit**

```bash
git add deploy/docker-compose.prod.yml DEPLOY.md docs/play-validation-setup.md
git commit -m "Document and configure Play validation for deployment"
```

---

## Verification before calling this done

- [ ] `dotnet test tests/CoreChoice.Core.Tests --nologo` → 184 passing
- [ ] `dotnet test tests/CoreChoice.Server.Tests --nologo` → 194 passing
- [ ] `dotnet test tests/CoreChoice.App.Tests --nologo` → 795 passing
- [ ] `./deploy/verify-play-access.py` → `READY`
- [ ] The Android project still builds.

Deployment is a separate decision and is **not** part of executing this plan. It requires the key installed on the server first, and it must not happen while `verify-play-access.py` reports anything but `READY`.

## Out of scope

Refund and chargeback clawback (needs Real-time Developer Notifications over Pub/Sub, an inbound webhook, and a negative-balance policy), subscriptions, and any restore-purchases UI. See spec §9.
