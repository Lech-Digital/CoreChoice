using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Data;

internal sealed class ServerDbContext(DbContextOptions<ServerDbContext> options) : DbContext(options)
{
    public DbSet<DeviceCoins> Coins => Set<DeviceCoins>();
    public DbSet<DeviceSeed> DeviceSeeds => Set<DeviceSeed>();
    public DbSet<ProfileGrant> ProfileGrants => Set<ProfileGrant>();
    public DbSet<UsageLog> UsageLogs => Set<UsageLog>();
    public DbSet<Persona> Personas => Set<Persona>();
    public DbSet<PersonaTranslation> PersonaTranslations => Set<PersonaTranslation>();
    public DbSet<PromptTemplate> PromptTemplates => Set<PromptTemplate>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();
    public DbSet<PromoRedemption> PromoRedemptions => Set<PromoRedemption>();
    public DbSet<PurchaseRedemption> PurchaseRedemptions => Set<PurchaseRedemption>();
    public DbSet<FramingReceipt> FramingReceipts => Set<FramingReceipt>();
    public DbSet<RevisionToken> RevisionTokens => Set<RevisionToken>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // UTC ticks, not DateTimeOffset, on every date column: EF Core's SQLite provider cannot
        // translate DateTimeOffset comparisons, and left as DateTimeOffset a filter silently moves
        // client-side and loads the whole table. Nothing range-queries the ledger's timestamps
        // today, but once real balances live here, changing the storage format becomes a migration
        // on live money data — cheaper to match the rest of the schema now than after first deploy.
        b.Entity<DeviceCoins>(e =>
        {
            e.HasKey(x => x.DeviceId);
            e.Property(x => x.CreatedAt).HasConversion(Ticks.To, Ticks.From);
            e.Property(x => x.UpdatedAt).HasConversion(Ticks.To, Ticks.From);
        });

        b.Entity<DeviceSeed>(e =>
        {
            e.HasKey(x => x.DeviceId);
            e.Property(x => x.SeededAt).HasConversion(Ticks.To, Ticks.From);
            e.HasIndex(x => new { x.IpHash, x.SeededAt });
        });

        b.Entity<ProfileGrant>(e =>
        {
            e.HasKey(x => x.DeviceId);
            e.Property(x => x.GrantedAt).HasConversion(Ticks.To, Ticks.From);
            e.HasIndex(x => new { x.IpHash, x.GrantedAt });
        });

        b.Entity<UsageLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.At).HasConversion(Ticks.To, Ticks.From);
            e.HasIndex(x => x.At);
        });

        b.Entity<Persona>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.IsActive, x.SortOrder });
        });

        b.Entity<PersonaTranslation>(e =>
        {
            e.HasKey(x => new { x.PersonaId, x.Language });
        });

        b.Entity<PromptTemplate>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.CreatedAt).HasConversion(Ticks.To, Ticks.From);
            // One active template per persona. A second active row would make prompt selection
            // depend on row order, which is the kind of bug that only appears after an edit.
            e.HasIndex(x => new { x.PersonaId, x.IsActive })
                .IsUnique()
                .HasFilter("\"IsActive\" = 1");
            e.HasIndex(x => new { x.PersonaId, x.Version }).IsUnique();
        });

        b.Entity<PromoCode>(e =>
        {
            e.HasKey(x => x.Code);
            e.Property(x => x.CreatedAt).HasConversion(Ticks.To, Ticks.From);
            e.Property(x => x.ExpiresAt).HasConversion(Ticks.ToNullable, Ticks.FromNullable);
        });

        b.Entity<PromoRedemption>(e =>
        {
            // Composite PK, not a surrogate id: this pair being unique IS the once-per-device rule.
            // A second SaveChangesAsync inserting the same (Code, DeviceId) fails at the database,
            // which is what makes two concurrent redeems of the same code by the same device grant
            // exactly once rather than racing past a prior read.
            e.HasKey(x => new { x.Code, x.DeviceId });
            e.Property(x => x.RedeemedAt).HasConversion(Ticks.To, Ticks.From);
        });

        b.Entity<PurchaseRedemption>(e =>
        {
            // The token IS the once-only rule. A second insert for the same token fails at the
            // database, which is what makes two concurrent redeems grant exactly once rather than
            // racing past a prior read.
            e.HasKey(x => x.PurchaseToken);
            e.Property(x => x.RedeemedAt).HasConversion(Ticks.To, Ticks.From);
        });

        b.Entity<FramingReceipt>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.IssuedAt).HasConversion(Ticks.To, Ticks.From);
            e.HasIndex(x => x.DeviceHash);
        });

        b.Entity<RevisionToken>(e =>
        {
            e.HasKey(x => x.Token);
            e.Property(x => x.IssuedAt).HasConversion(Ticks.To, Ticks.From);
        });
    }

    private static class Ticks
    {
        public static readonly System.Linq.Expressions.Expression<Func<DateTimeOffset, long>> To =
            v => v.UtcTicks;

        public static readonly System.Linq.Expressions.Expression<Func<long, DateTimeOffset>> From =
            v => new DateTimeOffset(v, TimeSpan.Zero);

        public static readonly System.Linq.Expressions.Expression<Func<DateTimeOffset?, long?>> ToNullable =
            v => v.HasValue ? v.Value.UtcTicks : (long?)null;

        public static readonly System.Linq.Expressions.Expression<Func<long?, DateTimeOffset?>> FromNullable =
            v => v.HasValue ? new DateTimeOffset(v.Value, TimeSpan.Zero) : (DateTimeOffset?)null;
    }
}
