using CoreChoice.Domain;

namespace CoreChoice.Application;

/// <summary>
/// What the framing step made of a free-text description: the options it thinks the person is
/// weighing, what it noticed about the situation, and what the call cost in tokens — carried back
/// the same way an analysis carries its own <see cref="TokenUsage"/>, so the framing endpoint can
/// record cost accounting without ever recording the description.
/// </summary>
public sealed record FramedDilemma(
    IReadOnlyList<string> Options,
    RelationshipContext RelationshipContext,
    HarmDirection HarmDirection,
    bool ContextThin,
    string? ContextPrompt,
    TokenUsage Usage);

/// <summary>
/// Drafts the options a person is weighing from the way they described their situation.
///
/// Separate from <c>IDecisionAdvisor</c> because it is a different, much cheaper call with a
/// different output schema, and because the person edits its result before anything is analysed.
/// </summary>
public interface IFramingAdvisor
{
    /// <param name="language">
    /// The app's language code. A recognised one makes the drafted options and question come back
    /// in that language; null or unknown keeps the behaviour from before languages existed.
    /// </param>
    Task<FramedDilemma> FrameAsync(string description, string? language = null, CancellationToken ct = default);
}
