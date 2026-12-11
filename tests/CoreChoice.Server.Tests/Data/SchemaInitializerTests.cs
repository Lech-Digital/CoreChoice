using CoreChoice.Ai;
using CoreChoice.Server.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Tests.Data;

public class SchemaInitializerTests
{
    [Fact]
    public async Task InitializeAsync_OnAFreshDatabase_ShouldCreateEverySet()
    {
        // Arrange
        var factory = InMemoryDb.Create();

        // Act
        await SchemaInitializer.InitializeAsync(factory);

        // Assert
        await using var db = await factory.CreateDbContextAsync();
        (await db.Coins.CountAsync()).Should().Be(0);
        (await db.DeviceSeeds.CountAsync()).Should().Be(0);
        (await db.ProfileGrants.CountAsync()).Should().Be(0);
        (await db.UsageLogs.CountAsync()).Should().Be(0);

        // Personas and PromptTemplates are asserted as QUERYABLE, not as empty. Task 9 makes this
        // same initializer seed six personas at boot, which is a requirement — so asserting these
        // tables are empty would assert the opposite of what the system must do, and would break
        // the moment Task 9 lands.
        var queryPersonas = async () => await db.Personas.CountAsync();
        var queryTemplates = async () => await db.PromptTemplates.CountAsync();
        await queryPersonas.Should().NotThrowAsync();
        await queryTemplates.Should().NotThrowAsync();
    }

