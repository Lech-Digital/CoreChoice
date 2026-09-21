namespace CoreChoice.Presentation;

/// <summary>
/// The one-line channel by which a refusal detected on the answer screen reaches the compose
/// screen's own draft. MAUI-free, like the two view models either end of it.
///
/// It exists because the two halves of a refusal live in different view models. The framing-time
/// refusal is detected by <see cref="DilemmaViewModel"/>, which owns the draft and simply clears
/// it. The analysis-time refusal is detected by <see cref="AnalysisViewModel"/>, which does not —
/// and must not have to reach across and hold the compose screen's view model to do it (that is
/// what forced <c>DilemmaViewModel</c> to be registered as a singleton, captive over three
/// transient services, and it is not worth paying for a one-way notification).
///
/// The clear happens the moment the refusal is known, before any navigation — never on the
/// support screen's "Go back", never on a page's appearance. That distinction is the whole point:
/// hardware back, an edge-swipe, a tab switch and the app being killed outright are all covered by
/// construction rather than by remembering to enumerate them, and a new exit route added later
/// cannot reintroduce the bug. CoreChoice keeps every decision on the device permanently and says
/// so in the store listing; for someone under coercive control, a disclosure left sitting in the
/// compose screen is evidence on a phone another person may hold.
///
/// Registered as a singleton (see <c>MauiProgram</c>) so both ends share one instance; the
/// compose screen subscribes in its own constructor, so it is listening from the instant it
/// exists rather than from its first appearance.
/// </summary>
public sealed class DraftReset
{
    /// <summary>Raised by <see cref="Request"/>. Subscribers run synchronously, on whichever
    /// thread requested the reset — the handler is expected to be a plain in-memory state
    /// reset (see <see cref="DilemmaViewModel.ClearDraft"/>), never IO.</summary>
    public event Action? Requested;

    /// <summary>Asks every compose screen listening to drop whatever draft it is holding, now.
    /// Safe to call when nothing is listening — a refusal that happens before any compose screen
    /// exists has no draft to clear in the first place.</summary>
    public void Request() => Requested?.Invoke();
}
