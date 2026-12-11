using System.Data;
using CoreChoice.Ai;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Data;

/// <summary>
/// Brings the database to the current shape, once, at boot.
///
/// Not EF migrations: this database holds real coin balances on a volume, and retrofitting a
/// migration history onto an unversioned production file is a worse risk than an explicit,
/// idempotent, additive script. EnsureCreated builds a fresh database; every change made AFTER the
/// first deploy must be added below as an explicit statement, because EnsureCreated will not alter
/// a table that already exists.
/// </summary>
internal static class SchemaInitializer
{
    public static async Task InitializeAsync(
        IDbContextFactory<ServerDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        // Creates every table for a brand-new database; a no-op where tables already exist.
        await db.Database.EnsureCreatedAsync(ct);

        // --- Post-first-deploy changes go below this line, each idempotent. ---

        // Promo codes, added after the first deploy. EnsureCreated above does nothing for a
        // database that already exists, so without these statements the live server starts
        // cleanly and then throws "no such table: PromoCodes" the first time anyone redeems —
        // which is exactly what happened on the deploy that introduced them.
        //
        // Column types match what the EF model produces: dates are UTC ticks (INTEGER), because
        // the SQLite provider cannot translate DateTimeOffset comparisons. The composite primary
        // key on PromoRedemptions IS the once-per-device rule — two concurrent redeems of one code
        // by one device collide here rather than both granting.
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PromoCodes" (
                "Code"      TEXT    NOT NULL CONSTRAINT "PK_PromoCodes" PRIMARY KEY,
                "Coins"     INTEGER NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "ExpiresAt" INTEGER NULL,
                "Revoked"   INTEGER NOT NULL
            );
            """, ct);

        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PromoRedemptions" (
                "Code"         TEXT NOT NULL,
                "DeviceId"     TEXT NOT NULL,
                "CoinsGranted" INTEGER NOT NULL,
                "RedeemedAt"   INTEGER NOT NULL,
                CONSTRAINT "PK_PromoRedemptions" PRIMARY KEY ("Code", "DeviceId")
            );
            """, ct);

        // Framing receipts, added after the first deploy. Same reasoning as the promo tables
        // above: EnsureCreated does nothing for a database that already exists, so a live server
        // upgraded without this statement would start cleanly and then throw "no such table:
        // FramingReceipts" the first time anyone framed a dilemma.
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "FramingReceipts" (
                "Id"         TEXT    NOT NULL CONSTRAINT "PK_FramingReceipts" PRIMARY KEY,
                "DeviceHash" TEXT    NOT NULL,
                "Redeemed"   INTEGER NOT NULL,
                "IssuedAt"   INTEGER NOT NULL
            );
            """, ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE INDEX IF NOT EXISTS "IX_FramingReceipts_DeviceHash" ON "FramingReceipts" ("DeviceHash");
            """, ct);

        // FramingReceipt gained Interpersonal after FramingReceipts already shipped: the analysis
        // endpoint re-derives whether the confidence ceiling applies from the framing advisor's own
        // classification instead of trusting the model's self-report alone, and that classification
        // has to live somewhere durable between the two calls. SQLite has no "ADD COLUMN IF NOT
        // EXISTS", so this checks pragma_table_info first, same as the app's LocalSchemaInitializer.
        await AddColumnIfMissingAsync(db, "FramingReceipts", "Interpersonal", "INTEGER NOT NULL DEFAULT 0", ct);

        // FramingReceipts.Interpersonal (INTEGER 0/1) is superseded by RelationshipContext (TEXT).
        // Added, never replaced: rows written by the previous build still carry Interpersonal, and
        // a receipt issued before this deploy must keep working. A legacy row with Interpersonal = 1
        // and no RelationshipContext reads as deep_entanglement — the cautious reading of what that
        // bool used to mean. The default is the empty string rather than "none" precisely so that
        // "never written" stays distinguishable from "classified as none"; see
        // SqliteFramingReceiptStore.TryRedeemAsync, which is the only place that distinction is made.
        await AddColumnIfMissingAsync(db, "FramingReceipts", "RelationshipContext", "TEXT NOT NULL DEFAULT ''", ct);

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

        // Revision tokens, added after the first deploy. Same reasoning as the promo, framing and
        // purchase tables above: EnsureCreated does nothing for a database that already exists, so a
        // live server upgraded without this statement would start cleanly and then throw "no such
        // table: RevisionTokens" the first time anyone asked for their free revision.
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "RevisionTokens" (
                "Token"    TEXT    NOT NULL CONSTRAINT "PK_RevisionTokens" PRIMARY KEY,
                "DeviceId" TEXT    NOT NULL,
                "Consumed" INTEGER NOT NULL,
                "IssuedAt" INTEGER NOT NULL
            );
            """, ct);

        // Persona names and descriptions in languages other than English, added for 1.5.0. Same
        // reasoning as every table above: EnsureCreated does nothing for a database that already
        // exists. The composite key is what makes the seed below safe to run on every boot.
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PersonaTranslations" (
                "PersonaId"   TEXT NOT NULL,
                "Language"    TEXT NOT NULL,
                "DisplayName" TEXT NOT NULL,
                "Description" TEXT NOT NULL,
                CONSTRAINT "PK_PersonaTranslations" PRIMARY KEY ("PersonaId", "Language")
            );
            """, ct);

        // Content the application cannot run without. Idempotent: does nothing when rows exist.
        await ContentSeed.SeedAsync(factory, ct);
        await ContentSeed.SeedTranslationsAsync(factory, ct);
    }

    /// <summary>
    /// Fails loudly if any ACTIVE prompt template does not carry <see cref="PromptAssembler.DomainPlaceholder"/>
    /// — the placeholder the interpersonal clause and its confidence ceiling are substituted into.
    /// Same spirit as Program.cs's Security:IpHashSalt guard: an active template stuck on prompt
    /// version 1 (predating this placeholder) — because the version-2 promotion SQL from DEPLOY.md
    /// was never run against this database, or a persona was added by "two inserts and no
    /// redeploy" — would serve every interpersonal decision with no clause and no confidence
    /// ceiling, and nothing about the response would look wrong. Called once at boot, after
    /// <see cref="InitializeAsync"/> has brought the schema and seed content up to date, rather
    /// than folded into it, so it also covers a template a hand-run migration inserted afterwards.
    /// </summary>
    public static async Task EnsureActiveTemplatesCarryTheDomainClauseAsync(
        IDbContextFactory<ServerDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var offenders = await db.PromptTemplates.AsNoTracking()
            .Where(t => t.IsActive && !t.Template.Contains(PromptAssembler.DomainPlaceholder))
            .Select(t => new { t.PersonaId, t.Version })
            .ToListAsync(ct);

        if (offenders.Count == 0) return;

        var names = string.Join(", ", offenders.Select(o => $"{o.PersonaId} v{o.Version}"));
        throw new InvalidOperationException(
            $"Active prompt template(s) missing {PromptAssembler.DomainPlaceholder}: {names}. An " +
            "active template without it serves every interpersonal decision with no clause and no " +
            "confidence ceiling. Run the version-2 promotion SQL from DEPLOY.md — or fix the seed " +
            "— before starting.");
    }

    /// <summary>
    /// Adds a column to an existing table only if it is not already there. Mirrors the app's
    /// LocalSchemaInitializer.AddColumnIfMissing: SQLite has no "ADD COLUMN IF NOT EXISTS", so the
    /// existence check has to run first, as its own statement.
    /// </summary>
    private static async Task AddColumnIfMissingAsync(
        ServerDbContext db, string table, string column, string definition, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed) await connection.OpenAsync(ct);
        try
        {
            await using var check = connection.CreateCommand();
            check.CommandText = $"""SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = @column""";
            var parameter = check.CreateParameter();
            parameter.ParameterName = "@column";
            parameter.Value = column;
            check.Parameters.Add(parameter);

            var exists = Convert.ToInt64(await check.ExecuteScalarAsync(ct)) > 0;
            if (exists) return;

            // Raw ADO.NET, not db.Database.ExecuteSqlRawAsync: a column name cannot be a bind
            // parameter, so this string is necessarily built by interpolation — but table and
            // column are always internal literals from this method's own call sites, never
            // external input, and issuing it through the connection directly (matching the app's
            // LocalSchemaInitializer) sidesteps EF's injection analyzer instead of suppressing it.
            await using var alter = connection.CreateCommand();
            alter.CommandText = $"""ALTER TABLE "{table}" ADD COLUMN "{column}" {definition}""";
            await alter.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            if (wasClosed) await connection.CloseAsync();
        }
    }
}
