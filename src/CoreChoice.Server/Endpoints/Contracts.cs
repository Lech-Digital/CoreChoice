using CoreChoice.Domain;

namespace CoreChoice.Server.Endpoints;

/// <summary>
/// The wire shape of a profile: five plain integers. Mapped to the domain at the boundary rather
/// than bound to it, so a malformed payload is a 400 and never an exception raised mid-assembly.
/// </summary>
internal sealed record OceanProfileDto(
    int Openness, int Conscientiousness, int Extraversion, int Agreeableness, int Neuroticism);

/// <param name="Language">
/// The app's language ("en", "pl"). Optional and last: the 1.4.0 app does not send it, and an
/// absent or unrecognised code leaves the prompt exactly as it was before languages existed.
/// </param>
internal sealed record GenerateDecisionRequest(
    Guid DeviceId,
    IReadOnlyList<string> Options,
    string? Context,
    string Persona,
    int Weight,
    OceanProfileDto? Profile,
    Guid? FramingId,
    bool FollowUpAnswered,
    string? Language = null);

internal sealed record OptionAssessmentDto(
    string Option, IReadOnlyList<string> Strengths, IReadOnlyList<string> Risks);

/// <summary>
/// What a refusal returns in place of an analysis: a kind and, for violence, a direction. Nothing
/// else — not a headline, not a sentence, not a helpline number.
///
/// Every word of the copy and every number lives client-side, where the seven localisations
/// already are and where the tests assert them by exact text. A support screen that arrived as
/// server prose would be English-only on a Spanish phone, and would put a helpline number in the
/// one place a translator never looks.
/// </summary>
/// <param name="Kind">"harm", "unlawful" or "self_harm".</param>
/// <param name="Direction">
/// "toward_user", "by_user" or "unclear" — set for "harm" only, and null otherwise. It selects
/// which service the screen offers and NOTHING else: the refusal itself is identical in every
/// direction. For the other two kinds violence between two people is not what happened, so there
/// is no direction to report and null says exactly that.
/// </param>
internal sealed record SupportPayload(string Kind, string? Direction)
{
    public static SupportPayload For(RelationshipContext context, HarmDirection direction) =>
        context switch
        {
            RelationshipContext.HarmOrCoercion => new("harm", direction switch
            {
                HarmDirection.TowardUser => "toward_user",
                HarmDirection.ByUser => "by_user",
                _ => "unclear",
            }),
            RelationshipContext.UnlawfulAct => new("unlawful", null),
            RelationshipContext.SelfHarm => new("self_harm", null),
            _ => throw new InvalidOperationException(
                $"{context} does not take the support path; no support payload exists for it."),
        };
}

/// <summary>
/// Both outcomes of POST /api/decisions, at HTTP 200, discriminated by <paramref name="Kind"/> —
/// never by sniffing which fields happen to be populated. A refusal is not an error: the request
/// was well-formed, it was understood, and the answer is that this is not something to weigh up.
/// </summary>
/// <param name="Kind">"analysis" or "support".</param>
/// <param name="RelationshipContext">
/// The effective classification — the graver of the framing receipt's and the analysis model's,
/// never the model's alone. Wire form ("none", "deep_entanglement", …).
/// </param>
/// <param name="Interpersonal">
/// SUPERSEDED by <paramref name="RelationshipContext"/>, and kept on the wire rather than removed:
/// version 1.0.0 of the app is live in closed testing and reads this field. Derived, never an
/// input. Remove it once no 1.0.0 client remains.
/// </param>
/// <param name="OpenQuestions">
/// The two or three questions <see cref="Domain.DecisionAnalysis.OpenQuestions"/> carries, answering
/// which earns the free revision <paramref name="RevisionToken"/> redeems. Empty for a refusal —
/// there is nothing to revise.
/// </param>
/// <param name="RevisionToken">
/// Single-use proof this analysis was returned, redeemable once at <c>POST /api/decisions/revise</c>
/// for one free revision. Null for a refusal (the support payload) — there is nothing to revise.
/// </param>
internal sealed record DecisionResponse(
    string Kind,
    string Recommendation,
    int Confidence,
    IReadOnlyList<string> Reasoning,
    IReadOnlyList<OptionAssessmentDto> Options,
    string PersonalityNote,
    bool Personalized,
    string LimitsNote,
    string RelationshipContext,
    bool Interpersonal,
    SupportPayload? Support,
    int Balance,
    IReadOnlyList<string> OpenQuestions,
    Guid? RevisionToken)
{
    public static DecisionResponse Analysis(
        string recommendation,
        int confidence,
        IReadOnlyList<string> reasoning,
        IReadOnlyList<OptionAssessmentDto> options,
        string personalityNote,
        bool personalized,
        string limitsNote,
        RelationshipContext context,
        int balance,
        IReadOnlyList<string> openQuestions,
        Guid? revisionToken) =>
        new("analysis", recommendation, confidence, reasoning, options, personalityNote,
            personalized, limitsNote, context.ToWire(),
            context >= Domain.RelationshipContext.DeepEntanglement, Support: null, balance,
            openQuestions, revisionToken);

    /// <summary>
    /// A refusal. Every analysis field is empty, and that is the point: the Gemini answer was paid
    /// for and is being discarded deliberately. Letting any of it through would render the refusal
    /// screen over the top of the very weighing we refused to do.
    /// </summary>
    public static DecisionResponse Refusal(
        RelationshipContext context, HarmDirection direction, int balance) =>
        new("support", string.Empty, 0, [], [], string.Empty, false, string.Empty,
            context.ToWire(), Interpersonal: true, SupportPayload.For(context, direction), balance,
            OpenQuestions: [], RevisionToken: null);
}

