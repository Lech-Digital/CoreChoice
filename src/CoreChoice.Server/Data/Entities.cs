namespace CoreChoice.Server.Data;

/// <summary>Coin balance for one anonymous device.</summary>
internal sealed class DeviceCoins
{
    public Guid DeviceId { get; set; }
    public int Balance { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Records that a device was seeded with its first-contact coins, and from which origin. The origin
/// is a salted hash, never an address, so the per-origin cap works without the table becoming a log
/// of who used the app from where.
/// </summary>
internal sealed class DeviceSeed
{
    public Guid DeviceId { get; set; }
    public string? IpHash { get; set; }
    public DateTimeOffset SeededAt { get; set; }
}

/// <summary>
/// Records that a device already claimed the profile-completion grant. Existence of the row is the
/// whole anti-double-claim mechanism, which is why the endpoint is idempotent rather than erroring:
/// a retried call finds the row and returns the unchanged balance.
/// </summary>
internal sealed class ProfileGrant
{
    public Guid DeviceId { get; set; }
    public string? IpHash { get; set; }
    public int CoinsGranted { get; set; }
    public DateTimeOffset GrantedAt { get; set; }
}

/// <summary>
/// One analysis request, for cost accounting and abuse triage.
///
/// Stores a salted DeviceHash rather than the device id, and stores nothing of the dilemma or the
/// profile. Host-free by construction: there is no field here that could reconstruct what anyone
/// asked about.
/// </summary>
internal sealed class UsageLog
{
    public long Id { get; set; }
    public string DeviceHash { get; set; } = string.Empty;
    public string PersonaId { get; set; } = string.Empty;
    public int PromptVersion { get; set; }
    public int Weight { get; set; }
    public bool Personalized { get; set; }
    public int PromptTokens { get; set; }
    public int OutputTokens { get; set; }
    public int TotalTokens { get; set; }
    public bool Success { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>
/// A promo code that grants a fixed number of analyses (coins) on redemption. One code may be
/// redeemed by many devices, but a revoked or expired code redeems for no one — see
/// <see cref="PromoRedemption"/> for the once-per-device enforcement.
/// </summary>
internal sealed class PromoCode
{
    /// <summary>Normalized (upper-case) code, e.g. "AB3KP".</summary>
    public string Code { get; set; } = string.Empty;
    public int Coins { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Optional expiry; null means the code never expires.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
    /// <summary>Set true to permanently disable the code regardless of expiry.</summary>
    public bool Revoked { get; set; }
}

/// <summary>
/// Records that a specific device redeemed a specific code. The composite primary key (Code,
/// DeviceId) is the entire once-per-device mechanism: a second insert for the same pair is a
/// database-level duplicate-key error, not a race a prior read could miss.
/// </summary>
internal sealed class PromoRedemption
{
    public string Code { get; set; } = string.Empty;
    public Guid DeviceId { get; set; }
    public int CoinsGranted { get; set; }
    public DateTimeOffset RedeemedAt { get; set; }
}

/// <summary>An advisor persona. Rows, not an enum, so adding one is an insert.</summary>
internal sealed class Persona
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>
/// A persona's name and description in one language other than English. English stays on
/// <see cref="Persona"/> itself, so every client that never asks for a language reads exactly what
/// it always read. Data like the personas themselves: a wording change is an UPDATE, not a release.
/// </summary>
internal sealed class PersonaTranslation
{
    public string PersonaId { get; set; } = string.Empty;
    /// <summary>Lower-case two-letter code, e.g. "pl".</summary>
    public string Language { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// Proof that a framing call was paid for, redeemable once for one analysis.
///
/// Holds an id, a hashed device and the classification — never the description, the options or
/// the context. The framings themselves live on the person's device. That split is what lets the
/// server charge for framing while keeping "nothing you type is written down" true.
///
/// <see cref="RelationshipContext"/> is the framing advisor's own classification at issue time,
/// never user text. It exists so the analysis endpoint can re-derive what kind of situation this
/// is rather than trusting the model's self-report at analysis time — the receipt is the
/// authority, and the analysis model's own report can only ever ADD caution on top of it, never
/// remove it.
/// </summary>
internal sealed class FramingReceipt
{
    public Guid Id { get; set; }
    public string DeviceHash { get; set; } = string.Empty;
    public bool Redeemed { get; set; }

    /// <summary>
    /// SUPERSEDED by <see cref="RelationshipContext"/>, and kept rather than dropped.
    ///
    /// Receipts written by the previously-deployed build carry only this bool, and one issued
    /// before this deploy must keep working — see <c>SqliteFramingReceiptStore.TryRedeemAsync</c>
    /// for how such a row is read. It is still WRITTEN, in step with the column below, so that a
    /// rollback to the previous build can still read a receipt this build issued.
    /// </summary>
    public bool Interpersonal { get; set; }

    /// <summary>
    /// The wire form of <see cref="CoreChoice.Domain.RelationshipContext"/> ("none",
    /// "deep_entanglement", …). Empty string means "written before this column existed" — the
    /// only case in which <see cref="Interpersonal"/> is consulted instead.
    /// </summary>
    public string RelationshipContext { get; set; } = string.Empty;

    public DateTimeOffset IssuedAt { get; set; }
}

/// <summary>
/// A versioned system prompt for one persona. Editing a prompt inserts a new version and flips the
/// active flag; UsageLog records which version answered, so "did that prompt change help?" is a
/// question the data can answer.
/// </summary>
internal sealed class PromptTemplate
{
    public long Id { get; set; }
    public string PersonaId { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Template { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Records that a Play purchase token has been redeemed. A purchase token is globally unique, so
/// using it as the primary key makes once-only redemption a database guarantee rather than a
/// check-then-act race two concurrent requests could both pass. <see cref="DeviceId"/> is stored
/// because the two replay cases are not the same event: the same device retrying a dropped
/// response must be answered with success, while a different device presenting the same token
/// must be refused.
/// </summary>
internal sealed class PurchaseRedemption
{
    public string PurchaseToken { get; set; } = string.Empty;
    public Guid DeviceId { get; set; }
    public string ProductId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public int CoinsGranted { get; set; }
    public DateTimeOffset RedeemedAt { get; set; }
}

/// <summary>
/// Proof that an analysis was returned, redeemable once for one free revision. The token is the
/// primary key, so single use is a database guarantee rather than a check two concurrent requests
/// could both pass — the same reasoning as <see cref="PurchaseRedemption"/>.
///
/// A token rather than the framing id, because the typed path ("I already know my two options")
/// never creates a framing and so has no framing id. One mechanism covers both paths.
/// </summary>
internal sealed class RevisionToken
{
    public Guid Token { get; set; }
    public Guid DeviceId { get; set; }
    public bool Consumed { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
}
