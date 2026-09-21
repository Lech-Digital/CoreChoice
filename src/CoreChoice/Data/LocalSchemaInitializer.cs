using System.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Data;

/// <summary>
/// Brings an on-device database up to the current shape, once, at boot. Same reasoning as
/// CoreChoice.Server's SchemaInitializer: EnsureCreated builds every table for a brand-new
/// database from the current model in one shot, but does nothing for a database that already
/// exists. A device that installed CoreChoice before a dilemma could hold three options already
/// has a Decisions table with the old OptionA/OptionB/OptionAJson/OptionBJson columns and none of
/// the four added below — without this, that device's very first save or list after this update
/// throws "no such column: OptionsJson" against a table EnsureCreated silently declined to touch.
/// </summary>
internal static class LocalSchemaInitializer
{
    public static void Initialize(LocalDbContext db)
    {
        // Creates every table for a brand-new database, using the current model; a no-op where
        // the table already exists.
        db.Database.EnsureCreated();

        // --- Post-first-deploy changes go below this line, each idempotent. ---

        // Options became a list of two or three, replacing the fixed OptionA/OptionB pair. A
        // database that already has the Decisions table keeps its old columns (read as a fallback
        // by SqliteDecisionHistory — never dropped, so old history keeps reading) and gains these
        // four, defaulted so every row already on disk reads back as "no options saved here yet"
        // rather than failing outright.
        AddColumnIfMissing(db, "OptionsJson", "TEXT NOT NULL DEFAULT '[]'");
        AddColumnIfMissing(db, "DilemmaOptionsJson", "TEXT NOT NULL DEFAULT '[]'");
        AddColumnIfMissing(db, "LimitsNote", "TEXT NOT NULL DEFAULT ''");
        AddColumnIfMissing(db, "Interpersonal", "INTEGER NOT NULL DEFAULT 0");

        // Decisions.Interpersonal (INTEGER 0/1) is superseded by RelationshipContext (TEXT), which
        // can tell a colleague from a marriage where the bool could not. Added, never replaced:
        // every decision already on this device was written with only the bool, and a row with
        // Interpersonal = 1 and no RelationshipContext reads as deep_entanglement — the cautious
        // reading of what that bool used to mean. The empty-string default is what makes "never
        // written" distinguishable from "classified as none".
        AddColumnIfMissing(db, "RelationshipContext", "TEXT NOT NULL DEFAULT ''");

        // A free revision replaces a row's answer in place rather than adding a second — see
        // IDecisionHistory.ReviseAsync's own doc. A database that already has the Decisions table
        // gains this column, defaulted to 0/false so every row already on disk reads back as
        // "never revised", which is exactly what was true of it before this column existed.
        AddColumnIfMissing(db, "Revised", "INTEGER NOT NULL DEFAULT 0");

        // The Framings table is new, not a column on an existing table: EnsureCreated above will
        // create it for a brand-new database from the current model, but does nothing for a
        // database that already exists (it already found a Decisions table and considers the
        // schema "done"). Without this, a device that installed CoreChoice before framing existed
        // would throw "no such table: Framings" the first time it tried to save one.
        CreateTableIfMissing(db, "Framings", """
            CREATE TABLE "Framings" (
                "FramingId" TEXT NOT NULL CONSTRAINT "PK_Framings" PRIMARY KEY,
                "Description" TEXT NOT NULL,
                "OptionsJson" TEXT NOT NULL,
                "Interpersonal" INTEGER NOT NULL,
                "ContextPrompt" TEXT NULL,
                "Redeemed" INTEGER NOT NULL,
                "SavedAt" INTEGER NOT NULL
            );
            """);
    }

    private static void CreateTableIfMissing(LocalDbContext db, string table, string createTableSql)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed) connection.Open();
        try
        {
            using var check = connection.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @table";
            var parameter = check.CreateParameter();
            parameter.ParameterName = "@table";
            parameter.Value = table;
            check.Parameters.Add(parameter);

            var exists = Convert.ToInt64(check.ExecuteScalar()) > 0;
            if (exists) return;

            using var create = connection.CreateCommand();
            create.CommandText = createTableSql;
            create.ExecuteNonQuery();
        }
        finally
        {
            if (wasClosed) connection.Close();
        }
    }

    private static void AddColumnIfMissing(LocalDbContext db, string column, string definition)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed) connection.Open();
        try
        {
            using var check = connection.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Decisions') WHERE name = @column";
            var parameter = check.CreateParameter();
            parameter.ParameterName = "@column";
            parameter.Value = column;
            check.Parameters.Add(parameter);

            var exists = Convert.ToInt64(check.ExecuteScalar()) > 0;
            if (exists) return;

            using var alter = connection.CreateCommand();
            alter.CommandText = $"""ALTER TABLE "Decisions" ADD COLUMN "{column}" {definition}""";
            alter.ExecuteNonQuery();
        }
        finally
        {
            if (wasClosed) connection.Close();
        }
    }
}
