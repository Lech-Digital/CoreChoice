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

    private sealed class OptionsFactory(DbContextOptions<ServerDbContext> options) : IDbContextFactory<ServerDbContext>
    {
        public ServerDbContext CreateDbContext() => new(options);
    }
}
