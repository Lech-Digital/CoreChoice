using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Application;
using CoreChoice.Domain;

namespace CoreChoice.Presentation;

/// <summary>
/// Backs the screen shown before the test starts. Its only job is telling a first-timer from
/// someone resuming a partly answered test or retaking a finished one — the copy and the "start"
/// control that react to that are the page's concern, not this view model's.
/// </summary>
public sealed partial class TestIntroViewModel(
    IProfileRepository repository,
    Services.IProfileGrantStore grantStore) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResuming))]
    private int answeredCount;

    [ObservableProperty]
    private bool hasExistingProfile;

    /// <summary>Set by <see cref="TestIntroPage.ApplyQueryAttributes"/> when this visit was
    /// reached from Settings' "Retake the test" row — the person has already said, explicitly,
    /// that they want to start over. It overrides <see cref="ShouldShowProfile"/> for exactly this
    /// visit (see that property's own doc): showing the finished profile instead, or auto-navigating
    /// to it, would defeat the very thing they asked for. It is not sticky — a later, ordinary visit
    /// to this screen with no such intent goes back to the normal rules.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShouldShowProfile))]
    private bool retakeRequested;

    public int TotalCount => IpipItemBank.ItemCount;

    /// <summary>Whether to show the intro's "finishing adds five more analyses" promise. The
    /// server pays that bonus once per device, so for anyone retaking it is not true — and it was
    /// being stated in bold regardless. See <see cref="Services.IProfileGrantStore"/>.</summary>
    public bool ShowsCompletionBonus => !grantStore.CompletionBonusSettled;

    /// <summary>True when some but not all items are answered — distinct from a fresh install
    /// (zero answered) and a finished test (<see cref="TotalCount"/> answered).</summary>
    public bool IsResuming => AnsweredCount > 0 && AnsweredCount < TotalCount;

    /// <summary>True once the test is finished and a profile has already been scored from it —
    /// the one condition under which it is safe to land on <c>ProfilePage</c> instead of this
    /// screen, since <c>ProfileViewModel.LoadAsync</c>'s precondition (all fifty items answered)
    /// is then guaranteed. Shared by the "Begin" / "View your profile" button and the Profile
    /// tab's own auto-navigation so the two never disagree about when it is safe to skip ahead.
    /// Always false while <see cref="RetakeRequested"/> is true, so an explicit "retake" intent
    /// always wins over an otherwise-complete profile.</summary>
    public bool ShouldShowProfile => !RetakeRequested && AnsweredCount >= TotalCount && HasExistingProfile;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var stored = await repository.LoadAnswersAsync(ct);
        AnsweredCount = stored.Responses.Count;

        var profile = await repository.LoadProfileAsync(ct);
        HasExistingProfile = profile.IsPresent;

        // ShowsCompletionBonus reads a device flag that something ELSE sets — ProfileViewModel,
        // the moment the server tells it the bonus is spent. Nothing about this view model changes
        // when that happens, and this page is a Shell tab root, so it is constructed once and its
        // bindings are evaluated once: without this the row kept promising the bonus for the rest
        // of the app's life, which is exactly what the device showed. LoadAsync runs on every
        // appearance, so re-reading it here is what makes the promise disappear.
        OnPropertyChanged(nameof(ShowsCompletionBonus));
    }

    /// <summary>Clears the fifty stored answers so the test can be retaken — the same
    /// <see cref="IProfileRepository.ClearAnswersAsync"/> call <see cref="ProfileViewModel.RetakeAsync"/>
    /// makes, not a second clearing path. Called only after <see cref="TestIntroPage"/>'s themed
    /// confirmation dialog has already been accepted.</summary>
    public Task RetakeAsync(CancellationToken ct = default) => repository.ClearAnswersAsync(ct);
}
