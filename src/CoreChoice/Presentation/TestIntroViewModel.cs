using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Application;
using CoreChoice.Domain;

namespace CoreChoice.Presentation;

/// <summary>
/// Backs the screen shown before the test starts. Its only job is telling a first-timer from
/// someone resuming a partly answered test or retaking a finished one — the copy and the "start"
/// control that react to that are the page's concern, not this view model's.
/// </summary>
public sealed partial class TestIntroViewModel(IProfileRepository repository) : ObservableObject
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
    }

    /// <summary>Clears the fifty stored answers so the test can be retaken — the same
    /// <see cref="IProfileRepository.ClearAnswersAsync"/> call <see cref="ProfileViewModel.RetakeAsync"/>
    /// makes, not a second clearing path. Called only after <see cref="TestIntroPage"/>'s themed
    /// confirmation dialog has already been accepted.</summary>
    public Task RetakeAsync(CancellationToken ct = default) => repository.ClearAnswersAsync(ct);
}
