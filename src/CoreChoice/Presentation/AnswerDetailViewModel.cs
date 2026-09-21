using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Services;

namespace CoreChoice.Presentation;

/// <summary>
/// Backs the full-answer screen a row on the Answers tab opens onto. Renders the answer itself
/// through the shared <see cref="Controls.AnswerView"/> — the same control <see cref="AnalysisPage"/>
/// uses — so this file only needs to expose what that control does not already cover: which
/// advisor answered and how much the decision was weighed, both of which the live analysis screen
/// shows differently (its own header row) than a reopened past decision needs to.
///
/// No MAUI type appears anywhere in this file: <c>CoreChoice.App.Tests</c> links it in by source.
/// </summary>
public sealed partial class AnswerDetailViewModel(IDecisionHistory history) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDecision))]
    [NotifyPropertyChangedFor(nameof(Analysis))]
    [NotifyPropertyChangedFor(nameof(Verdict))]
    [NotifyPropertyChangedFor(nameof(IsVerdictStrong))]
    [NotifyPropertyChangedFor(nameof(PersonaDisplayName))]
    [NotifyPropertyChangedFor(nameof(WeightLabel))]
    [NotifyPropertyChangedFor(nameof(OptionA))]
    [NotifyPropertyChangedFor(nameof(OptionB))]
    [NotifyPropertyChangedFor(nameof(OptionsSummary))]
    [NotifyPropertyChangedFor(nameof(Context))]
    [NotifyPropertyChangedFor(nameof(HasContext))]
    [NotifyPropertyChangedFor(nameof(AskedAtDisplay))]
    [NotifyPropertyChangedFor(nameof(IsRevised))]
    private PastDecision? decision;

    /// <summary>True once <see cref="LoadAsync"/> has run and found nothing at that id — the
    /// entry was deleted from elsewhere, or the id was never valid. The page uses this to show a
    /// plain "this answer is gone" message instead of a blank screen.</summary>
    [ObservableProperty]
    private bool notFound;

    public bool HasDecision => Decision is not null;

    public DecisionAnalysis? Analysis => Decision?.Analysis;

    /// <summary>The four-word verdict, never the raw confidence number — see
    /// <see cref="VerdictLabel"/>'s own doc for why the number itself never reaches a screen.</summary>
    public string Verdict => Decision is null ? string.Empty : VerdictLabel.For(Decision.Analysis.Confidence);

    public bool IsVerdictStrong => Decision is not null && VerdictLabel.IsStrong(Decision.Analysis.Confidence);

    /// <summary>Whether this past decision's answer was later replaced by a free revision — see
    /// <see cref="PastDecision.IsRevised"/>. Drives the same quiet note <see cref="AnalysisPage"/>
    /// shows right after a revision, so reopening a revised decision later reads the same way.</summary>
    public bool IsRevised => Decision?.IsRevised ?? false;

    /// <summary>Resolved offline, the same table <see cref="DilemmaViewModel"/> falls back to —
    /// a past decision has no live catalog round trip to prefer over it.</summary>
    public string PersonaDisplayName => Decision is null ? string.Empty : PersonaDisplayNames.DisplayName(Decision.Persona.Value);

    public string WeightLabel => Decision is null ? string.Empty : DecisionWeightLabel.For(Decision.Weight.Value);

    public string OptionA => Decision?.Dilemma.Options[0] ?? string.Empty;

    public string OptionB => Decision?.Dilemma.Options[1] ?? string.Empty;

    /// <summary>Every option, joined for display — what <c>AnswerDetailPage.xaml</c> actually
    /// shows above the answer, since a two-option "A vs B" layout has no room left over for a
    /// third option once a three-option analysis is reopened. <see cref="OptionA"/> and
    /// <see cref="OptionB"/> above are kept for whatever else still reads them, but this is the
    /// one that never drops an option to fit a fixed pair.</summary>
    public string OptionsSummary => Decision is null ? string.Empty : string.Join(" vs ", Decision.Dilemma.Options);

    public string Context => Decision?.Dilemma.Context ?? string.Empty;

    public bool HasContext => !string.IsNullOrEmpty(Context);

    private const string AskedAtPattern = "MMM d, yyyy 'at' h:mm tt";

    /// <summary>Converts to the person's own local time before formatting — see
    /// <see cref="PastDecisionRow"/>'s own doc for why: <see cref="PastDecision.AskedAt"/> is
    /// always stored as <c>DateTimeOffset.UtcNow</c>, and formatting it directly showed the UTC
    /// clock time labelled as though it were local.</summary>
    public string AskedAtDisplay => Decision is null
        ? string.Empty
        : FormatAskedAt(Decision.AskedAt, TimeZoneInfo.Local);

    /// <summary>Test-only seam — see <see cref="PastDecisionRow"/>'s identical overload for why
    /// asserting against <see cref="TimeZoneInfo.Local"/> would not catch this bug on a test
    /// runner that happens to sit in UTC.</summary>
    internal static string FormatAskedAt(DateTimeOffset askedAt, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTime(askedAt, timeZone).ToString(AskedAtPattern, System.Globalization.CultureInfo.InvariantCulture);

    public async Task LoadAsync(long id, CancellationToken ct = default)
    {
        Decision = await history.FindAsync(id, ct);
        NotFound = Decision is null;
    }

    /// <summary>Removes this entry, at the person's request — their record is theirs to edit.
    /// Does nothing if nothing has been loaded.</summary>
    public Task DeleteAsync(CancellationToken ct = default) =>
        Decision is null ? Task.CompletedTask : history.DeleteAsync(Decision.Id, ct);
}
