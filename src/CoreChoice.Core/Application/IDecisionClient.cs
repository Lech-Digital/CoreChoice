using CoreChoice.Domain;

namespace CoreChoice.Application;

/// <summary>
/// The analysis, plus the balance left after paying for it — both from one round trip.
/// <see cref="Analysis"/> is <c>null</c> exactly when <see cref="Support"/> is not: a support-path
/// refusal never produces an analysis (see <c>DecisionResponse.Refusal</c> on the server, which
/// leaves every analysis field empty on purpose), so there is nothing for a caller to read there —
/// <see cref="Support"/> is what a caller must check first.
/// </summary>
public sealed record AnalysedDecision(DecisionAnalysis? Analysis, int Balance, SupportOutcome? Support = null);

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
}
