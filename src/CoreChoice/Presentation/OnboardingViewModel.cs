using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Services;

namespace CoreChoice.Presentation;

/// <summary>
/// Backs the four-screen onboarding shell shown on first launch. No MAUI type appears anywhere in
/// this file: <c>CoreChoice.App.Tests</c> links it in by source, same discipline as
/// <see cref="SettingsViewModel"/>. It depends on <see cref="IOnboardingStore"/> rather than
/// <c>Preferences</c> directly, for the same reason <see cref="SettingsViewModel"/> depends on
/// <see cref="IThemeStore"/> rather than <see cref="ThemeService"/>.
/// </summary>
public sealed partial class OnboardingViewModel : ObservableObject
{
    private readonly IOnboardingStore _store;

    [ObservableProperty]
    private int currentIndex;

    public OnboardingViewModel(IOnboardingStore store)
    {
        _store = store;
    }

    /// <summary>The screen currently on display.</summary>
    public OnboardingScreen Current => OnboardingCopy.Screens[CurrentIndex];

    /// <summary>True once the last screen is reached, so the page can swap "Next" for
    /// "Take the test".</summary>
    public bool IsLastScreen => CurrentIndex == OnboardingCopy.Screens.Count - 1;

    /// <summary>One entry per screen; true for whichever one is current.</summary>
    public IReadOnlyList<bool> ProgressDots =>
        Enumerable.Range(0, OnboardingCopy.Screens.Count)
            .Select(i => i == CurrentIndex)
            .ToList();

    /// <summary>Keeps every computed property in step with <see cref="CurrentIndex"/> — the
    /// generated setter for an <see cref="ObservableProperty"/> only raises change notification
    /// for the property itself, not for values derived from it.</summary>
    partial void OnCurrentIndexChanged(int value)
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(IsLastScreen));
        OnPropertyChanged(nameof(ProgressDots));
    }

    /// <summary>Moves to the next screen, clamping at the last one rather than throwing — so a
    /// stray extra tap on the final screen is harmless.</summary>
    public void Advance()
    {
        if (CurrentIndex < OnboardingCopy.Screens.Count - 1)
            CurrentIndex++;
    }

    /// <summary>Leaves onboarding early, from any screen. Marks it seen so it never shows again.</summary>
    public void Skip() => _store.HasSeenOnboarding = true;

    /// <summary>Completes onboarding from the last screen. Marks it seen so it never shows again.</summary>
    public void Finish() => _store.HasSeenOnboarding = true;
}
