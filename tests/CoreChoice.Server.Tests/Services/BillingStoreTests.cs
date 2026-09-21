using CoreChoice.Application;
using CoreChoice.Server.Data;
using CoreChoice.Server.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
        // CancellationToken.None specifically — the caller's token must never reach this call,
        // see the comment above the grant call in SqliteBillingStore.RedeemAsync.
        await validator.Received(1).ConsumeAsync(TenPack, Token, CancellationToken.None);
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
        // Balance (above) is the authoritative figure; CoinsGranted here restates what the
        // original redemption granted, not a second grant. Task 6's endpoint reads both off this
        // same replay path, so pinning it here keeps that contract from drifting silently.
        result.CoinsGranted.Should().Be(10);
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
    internal async Task RedeemAsync_WhenGoogleDoesNotConfirmThePurchase_ShouldGrantNothing(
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
    public async Task RedeemAsync_WhenTheMarkerRowInsertFailsForAReasonOtherThanADuplicateToken_ShouldReportValidationUnavailable()
    {
        // Arrange — the `catch (DbUpdateException)` branch re-reads for a competing row to tell a
        // lost duplicate-token race apart from some other insert failure (a disk error, a
        // constraint this table doesn't expect). No competing row exists here, so the branch must
        // fall through to logging the failure and reporting ValidationUnavailable — not silently
        // treat every insert failure as though someone else had won the race.
        await using var db = await TestDb.CreateAsync(new ThrowOnPurchaseRedemptionInsertInterceptor());
        var validator = ValidatorReturning(PurchaseVerdict.Valid);
        var store = StoreOver(db, validator);
        var device = Guid.NewGuid();

        // Act
        var result = await store.RedeemAsync(device, TenPack, Token);

        // Assert
        result.Outcome.Should().Be(BillingOutcome.ValidationUnavailable);
        result.Balance.Should().Be(0);
        await validator.DidNotReceive()
            .ConsumeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RedeemAsync_WhenGrantAsyncThrows_ShouldSurfaceTheExceptionAndLetARetrySucceed()
    {
        // Arrange — GrantAsync throwing after the marker row committed. The exception must not be
        // swallowed into a refusal outcome, and the marker row it leaves behind must not strand the
        // purchase: a retry against a healthy store, same token, must actually redeem and grant —
        // not replay "granted: true" against coins that were never delivered.
        await using var db = await TestDb.CreateAsync();
        var throwingCoins = Substitute.For<ICoinStore>();
        throwingCoins.GrantAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<Task<int>>(_ => throw new InvalidOperationException("db unavailable"));
        var failingStore = new SqliteBillingStore(db.Factory, throwingCoins, ValidatorReturning(PurchaseVerdict.Valid));
        var device = Guid.NewGuid();

        // Act
        Func<Task> act = async () => await failingStore.RedeemAsync(device, TenPack, Token);

        // Assert — the exception surfaces rather than being swallowed into some refusal outcome.
        await act.Should().ThrowAsync<InvalidOperationException>();

        // Act — a retry, same device and token, against a store whose coin store actually works.
        var retryResult = await StoreOver(db, ValidatorReturning(PurchaseVerdict.Valid))
            .RedeemAsync(device, TenPack, Token);

        // Assert — the marker row was cleaned up, so the retry genuinely redeemed and granted.
        retryResult.Outcome.Should().Be(BillingOutcome.Granted);
        retryResult.CoinsGranted.Should().Be(10);
        (await new SqliteCoinStore(db.Factory).GetBalanceAsync(device)).Should().Be(10);
    }

    [Fact]
    public async Task RedeemAsync_WhenGrantAsyncThrowsAndTheCompensatingDeleteAlsoFails_ShouldSurfaceTheOriginalGrantException()
    {
        // Arrange — the realistic reason GrantAsync throws at all is "the database is unavailable",
        // exactly the condition under which the compensating delete below is also likely to fail.
        // The delete's own exception must not replace the grant's and propagate instead.
        await using var db = await TestDb.CreateAsync(new ThrowOnPurchaseRedemptionDeleteInterceptor());
        var throwingCoins = Substitute.For<ICoinStore>();
        var grantException = new InvalidOperationException("db unavailable");
        throwingCoins.GrantAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<Task<int>>(_ => throw grantException);
        var failingStore = new SqliteBillingStore(db.Factory, throwingCoins, ValidatorReturning(PurchaseVerdict.Valid));
        var device = Guid.NewGuid();

        // Act
        Func<Task> act = async () => await failingStore.RedeemAsync(device, TenPack, Token);

        // Assert — the original grant exception surfaces, not the delete's.
        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(grantException);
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
    public async Task RedeemAsync_WhenAnInsertLosesTheRaceToTheSameDevice_ShouldGrantExactlyOnce()
    {
        // Arrange — this is what drives the store's `catch (DbUpdateException)` branch for real.
        // `Task.WhenAll` over two calls against a shared connection does NOT race: every await on
        // that path completes synchronously (CreateDbContextAsync over an already-open connection,
        // Microsoft.Data.Sqlite's async surface, and the mocked validator all resolve without
        // yielding), so the first call finishes before the second is even invoked — the second
        // would just take the pre-read replay path RedeemAsync_WhenTheSameDeviceReplaysTheSameToken
        // already covers, proving nothing about the catch block. And a shared in-memory connection
        // could not produce the intended race even with real interleaving: two simultaneous write
        // transactions on one SqliteConnection give a connection-state error, not a PK conflict.
        // InsertCompetingPurchaseRedemptionInterceptor instead commits a competing row, for the
        // SAME device, through a second connection the instant the store's own pre-check SELECT
        // returns — guaranteeing the store's own INSERT collides with it.
        var dbPath = Path.Combine(Path.GetTempPath(), $"corechoice-billing-{Guid.NewGuid():N}.db");
        try
        {
            var connectionString = $"Data Source={dbPath};Default Timeout=10;Pooling=False";
            var plainFactory = new OptionsFactory(
                new DbContextOptionsBuilder<ServerDbContext>().UseSqlite(connectionString).Options);
            await SchemaInitializer.InitializeAsync(plainFactory);
            var coins = new SqliteCoinStore(plainFactory);
            var device = Guid.NewGuid();

            // Stand in for what the "winning" redeem would already have done in full: its marker
            // row (written by the interceptor below) AND its coin grant. Only that combination lets
            // the assertion below tell "granted once" apart from "granted twice".
            await coins.GrantAsync(device, 10);
            var competingRow = new PurchaseRedemption
            {
                PurchaseToken = Token,
                DeviceId = device,
                ProductId = TenPack,
                OrderId = "GPA.1",
                CoinsGranted = 10,
                RedeemedAt = DateTimeOffset.UtcNow,
            };
            var interceptor = new InsertCompetingPurchaseRedemptionInterceptor(connectionString, competingRow);
            var interceptingFactory = new OptionsFactory(
                new DbContextOptionsBuilder<ServerDbContext>()
                    .UseSqlite(connectionString).AddInterceptors(interceptor).Options);
            var store = new SqliteBillingStore(interceptingFactory, coins, ValidatorReturning(PurchaseVerdict.Valid));

            // Act
            var result = await store.RedeemAsync(device, TenPack, Token);

            // Assert — the catch branch answered on the same terms a sequential replay would:
            // granted, and the balance shows exactly one grant's worth of coins, not two.
            result.Outcome.Should().Be(BillingOutcome.Granted);
            (await coins.GetBalanceAsync(device)).Should().Be(10);
        }
        finally
        {
            TryDelete(dbPath);
            TryDelete(dbPath + "-wal");
            TryDelete(dbPath + "-shm");
        }
    }

    [Fact]
    public async Task RedeemAsync_WhenAnInsertLosesTheRaceToADifferentDevice_ShouldRefuseAndGrantNothing()
    {
        // Arrange — same deterministic race as above (see the comment there for why), but the
        // competing row belongs to a DIFFERENT device: the catch branch must refuse this caller
        // rather than treat someone else's win as its own.
        var dbPath = Path.Combine(Path.GetTempPath(), $"corechoice-billing-{Guid.NewGuid():N}.db");
        try
        {
            var connectionString = $"Data Source={dbPath};Default Timeout=10;Pooling=False";
            var plainFactory = new OptionsFactory(
                new DbContextOptionsBuilder<ServerDbContext>().UseSqlite(connectionString).Options);
            await SchemaInitializer.InitializeAsync(plainFactory);
            var coins = new SqliteCoinStore(plainFactory);
            var winner = Guid.NewGuid();
            var caller = Guid.NewGuid();

            await coins.GrantAsync(winner, 10);
            var competingRow = new PurchaseRedemption
            {
                PurchaseToken = Token,
                DeviceId = winner,
                ProductId = TenPack,
                OrderId = "GPA.1",
                CoinsGranted = 10,
                RedeemedAt = DateTimeOffset.UtcNow,
            };
            var interceptor = new InsertCompetingPurchaseRedemptionInterceptor(connectionString, competingRow);
            var interceptingFactory = new OptionsFactory(
                new DbContextOptionsBuilder<ServerDbContext>()
                    .UseSqlite(connectionString).AddInterceptors(interceptor).Options);
            var store = new SqliteBillingStore(interceptingFactory, coins, ValidatorReturning(PurchaseVerdict.Valid));

            // Act
            var result = await store.RedeemAsync(caller, TenPack, Token);

            // Assert
            result.Outcome.Should().Be(BillingOutcome.AlreadyRedeemedElsewhere);
            (await coins.GetBalanceAsync(caller)).Should().Be(0);
        }
        finally
        {
            TryDelete(dbPath);
            TryDelete(dbPath + "-wal");
            TryDelete(dbPath + "-shm");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup; a leftover temp file is not worth failing the test over.
        }
    }

    private sealed class OptionsFactory(DbContextOptions<ServerDbContext> options) : IDbContextFactory<ServerDbContext>
    {
        public ServerDbContext CreateDbContext() => new(options);
    }
}