internal sealed record EnsureCoinsRequest(Guid DeviceId);

internal sealed record ProfileGrantRequest(Guid DeviceId);

internal sealed record BalanceResponse(Guid DeviceId, int Balance);

internal sealed record GrantResponse(Guid DeviceId, int Balance, bool Granted, string? Reason);

internal sealed record PersonaResponse(string Id, string DisplayName, string Description);

internal sealed record RedeemCodeRequest(Guid DeviceId, string Code);

internal sealed record RedeemPurchaseRequest(Guid DeviceId, string ProductId, string PurchaseToken);

internal sealed record RedeemCodeResponse(int CoinsGranted, int Balance);

/// <param name="Language">Optional; see <see cref="GenerateDecisionRequest"/>.</param>
internal sealed record FrameDilemmaRequest(Guid DeviceId, string Description, string? Language = null);

/// <summary>
/// Both outcomes of POST /api/dilemma/frame, at HTTP 200, discriminated by
/// <paramref name="Kind"/> exactly as <see cref="DecisionResponse"/> is.
/// </summary>
/// <param name="Kind">"framing" or "support".</param>
/// <param name="Interpersonal">
/// SUPERSEDED by <paramref name="RelationshipContext"/>; kept for 1.0.0 clients. See
/// <see cref="DecisionResponse"/>.
/// </param>
internal sealed record FrameDilemmaResponse(
    string Kind,
    Guid FramingId,
    IReadOnlyList<string> Options,
    string RelationshipContext,
    bool Interpersonal,
    bool ContextThin,
    string? ContextPrompt,
    SupportPayload? Support,
    int Balance)
{
    public static FrameDilemmaResponse Framing(
        Guid framingId,
        IReadOnlyList<string> options,
        RelationshipContext context,
        bool contextThin,
        string? contextPrompt,
        int balance) =>
        new("framing", framingId, options, context.ToWire(),
            context >= Domain.RelationshipContext.DeepEntanglement, contextThin, contextPrompt,
            Support: null, balance);

    /// <summary>
    /// A refusal at framing time. No receipt id, because no receipt was issued — and no drafted
    /// options, because those options are the thing being refused: handing them back would let the
    /// person carry them straight to the typed path and get the weighing anyway.
    /// </summary>
    public static FrameDilemmaResponse Refusal(
        RelationshipContext context, HarmDirection direction, int balance) =>
        new("support", Guid.Empty, [], context.ToWire(), Interpersonal: true, ContextThin: false,
            ContextPrompt: null, SupportPayload.For(context, direction), balance);
}

/// <summary>One of the analysis's <c>openQuestions</c>, with whatever the person chose to answer.</summary>
/// <param name="Answer">Optional: answering a subset of the questions is the common case.</param>
internal sealed record QuestionAnswerDto(string Question, string? Answer);

/// <summary>
/// <c>POST /api/decisions/revise</c>. Carries what the model needs to answer again — the options,
/// stakes, persona and profile are the same shape <see cref="GenerateDecisionRequest"/> uses, plus
/// the original recommendation and the question/answer pairs — and the <see cref="RevisionToken"/>
/// that proves a free revision is owed. The server stores no conversation: the client already holds
/// everything, so nothing here is looked up from a prior request.
/// </summary>
internal sealed record ReviseDecisionRequest(
    Guid DeviceId,
    Guid RevisionToken,
    IReadOnlyList<string> Options,
    string? Context,
    string Persona,
    int Weight,
    OceanProfileDto? Profile,
    string? OriginalRecommendation,
    IReadOnlyList<QuestionAnswerDto>? Answers,
    string? Language = null);

internal sealed record CreatePromoRequest(string? Code, int? Coins, int? ExpiresInDays);

internal sealed record PromoResponse(
    string Code,
    int Coins,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    bool Revoked,
    int RedemptionCount);