    [Fact]
    public async Task InitializeAsync_WhenRunTwice_ShouldPreserveExistingData()
    {
        // Arrange — boot runs this every start against a live database holding real coin
        // balances. "Does not throw" is far too weak a guarantee: an initializer that dropped and
        // recreated its tables would satisfy it while wiping every balance on the volume. So the
        // test writes a row, re-runs initialization, and demands the row survive.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);

        var deviceId = Guid.NewGuid();
        await using (var seed = await factory.CreateDbContextAsync())
        {
            seed.Coins.Add(new DeviceCoins
            {
                DeviceId = deviceId,
                Balance = 7,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await seed.SaveChangesAsync();
        }

        // Act
        await SchemaInitializer.InitializeAsync(factory);

        // Assert
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Coins.SingleOrDefaultAsync(x => x.DeviceId == deviceId);
        row.Should().NotBeNull();
        row!.Balance.Should().Be(7, "re-initialising must never disturb persisted balances");
    }

    [Fact]
    public async Task EnsureActiveTemplatesCarryTheDomainClauseAsync_OnTheNormalSeed_ShouldNotThrow()
    {
        // Arrange — every seeded persona's version-2 template carries {{DOMAIN}} already.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);

        // Act
        var act = async () => await SchemaInitializer.EnsureActiveTemplatesCarryTheDomainClauseAsync(factory);

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task EnsureActiveTemplatesCarryTheDomainClauseAsync_WhenAnActiveTemplateIsMissingTheClause_ShouldThrow()
    {
        // Arrange — simulates a database left on the pre-{{DOMAIN}} prompt: seeded normally, then
        // one active template is tampered to strip the clause, standing in for the version-2
        // promotion SQL never having been run against this database, or a persona inserted
        // without it.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);

        await using (var write = await factory.CreateDbContextAsync())
        {
            var template = await write.PromptTemplates.SingleAsync(t => t.PersonaId == "pure-logic" && t.IsActive);
            template.Template = template.Template.Replace(PromptAssembler.DomainPlaceholder, string.Empty);
            await write.SaveChangesAsync();
        }

        // Act
        var act = async () => await SchemaInitializer.EnsureActiveTemplatesCarryTheDomainClauseAsync(factory);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{PromptAssembler.DomainPlaceholder}*pure-logic*");
    }

    [Fact]
    public async Task InitializeAsync_OnADatabaseCarryingTheOldReceiptShape_ShouldAddRelationshipContextAndKeepInterpersonal()
    {
        // Arrange — the live database already has a FramingReceipts table, so EnsureCreated will
        // not touch it. The migration must ADD the new column beside the old one: a receipt issued
        // by the currently-deployed build still carries only Interpersonal, and must keep working.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        await using (var db = await factory.CreateDbContextAsync())
        {
            // Put FramingReceipts back the way the currently-deployed build left it: the bool, and
            // no RelationshipContext. Everything else stays, which is the real shape of the live
            // volume — EnsureCreated has long since stopped touching any of it.
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "FramingReceipts";""");
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE "FramingReceipts" (
                    "Id"            TEXT    NOT NULL CONSTRAINT "PK_FramingReceipts" PRIMARY KEY,
                    "DeviceHash"    TEXT    NOT NULL,
                    "Redeemed"      INTEGER NOT NULL,
                    "Interpersonal" INTEGER NOT NULL DEFAULT 0,
                    "IssuedAt"      INTEGER NOT NULL
                );
                """);
        }

        // Act
        await SchemaInitializer.InitializeAsync(factory);

        // Assert
        var columns = await ColumnsAsync(factory, "FramingReceipts");
        columns.Should().Contain("RelationshipContext", "the new column must be added at boot, " +
            "because EnsureCreated never alters a table that already exists");
        columns.Should().Contain("Interpersonal", "the old column is added to, never replaced");
    }

    [Fact]
    public async Task InitializeAsync_WhenRunTwice_ShouldNotAddTheReceiptContextColumnTwice()
    {
        // Arrange — boot runs this on every start; SQLite has no ADD COLUMN IF NOT EXISTS, so a
        // second run that re-issued the ALTER would throw and take the whole server down with it.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);

        // Act
        var act = async () => await SchemaInitializer.InitializeAsync(factory);

        // Assert
        await act.Should().NotThrowAsync();
        (await ColumnsAsync(factory, "FramingReceipts")).Should().ContainSingle(c => c == "RelationshipContext");
    }

    [Fact]
    public async Task InitializeAsync_OnADatabaseThatPredatesPurchaseRedemptions_ShouldCreateTheTable()
    {
        // Arrange — the live database does not yet have PurchaseRedemptions because it predates
        // this task. EnsureCreated will not create it (EnsureCreated does nothing to a database
        // that already exists), so only the explicit CREATE TABLE IF NOT EXISTS statement can. Drop
        // the table that was created by EnsureCreated on a fresh database to simulate the live
        // volume's state just before this deployment.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "PurchaseRedemptions";""");
        }

        // Act
        await SchemaInitializer.InitializeAsync(factory);

        // Assert
        var columns = await ColumnsAsync(factory, "PurchaseRedemptions");
        columns.Should().Contain("PurchaseToken", "EnsureCreated never creates a table in a " +
            "database that already exists, so only the explicit statement can");
        columns.Should().Contain("DeviceId");
        columns.Should().Contain("ProductId");
        columns.Should().Contain("OrderId");
        columns.Should().Contain("CoinsGranted");
        columns.Should().Contain("RedeemedAt");
    }

    [Fact]
    public async Task InitializeAsync_OnATableCreatedByTheRawStatement_ShouldRejectASecondRowWithTheSamePurchaseToken()
    {
        // Arrange — the purchase token is the primary key and IS the once-only redemption
        // guarantee. A second insert for the same token must fail at the database. Simulate the
        // live database state just before this deployment, then run initialization to create the
        // table via raw SQL, and attempt to violate the constraint.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "PurchaseRedemptions";""");
        }

        await SchemaInitializer.InitializeAsync(factory);

        // Insert the first row via the EF model
        var token = "test_token_12345";
        var deviceId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.PurchaseRedemptions.Add(new PurchaseRedemption
            {
                PurchaseToken = token,
                DeviceId = deviceId,
                ProductId = "test_product",
                OrderId = "test_order",
                CoinsGranted = 100,
                RedeemedAt = now,
            });
            await db.SaveChangesAsync();
        }

