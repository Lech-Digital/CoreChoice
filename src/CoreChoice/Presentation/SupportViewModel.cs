using CoreChoice.Domain;

namespace CoreChoice.Presentation;

/// <summary>
/// Backs the support screen — the one place someone lands instead of an analysis when what they
/// described involves violence, an unlawful act, or self-harm. MAUI-free by design, like
/// <see cref="SupportCopy"/> and <see cref="SupportResources"/>: linked by source into
/// <c>CoreChoice.App.Tests</c>, where the exact copy is asserted rather than merely smoke-tested.
///
/// Every property is resolved once, in the constructor, from <see cref="SupportCopy.For"/> — this
/// is a snapshot of one refusal, not something that reacts to later changes in kind, direction or
/// language (none of which can change once the server has already answered).
/// </summary>
public sealed class SupportViewModel
{
    /// <summary>The screen's title. "Some things should not be weighed up" for <c>harm</c> and
    /// <c>self_harm</c>; "Not one for me" for <c>unlawful</c>.</summary>
    public string Headline { get; }

    /// <summary>The explanatory paragraph — never the phone number itself; see
    /// <see cref="ServiceLine"/> for that, kept separate so the fixed-height slot each occupies on
    /// the actual page never has to grow or shrink the other one.</summary>
    public string Body { get; }

    /// <summary>
    /// The one sentence offering a service, or an empty string when none should be offered:
    /// <c>unlawful</c> always, <c>harm</c> with <see cref="HarmDirection.Unclear"/> always, and any
    /// direction/locale combination with no verified number for that table (see
    /// <see cref="SupportResources"/>'s own doc for why a missing entry must degrade to silence,
    /// never a substitute).
    /// </summary>
    public string ServiceLine { get; }

    /// <summary>"If anyone is in immediate danger, call 112" (localized) — empty only for
    /// <c>unlawful</c>, which is not a danger and gets no lecture.</summary>
    public string EmergencyLine { get; }

    /// <summary>The label on the one button this screen has. Localized like everything else on
    /// it — the note directly beneath it always was, and a button reading "Go back" in English
    /// under a Polish sentence is the one word on the screen that says this was not written for
    /// you.</summary>
    public string GoBackLabel { get; }

    /// <summary>The reassurance under "Go back": nothing was saved, and no analysis was spent.
    /// Never empty, for any kind or language — see <c>SupportViewModelTests</c>'s sweep.</summary>
    public string GoBackNote { get; }

    public SupportViewModel(SupportKind kind, HarmDirection direction, string languageCode)
    {
        var copy = SupportCopy.For(kind, direction, languageCode);
        Headline = copy.Headline;
        Body = copy.Body;
        ServiceLine = copy.ServiceLine;
        EmergencyLine = copy.EmergencyLine;
        GoBackLabel = copy.GoBackLabel;
        GoBackNote = copy.GoBackNote;
    }
}
