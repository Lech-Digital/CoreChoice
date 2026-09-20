namespace CoreChoice.Application;

/// <summary>
/// The drafted result of framing a free-text description into two or three options, plus the
/// server's flags for whether the situation involves someone else and whether it needs more
/// context, and the balance left after paying the one coin this costs. The description itself is
/// not part of this record: the server never echoes it back, in keeping with the product's
/// "nothing you type is written down" invariant — only <see cref="IFramingStore"/>, on the device,
/// remembers what was typed.
///
/// Named <c>FramingResult</c> rather than <c>FramedDilemma</c> to avoid colliding with the
/// server-side <see cref="FramedDilemma"/> that <see cref="IFramingAdvisor"/> already produces —
/// same namespace, different shape (this one carries the receipt's <see cref="FramingId"/> and the
/// post-charge <see cref="Balance"/>; that one carries token usage instead).
/// </summary>
/// <summary>
/// <see cref="Support"/> is set exactly when the framing call itself refused — the cheap
/// short-circuit, before the person has picked a persona or spent anything. When it is set,
/// <see cref="FramingId"/> is <see cref="Guid.Empty"/> and <see cref="Options"/> is empty: no
/// receipt was issued and no options were drafted, because handing back drafted options would let
/// the person carry them straight to the typed path and get the very weighing that was refused.
/// </summary>
public sealed record FramingResult(
    Guid FramingId,
    IReadOnlyList<string> Options,
    bool Interpersonal,
    bool ContextThin,
    string? ContextPrompt,
    int Balance,
    SupportOutcome? Support = null);

/// <summary>
/// The app's route to <c>POST /api/dilemma/frame</c>: turns a free-text description of a
/// situation into two or three drafted options. Charges one coin on the server; the resulting
/// <see cref="FramingResult.FramingId"/> makes the analysis that redeems it free.
/// </summary>
public interface IFramingClient
{
    Task<FramingResult> FrameAsync(string description, CancellationToken ct = default);
}
