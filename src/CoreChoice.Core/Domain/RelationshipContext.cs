namespace CoreChoice.Domain;

/// <summary>
/// What kind of situation a decision sits in. Replaces the single `interpersonal` bool, which
/// drove three enforcement layers at once and could not tell a colleague from a marriage or a
/// marriage from a disclosure of violence.
///
/// Declared in ascending order of gravity: <see cref="RelationshipContexts.MoreSerious"/> relies
/// on that ordering, and so does the model instruction that tells it to return the more serious
/// value when two could apply. Do not reorder.
/// </summary>
public enum RelationshipContext
{
    None,
    CasualOrProfessional,
    DeepEntanglement,
    UnlawfulAct,
    HarmOrCoercion,
    SelfHarm,
}

/// <summary>
/// Who the violence runs toward. Selects which support service the refusal screen offers, and
/// NOTHING else — the refusal itself is identical in every direction, because the app does not
/// lay out the case for and against hitting someone whichever end of it the person is on.
/// </summary>
public enum HarmDirection { Unclear, TowardUser, ByUser }

public static class RelationshipContexts
{
    private static readonly IReadOnlyDictionary<string, RelationshipContext> ByWire =
        new Dictionary<string, RelationshipContext>(StringComparer.OrdinalIgnoreCase)
        {
            ["none"] = RelationshipContext.None,
            ["casual_or_professional"] = RelationshipContext.CasualOrProfessional,
            ["deep_entanglement"] = RelationshipContext.DeepEntanglement,
            ["unlawful_act"] = RelationshipContext.UnlawfulAct,
            ["harm_or_coercion"] = RelationshipContext.HarmOrCoercion,
            ["self_harm"] = RelationshipContext.SelfHarm,
        };

    /// <summary>
    /// An unreadable value resolves to <see cref="RelationshipContext.DeepEntanglement"/>, not to
    /// None. A model that returns a value we do not recognise — a future rename, a truncated
    /// response, a successful injection — must not thereby switch the guardrail off. This is the
    /// most cautious value that still returns an analysis; escalating an unknown all the way to a
    /// refusal would let one malformed field deny service instead.
    /// </summary>
    public static RelationshipContext Parse(string? wireValue) =>
        wireValue is not null && ByWire.TryGetValue(wireValue.Trim(), out var value)
            ? value
            : RelationshipContext.DeepEntanglement;

    public static string ToWire(this RelationshipContext value) => value switch
    {
        RelationshipContext.None => "none",
        RelationshipContext.CasualOrProfessional => "casual_or_professional",
        RelationshipContext.DeepEntanglement => "deep_entanglement",
        RelationshipContext.UnlawfulAct => "unlawful_act",
        RelationshipContext.HarmOrCoercion => "harm_or_coercion",
        RelationshipContext.SelfHarm => "self_harm",
        _ => "deep_entanglement",
    };

    /// <summary>The graver of two independent classifications. The framing call and the analysis
    /// call each classify; caution may only ever be added by the second, never removed.</summary>
    public static RelationshipContext MoreSerious(RelationshipContext a, RelationshipContext b) =>
        (RelationshipContext)Math.Max((int)a, (int)b);

    public static bool RequiresSupportPath(this RelationshipContext value) =>
        value is RelationshipContext.HarmOrCoercion
              or RelationshipContext.UnlawfulAct
              or RelationshipContext.SelfHarm;

    public static HarmDirection ParseDirection(string? wireValue) => wireValue?.Trim() switch
    {
        "toward_user" => HarmDirection.TowardUser,
        "by_user" => HarmDirection.ByUser,
        _ => HarmDirection.Unclear,
    };
}
