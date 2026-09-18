using CoreChoice.Application;
using CoreChoice.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.App.Tests.Data;

public class FramingStoreTests
{
    [Fact]
    public async Task SaveAsync_ThenListUnredeemed_ShouldReturnItWithEveryOption()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteFramingStore(db.Factory);
        var id = Guid.NewGuid();

        // Act
        await store.SaveAsync(new SavedFraming(id, "Things have been bad",
            ["Leave now", "Stay", "Say it first"], true, "How long?", DateTimeOffset.UtcNow));
        var unredeemed = await store.ListUnredeemedAsync();

        // Assert
        unredeemed.Should().ContainSingle();
        unredeemed[0].Options.Should().Equal("Leave now", "Stay", "Say it first");
        unredeemed[0].Description.Should().Be("Things have been bad");
    }

    [Fact]
    public async Task MarkRedeemedAsync_ShouldRemoveItFromUnredeemed()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteFramingStore(db.Factory);
        var id = Guid.NewGuid();
        await store.SaveAsync(new SavedFraming(id, "d", ["a", "b"], false, null, DateTimeOffset.UtcNow));

        // Act
        await store.MarkRedeemedAsync(id);

        // Assert
        (await store.ListUnredeemedAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ListUnredeemedAsync_ShouldReturnMostRecentFirst()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteFramingStore(db.Factory);
        var older = DateTimeOffset.UtcNow.AddHours(-2);
        await store.SaveAsync(new SavedFraming(Guid.NewGuid(), "older", ["a", "b"], false, null, older));
        await store.SaveAsync(new SavedFraming(Guid.NewGuid(), "newer", ["a", "b"], false, null, DateTimeOffset.UtcNow));

        // Act
        var list = await store.ListUnredeemedAsync();

        // Assert
        list.Select(f => f.Description).Should().Equal("newer", "older");
    }

    [Fact]
    public async Task Framings_AfterEverythingIsTornDownAndRebuilt_ShouldStillBeThere()
    {
        // Arrange — the shape DecisionHistoryTests already uses to prove real persistence.
        var id = Guid.NewGuid();
        await using var db = await TestDb.CreateAsync();
        await new SqliteFramingStore(db.Factory).SaveAsync(
            new SavedFraming(id, "d", ["a", "b"], false, null, DateTimeOffset.UtcNow));

        // Act
        var reopened = await new SqliteFramingStore(db.Factory).ListUnredeemedAsync();

        // Assert
        reopened.Should().ContainSingle(f => f.FramingId == id);
    }

    [Fact]
    public async Task DeleteAsync_ShouldRemoveOnlyThatEntry()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteFramingStore(db.Factory);
        var keep = Guid.NewGuid();
        var drop = Guid.NewGuid();
        await store.SaveAsync(new SavedFraming(keep, "keep", ["a", "b"], false, null, DateTimeOffset.UtcNow));
        await store.SaveAsync(new SavedFraming(drop, "drop", ["a", "b"], false, null, DateTimeOffset.UtcNow));

        // Act
        await store.DeleteAsync(drop);

        // Assert
        var all = await store.ListUnredeemedAsync();
        all.Should().ContainSingle(f => f.FramingId == keep);
    }

    [Fact]
    public async Task Initialize_OnADatabaseThatPredatesFraming_ShouldAddTheFramingsTableRatherThanCrash()
    {
        // Arrange — a database that already exists (built before Framings existed, standing in
        // for a device upgrading in place) with only the old Decisions table. EnsureCreated does
        // nothing here because the database already has a table; this is the exact trap
        // LocalSchemaInitializer's CreateTableIfMissing step exists to avoid.
        var conn = new SqliteConnection("Filename=:memory:");
        conn.Open();
        using (var legacy = conn.CreateCommand())
        {
            legacy.CommandText = """
                CREATE TABLE "Decisions" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_Decisions" PRIMARY KEY AUTOINCREMENT,
                    "DilemmaOptionsJson" TEXT NOT NULL,
                    "Context" TEXT NULL,
                    "PersonaId" TEXT NOT NULL,
                    "Weight" INTEGER NOT NULL,
                    "Recommendation" TEXT NOT NULL,
                    "Confidence" INTEGER NOT NULL,
                    "ReasoningJson" TEXT NOT NULL,
                    "OptionsJson" TEXT NOT NULL,
                    "PersonalityNote" TEXT NOT NULL,
                    "IsPersonalized" INTEGER NOT NULL,
                    "LimitsNote" TEXT NOT NULL,
                    "Interpersonal" INTEGER NOT NULL,
                    "AskedAt" INTEGER NOT NULL
                );
                """;
            legacy.ExecuteNonQuery();
        }

        var options = new DbContextOptionsBuilder<LocalDbContext>().UseSqlite(conn).Options;
        using (var db = new LocalDbContext(options))
            LocalSchemaInitializer.Initialize(db);

        IDbContextFactory<LocalDbContext> factory = new SingleUseFactory(options);
        var store = new SqliteFramingStore(factory);
        var id = Guid.NewGuid();

        // Act
        await store.SaveAsync(new SavedFraming(id, "d", ["a", "b"], false, null, DateTimeOffset.UtcNow));
        var all = await store.ListUnredeemedAsync();

        // Assert
        all.Should().ContainSingle(f => f.FramingId == id);
        conn.Dispose();
    }

    private sealed class SingleUseFactory(DbContextOptions<LocalDbContext> options) : IDbContextFactory<LocalDbContext>
    {
        public LocalDbContext CreateDbContext() => new(options);
    }
}
