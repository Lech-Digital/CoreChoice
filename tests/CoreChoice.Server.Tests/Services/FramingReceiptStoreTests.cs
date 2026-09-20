using CoreChoice.Domain;
using CoreChoice.Server.Data;
using CoreChoice.Server.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Tests.Services;

public class FramingReceiptStoreTests
{
    private static async Task<(IFramingReceiptStore Store, IDbContextFactory<ServerDbContext> Factory)> BuildAsync(
        params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        var factory = InMemoryDb.Create(interceptors);
        await SchemaInitializer.InitializeAsync(factory);
        return (new SqliteFramingReceiptStore(factory, new ClientIpHasher("test-salt")), factory);
    }

    [Fact]
    public async Task TryRedeemAsync_WithAFreshReceipt_ShouldSucceedOnce()
    {
        // Arrange
        var (store, _) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.None);

        // Act
        var first = await store.TryRedeemAsync(id, device);
        var second = await store.TryRedeemAsync(id, device);

        // Assert
        first.Redeemed.Should().BeTrue();
        second.Redeemed.Should().BeFalse();
    }

    [Fact]
    public async Task TryRedeemAsync_FromAnotherDevice_ShouldBeRefused()
    {
        // Arrange
        var (store, _) = await BuildAsync();
        var id = await store.IssueAsync(Guid.NewGuid(), RelationshipContext.None);

        // Act
        var redemption = await store.TryRedeemAsync(id, Guid.NewGuid());

        // Assert
        redemption.Redeemed.Should().BeFalse();
    }

    [Fact]
    public async Task TryRedeemAsync_WithAnUnknownId_ShouldBeRefused()
    {
        // Arrange
        var (store, _) = await BuildAsync();

        // Act
        var redemption = await store.TryRedeemAsync(Guid.NewGuid(), Guid.NewGuid());

        // Assert
        redemption.Redeemed.Should().BeFalse();
    }

    [Fact]
    public async Task TryRedeemAsync_WhenIssuedWithDeepEntanglement_ShouldReturnDeepEntanglement()
    {
        // Arrange — the framing advisor's classification travels with the receipt so the analysis
        // endpoint can re-derive the confidence clamp instead of trusting the model's report alone.
        var (store, _) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.DeepEntanglement);

        // Act
        var redemption = await store.TryRedeemAsync(id, device);

        // Assert
        redemption.Redeemed.Should().BeTrue();
        redemption.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
    }

    [Fact]
    public async Task TryRedeemAsync_WhenIssuedWithNone_ShouldReturnNone()
    {
        // Arrange
        var (store, _) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.None);

        // Act
        var redemption = await store.TryRedeemAsync(id, device);

        // Assert
        redemption.Redeemed.Should().BeTrue();
        redemption.RelationshipContext.Should().Be(RelationshipContext.None);
    }

    [Fact]
    public async Task TryRedeemAsync_WithAnAlreadyCancelledToken_ShouldStillReturnTheClassificationAndNotLeaveTheReceiptUnreported()
    {
        // Arrange — the money bug: the follow-up read of Interpersonal used to run on the
        // request's own token, which sits between the redemption committing and
        // DecisionEndpoint.Generate's try block. A caller disconnect there used to throw
        // OperationCanceledException out of TryRedeemAsync entirely, after the atomic UPDATE had
        // already spent the receipt — leaving it redeemed with nobody ever finding out, so no
        // compensating action could ever run for it. The fix moves that follow-up read onto
        // CancellationToken.None; the atomic UPDATE itself still honours the caller's token.
        //
        // A token that starts out cancelled would abort the atomic UPDATE itself (EF Core checks
        // it before that command even runs) and would prove nothing about the follow-up read. The
        // interceptor instead cancels the token the instant the UPDATE command finishes — the
        // same "disconnect lands right after the spend commits" window the real bug lived in.
        using var cts = new CancellationTokenSource();
        var (store, factory) = await BuildAsync(
            new CancelAfterNonQueryInterceptor("UPDATE \"FramingReceipts\"", cts));
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.DeepEntanglement);

        // Act
        var redemption = await store.TryRedeemAsync(id, device, cts.Token);

        // Assert
        redemption.Redeemed.Should().BeTrue(
            "the atomic UPDATE already committed before the cancelled follow-up read runs");
        redemption.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement,
            "the follow-up read must still complete and report the classification despite the " +
            "caller's own cancelled token");
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.FramingReceipts.SingleAsync(r => r.Id == id);
        row.Redeemed.Should().BeTrue(
            "the receipt must not be left spent-but-unreported: it was actually redeemed and the " +
            "caller was told so");
    }

    [Fact]
    public async Task IssueAsync_ShouldNeverPersistTheDeviceIdItself()
    {
        // Arrange — the receipt is a Guid, a hashed device and two flags. Nothing about the
        // decision text; this test pins that the raw device id never lands in the row either.
        // Asserting equality with the hasher's actual output (rather than just NotBe the raw id)
        // is what rules out a reversible encoding like ToString("N") sneaking past this test.
        var (store, factory) = await BuildAsync();
        var device = Guid.NewGuid();
        var hasher = new ClientIpHasher("test-salt");

        // Act
        var id = await store.IssueAsync(device, RelationshipContext.None);

        // Assert
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.FramingReceipts.SingleAsync(r => r.Id == id);
        row.DeviceHash.Should().Be(hasher.HashDevice(device));
    }

    [Fact]
    public async Task RestoreAsync_ThenRedeemAgain_ShouldSucceed()
    {
        // Arrange — the compensating action for a prepaid analysis that failed after redemption:
        // the receipt must come back to life so the retry is still free.
        var (store, _) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.None);
        await store.TryRedeemAsync(id, device);

        // Act
        await store.RestoreAsync(id, device);
        var redeemedAgain = await store.TryRedeemAsync(id, device);

        // Assert
        redeemedAgain.Redeemed.Should().BeTrue();
    }

    [Fact]
    public async Task RestoreAsync_ForAnotherDevice_ShouldDoNothing()
    {
        // Arrange — restoring must be scoped to the device that owns the receipt, exactly like
        // redemption is; otherwise anyone who learns a framingId could resurrect someone else's
        // spent receipt.
        var (store, _) = await BuildAsync();
        var owner = Guid.NewGuid();
        var id = await store.IssueAsync(owner, RelationshipContext.None);
        await store.TryRedeemAsync(id, owner);

        // Act
        await store.RestoreAsync(id, Guid.NewGuid());
        var redeemedByOwner = await store.TryRedeemAsync(id, owner);

        // Assert
        redeemedByOwner.Redeemed.Should().BeFalse("the receipt must still be considered redeemed by its owner");
    }
    // ---- Reading a receipt written by the previously-deployed build ---------------------------

    /// <summary>
    /// Leaves a receipt in exactly the state the previously-deployed build wrote: the Interpersonal
    /// bool set, and the RelationshipContext column still at the empty-string default the additive
    /// migration gives every pre-existing row. The EF model has no way left to express "context
    /// never written", so it is blanked after the fact.
    /// </summary>
    private static async Task MakeLegacyAsync(IDbContextFactory<ServerDbContext> factory, Guid id)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.FramingReceipts.Where(r => r.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.RelationshipContext, string.Empty));
    }

    [Fact]
    public async Task TryRedeemAsync_OnALegacyRowWithInterpersonalTrue_ShouldReadAsDeepEntanglement()
    {
        // Arrange — a receipt issued before this deploy carries only the old bool. The cautious
        // reading of what that bool used to mean is deep_entanglement, so the ceiling it earned
        // survives the migration rather than silently evaporating.
        var (store, factory) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.DeepEntanglement);
        await MakeLegacyAsync(factory, id);

        // Act
        var redemption = await store.TryRedeemAsync(id, device);

        // Assert
        redemption.Redeemed.Should().BeTrue("a receipt issued before this deploy must keep working");
        redemption.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
    }

    [Fact]
    public async Task TryRedeemAsync_OnALegacyRowWithInterpersonalFalse_ShouldReadAsNone()
    {
        // Arrange — the old bool is a complete classification for a legacy row, not an unknown:
        // false meant "not interpersonal", and reading it as anything graver would clamp every
        // pre-deploy receipt for no reason.
        var (store, factory) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.None);
        await MakeLegacyAsync(factory, id);

        // Act
        var redemption = await store.TryRedeemAsync(id, device);

        // Assert
        redemption.Redeemed.Should().BeTrue();
        redemption.RelationshipContext.Should().Be(RelationshipContext.None);
    }

    [Fact]
    public async Task TryRedeemAsync_OnAnUnrecognisedStoredContext_ShouldReadAsDeepEntanglement()
    {
        // Arrange — a value this build does not know (a future rename, a corrupted row) must not
        // switch the guardrail off. Distinct from the empty legacy default above, which IS known.
        var (store, factory) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device, RelationshipContext.None);
        await using (var write = await factory.CreateDbContextAsync())
        {
            await write.FramingReceipts.Where(r => r.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.RelationshipContext, "gibberish"));
        }

        // Act
        var redemption = await store.TryRedeemAsync(id, device);

        // Assert
        redemption.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
    }

    [Fact]
    public async Task IssueAsync_WithDeepEntanglement_ShouldKeepTheLegacyBoolInStep()
    {
        // Arrange — the old column is added to, never replaced, so a rollback to the previously
        // deployed build still reads a receipt this build wrote.
        var (store, factory) = await BuildAsync();
        var device = Guid.NewGuid();

        // Act
        var id = await store.IssueAsync(device, RelationshipContext.DeepEntanglement);

        // Assert
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.FramingReceipts.SingleAsync(r => r.Id == id);
        row.Interpersonal.Should().BeTrue();
        row.RelationshipContext.Should().Be("deep_entanglement");
    }
}