        // Act — attempt to insert a second row with the same token but different device
        var act = async () =>
        {
            await using var db = await factory.CreateDbContextAsync();
            var differentDevice = Guid.NewGuid();
            db.PurchaseRedemptions.Add(new PurchaseRedemption
            {
                PurchaseToken = token,
                DeviceId = differentDevice,
                ProductId = "test_product",
                OrderId = "test_order",
                CoinsGranted = 100,
                RedeemedAt = now,
            });
            await db.SaveChangesAsync();
        };

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task InitializeAsync_OnADatabaseThatPredatesRevisionTokens_ShouldCreateTheTable()
    {
        // Arrange — the live database does not yet have RevisionTokens because it predates this
        // task. EnsureCreated will not create it (EnsureCreated does nothing to a database that
        // already exists), so only the explicit CREATE TABLE IF NOT EXISTS statement can. Drop the
        // table that was created by EnsureCreated on a fresh database to simulate the live volume's
        // state just before this deployment.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "RevisionTokens";""");
        }

        // Act
        await SchemaInitializer.InitializeAsync(factory);

        // Assert
        var columns = await ColumnsAsync(factory, "RevisionTokens");
        columns.Should().Contain("Token", "EnsureCreated never creates a table in a database " +
            "that already exists, so only the explicit statement can");
        columns.Should().Contain("DeviceId");
        columns.Should().Contain("Consumed");
        columns.Should().Contain("IssuedAt");
    }

    [Fact]
    public async Task InitializeAsync_OnATableCreatedByTheRawStatement_ShouldRejectASecondRowWithTheSameToken()
    {
        // Arrange — the token is the primary key and IS the once-only revision guarantee. A second
        // insert for the same token must fail at the database. Simulate the live database state
        // just before this deployment, then run initialization to create the table via raw SQL, and
        // attempt to violate the constraint.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "RevisionTokens";""");
        }

        await SchemaInitializer.InitializeAsync(factory);

        var token = Guid.NewGuid();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.RevisionTokens.Add(new RevisionToken
            {
                Token = token,
                DeviceId = Guid.NewGuid(),
                Consumed = false,
                IssuedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // Act
        var act = async () =>
        {
            await using var db = await factory.CreateDbContextAsync();
            db.RevisionTokens.Add(new RevisionToken
            {
                Token = token,
                DeviceId = Guid.NewGuid(),
                Consumed = false,
                IssuedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        };

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task InitializeAsync_OnADatabaseThatPredatesPersonaTranslations_ShouldCreateAndSeedThem()
    {
        // Arrange — the live database already holds personas, so SeedAsync's empty-table check
        // skips it; the translations must still arrive on the deploy that introduces them.
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "PersonaTranslations";""");
        }

        // Act
        await SchemaInitializer.InitializeAsync(factory);

        // Assert
        await using var check = await factory.CreateDbContextAsync();
        var polish = await check.PersonaTranslations.Where(t => t.Language == "pl").ToListAsync();
        polish.Select(t => t.PersonaId).Should().BeEquivalentTo(
            await check.Personas.Select(p => p.Id).ToListAsync());
    }

    [Fact]
    public async Task InitializeAsync_WhenRunTwice_ShouldKeepAHandEditedTranslation()
    {
        // Arrange
        var factory = InMemoryDb.Create();
        await SchemaInitializer.InitializeAsync(factory);
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync(
                """UPDATE "PersonaTranslations" SET "DisplayName" = 'Zmienione' WHERE "PersonaId" = 'gut-check';""");
        }

        // Act
        await SchemaInitializer.InitializeAsync(factory);

        // Assert
        await using var check = await factory.CreateDbContextAsync();
        (await check.PersonaTranslations.CountAsync()).Should().Be(6);
        (await check.PersonaTranslations.SingleAsync(t => t.PersonaId == "gut-check")).DisplayName
            .Should().Be("Zmienione");
    }

    private static async Task<IReadOnlyList<string>> ColumnsAsync(
        IDbContextFactory<ServerDbContext> factory, string table)
    {
        await using var db = await factory.CreateDbContextAsync();
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names;
    }
}
