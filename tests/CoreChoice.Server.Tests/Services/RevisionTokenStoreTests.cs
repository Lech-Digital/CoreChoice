using CoreChoice.Server.Services;
using FluentAssertions;

namespace CoreChoice.Server.Tests.Services;

public sealed class RevisionTokenStoreTests
{
    [Fact]
    public async Task TryConsumeAsync_WithAFreshToken_ShouldSucceedExactlyOnce()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteRevisionTokenStore(db.Factory);
        var device = Guid.NewGuid();
        var token = await store.IssueAsync(device);

        // Act
        var first = await store.TryConsumeAsync(token, device);
        var second = await store.TryConsumeAsync(token, device);

        // Assert — the free revision is free exactly once.
        first.Should().BeTrue();
        second.Should().BeFalse();
    }

    [Fact]
    public async Task TryConsumeAsync_FromADifferentDevice_ShouldRefuse()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteRevisionTokenStore(db.Factory);
        var token = await store.IssueAsync(Guid.NewGuid());

        // Act
        var consumed = await store.TryConsumeAsync(token, Guid.NewGuid());

        // Assert
        consumed.Should().BeFalse();
    }

    [Fact]
    public async Task TryConsumeAsync_WithAnUnknownToken_ShouldRefuse()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteRevisionTokenStore(db.Factory);

        // Act
        var consumed = await store.TryConsumeAsync(Guid.NewGuid(), Guid.NewGuid());

        // Assert
        consumed.Should().BeFalse();
    }

    [Fact]
    public async Task IssueAsync_CalledTwiceForTheSameDevice_ShouldReturnTwoDistinctTokens()
    {
        // Arrange — a device can accumulate more than one outstanding revision token (one per
        // analysis it has received); each must be independently redeemable.
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteRevisionTokenStore(db.Factory);
        var device = Guid.NewGuid();

        // Act
        var first = await store.IssueAsync(device);
        var second = await store.IssueAsync(device);

        // Assert
        first.Should().NotBe(second);
        (await store.TryConsumeAsync(first, device)).Should().BeTrue();
        (await store.TryConsumeAsync(second, device)).Should().BeTrue();
    }
}
