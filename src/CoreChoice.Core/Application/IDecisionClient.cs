using CoreChoice.Domain;

namespace CoreChoice.Application;

/// <summary>
/// The analysis, plus the balance left after paying for it — both from one round trip.
/// <see cref="Analysis"/> is <c>null</c> exactly when <see cref="Support"/> is not: a support-path
/// refusal never produces an analysis (see <c>DecisionResponse.Refusal</c> on the server, which
/// leaves every analysis field empty on purpose), so there is nothing for a caller to read there —
/// <see cref="Support"/> is what a caller must check first.
/// </summary>
/// <param name="RevisionToken">
/// Single-use proof this analysis was returned, redeemable once via <see cref="IDecisionClient.ReviseAsync"/>
/// for one free revision — mirrors the server's own <c>DecisionResponse.RevisionToken</c>. Null for
/// a refusal (nothing to revise) and null again after a successful revision (no second one is
/// offered), matching <see cref="DecisionAnalysis.OpenQuestions"/>' own "answerable once" shape.
/// </param>
public sealed record AnalysedDecision(
    DecisionAnalysis? Analysis, int Balance, SupportOutcome? Support = null, Guid? RevisionToken = null);

/// <summary>One of an analysis's <see cref="DecisionAnalysis.OpenQuestions"/>, with what the person
/// chose to answer. Optional per question — answering a subset is the common case, and a caller must
/// refuse to submit when every answer is blank rather than relying on the server to say so.</summary>
public sealed record QuestionAnswer(string Question, string? Answer);

/// <summary>
/// What <see cref="IDecisionClient.ReviseAsync"/> needs beyond an ordinary <see cref="DecisionRequest"/>:
/// the token that proves a free revision is owed, the recommendation it is revising (folded into the
/// prompt so the model knows what it is revising), and the questions actually answered.
/// </summary>
public sealed record RevisionRequest(
    DecisionRequest Request,
    Guid RevisionToken,
    string OriginalRecommendation,
    IReadOnlyList<QuestionAnswer> Answers);

/// <summary>
/// Why <see cref="IDecisionClient.ReviseAsync"/> did not return a fresh analysis — the two ways the
/// server's own <c>POST /api/decisions/revise</c> can refuse. <see cref="TokenUnavailable"/> (409):
/// the token is unknown or already spent, and the free revision is gone — the action should
/// disappear. <see cref="ModelUnavailable"/> (502): the advisor could not be reached and the token
/// was deliberately NOT consumed, so the free revision the person was promised is still there and a
/// retry can succeed.
/// </summary>
public enum RevisionFailure { TokenUnavailable, ModelUnavailable }

/// <summary>
/// <c>POST /api/decisions/revise</c>'s outcome. Exactly one of <see cref="Decision"/>/
/// <see cref="Failure"/> is set — mirrors <see cref="AnalysedDecision"/>'s own
/// Analysis-xor-Support shape rather than inventing a different discriminant.
/// </summary>
public sealed record RevisionOutcome(AnalysedDecision? Decision, RevisionFailure? Failure)
{
    public static RevisionOutcome Success(AnalysedDecision decision) => new(decision, null);

    public static RevisionOutcome Failed(RevisionFailure failure) => new(null, failure);
}

/// <summary>
/// The app's route to the decision endpoint. Distinct from <see cref="IDecisionAdvisor"/>, which
/// describes the server's own Gemini-backed analysis and knows nothing about coins.
///
/// <paramref name="framingId"/> and <paramref name="followUpAnswered"/> deliberately do not live
/// on <see cref="DecisionRequest"/> itself — that record's own doc explains why adding a field to
/// it is meant to be a compile error at every call site, and a framing receipt is not part of what
/// an analysis needs to reason about, only part of what it costs. They travel alongside the
/// request the same way <c>AnalysisViewModel.PersonaDisplayName</c> already travels alongside it —
/// set on the view model from Shell navigation parameters, not carried inside the request. Both
/// default so every caller that never drafted a framing keeps compiling unchanged; the server
/// treats a missing or null <paramref name="framingId"/> as an ordinary, full-price analysis.
/// </summary>
public interface IDecisionClient
{
    Task<AnalysedDecision> AnalyseAsync(
        DecisionRequest request,
        Guid? framingId = null,
        bool followUpAnswered = false,
        CancellationToken ct = default);

    /// <summary>
    /// Redeems the free revision <see cref="AnalysedDecision.RevisionToken"/> earns, folding the
    /// answered questions into a fresh analysis via <c>POST /api/decisions/revise</c> — mirrors how
    /// <c>ICoinLedgerClient.RedeemPurchaseAsync</c> sits alongside that port's other methods rather
    /// than living on a separate interface. See <see cref="RevisionOutcome"/> for how a spent token
    /// and an unreachable advisor are told apart.
    /// </summary>
    Task<RevisionOutcome> ReviseAsync(RevisionRequest request, CancellationToken ct = default);
}
