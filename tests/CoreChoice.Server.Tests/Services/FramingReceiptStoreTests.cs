using CoreChoice.Server.Data;
using CoreChoice.Server.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Tests.Services;

public class FramingReceiptStoreTests
{
    private static async Task<(IFramingReceiptStore Store, IDbContextFactory<ServerDbContext> Factory)> BuildAsync()
    {
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        return (new SqliteFramingReceiptStore(factory, new ClientIpHasher("test-salt")), factory);
    }

    [Fact]
    public async Task TryRedeemAsync_WithAFreshReceipt_ShouldSucceedOnce()
    {
        // Arrange
        var (store, _) = await BuildAsync();
        var device = Guid.NewGuid();
        var id = await store.IssueAsync(device);

        // Act
        var first = await store.TryRedeemAsync(id, device);
        var second = await store.TryRedeemAsync(id, device);

        // Assert
        first.Should().BeTrue();
        second.Should().BeFalse();
    }

    [Fact]
    public async Task TryRedeemAsync_FromAnotherDevice_ShouldBeRefused()
    {
        // Arrange
        var (store, _) = await BuildAsync();
        var id = await store.IssueAsync(Guid.NewGuid());

        // Act
        var redeemed = await store.TryRedeemAsync(id, Guid.NewGuid());

        // Assert
        redeemed.Should().BeFalse();
    }

    [Fact]
    public async Task TryRedeemAsync_WithAnUnknownId_ShouldBeRefused()
    {
        // Arrange
        var (store, _) = await BuildAsync();

        // Act
        var redeemed = await store.TryRedeemAsync(Guid.NewGuid(), Guid.NewGuid());

        // Assert
        redeemed.Should().BeFalse();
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
        var id = await store.IssueAsync(device);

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
        var id = await store.IssueAsync(device);
        await store.TryRedeemAsync(id, device);

        // Act
        await store.RestoreAsync(id, device);
        var redeemedAgain = await store.TryRedeemAsync(id, device);

        // Assert
        redeemedAgain.Should().BeTrue();
    }

    [Fact]
    public async Task RestoreAsync_ForAnotherDevice_ShouldDoNothing()
    {
        // Arrange — restoring must be scoped to the device that owns the receipt, exactly like
        // redemption is; otherwise anyone who learns a framingId could resurrect someone else's
        // spent receipt.
        var (store, _) = await BuildAsync();
        var owner = Guid.NewGuid();
        var id = await store.IssueAsync(owner);
        await store.TryRedeemAsync(id, owner);

        // Act
        await store.RestoreAsync(id, Guid.NewGuid());
        var redeemedByOwner = await store.TryRedeemAsync(id, owner);

        // Assert
        redeemedByOwner.Should().BeFalse("the receipt must still be considered redeemed by its owner");
    }
}
