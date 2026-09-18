namespace CoreChoice.Application;

/// <summary>
/// What the framing step made of a free-text description: the options it thinks the person is
/// weighing, and what it noticed about the situation.
/// </summary>
public sealed record FramedDilemma(
    IReadOnlyList<string> Options,
    bool Interpersonal,
    bool ContextThin,
    string? ContextPrompt);

/// <summary>
/// Drafts the options a person is weighing from the way they described their situation.
///
/// Separate from <c>IDecisionAdvisor</c> because it is a different, much cheaper call with a
/// different output schema, and because the person edits its result before anything is analysed.
/// </summary>
public interface IFramingAdvisor
{
    Task<FramedDilemma> FrameAsync(string description, CancellationToken ct = default);
}
