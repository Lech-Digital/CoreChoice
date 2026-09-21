using CoreChoice.Application;
using CoreChoice.Domain;

namespace CoreChoice.Ai;

/// <summary>
/// Stands in for Gemini when no API key is configured, so the whole application runs end to end on
/// a laptop with no key and no network. Registered by the composition root, not by tests.
/// </summary>
public sealed class FakeGeminiClient : IGeminiClient
{
    public Task<DecisionResult> AnalyseAsync(
        string systemPrompt, string userBlock, bool personalized, CancellationToken ct = default)
    {
        var analysis = new DecisionAnalysis(
            Recommendation: "Option A",
            Confidence: 60,
            Reasoning: ["This is a stub response because no Gemini key is configured."],
            Options:
            [
                new OptionAssessment("A", ["stubbed strength"], ["stubbed risk"]),
                new OptionAssessment("B", ["stubbed strength"], ["stubbed risk"]),
            ],
            PersonalityNote: personalized ? "Stubbed personality note." : string.Empty,
            IsPersonalized: personalized,
            LimitsNote: string.Empty,
            RelationshipContext: RelationshipContext.None,
            HarmDirection: HarmDirection.Unclear,
            OpenQuestions:
            [
                "Is this decision reversible if it turns out badly?",
                "What would need to be true for the alternative to be better?",
            ]);

        return Task.FromResult(new DecisionResult(analysis, TokenUsage.Empty));
    }
}

/// <summary>
/// Stands in for the framing advisor when no API key is configured, so the no-API-key path still
/// runs end to end. Registered by the composition root, not by tests.
/// </summary>
public sealed class FakeFramingAdvisor : IFramingAdvisor
{
    public Task<FramedDilemma> FrameAsync(string description, CancellationToken ct = default) =>
        Task.FromResult(new FramedDilemma(
            Options: ["Option A", "Option B"],
            RelationshipContext: RelationshipContext.None,
            HarmDirection: HarmDirection.Unclear,
            ContextThin: false,
            ContextPrompt: null,
            Usage: TokenUsage.Empty));
}
