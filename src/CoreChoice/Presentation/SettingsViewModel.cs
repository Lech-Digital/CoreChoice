using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Services;
using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>One row on the appearance screen: a palette's name, its one-line description (copy
/// approved verbatim — see <see cref="SettingsViewModel.Palettes"/>), and the two reference
/// colours its swatch shows. <see cref="GroundHex"/> and <see cref="AccentHex"/> are fixed
/// preview colours for that palette's dark form regardless of the mode currently in effect — the
/// swatch's job is to show what each palette looks like, not to follow the very choice it is
/// offering to make.</summary>
public sealed record PaletteOption(Palette Value, string Name, string Description, string GroundHex, string AccentHex);

/// <summary>
/// Backs the appearance screen (artboard 9 · "Appearance") — the only place in the app a palette
/// or light/dark/system choice can be made. No MAUI type appears anywhere in this file:
/// <c>CoreChoice.App.Tests</c> links it in by source, same discipline as every other view model in
/// this app (see <c>PresentationMath.cs</c>'s doc comment). <see cref="ThemeService"/> itself uses
/// MAUI types throughout (<c>Preferences</c>, <c>Application.Current</c>), so this view model
/// depends on <see cref="IThemeStore"/>, its MAUI-free surface, instead.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IThemeStore _themeStore;
    private readonly IProfileRepository _repository;
    private readonly ILanguageStore _languageStore;

    /// <summary>The three palettes offered today, in display order. Copy is approved verbatim;
    /// the hex pair is each palette's own dark-form ground and accent, used only to paint its
    /// swatch — see <see cref="PaletteOption"/>'s own doc.</summary>
    public IReadOnlyList<PaletteOption> Palettes { get; } =
    [
        new(Palette.Considered, Lang.Pick("Considered", "Rozważna"), Lang.Pick("Clear and awake", "Wyraźna i rześka"), "#0A0D0D", "#4FD1C5"),
        new(Palette.Composed, Lang.Pick("Composed", "Opanowana"), Lang.Pick("Cool and quiet", "Chłodna i spokojna"), "#0E1114", "#82A9DC"),
        new(Palette.Still, Lang.Pick("Still", "Wyciszona"), Lang.Pick("Soft and low-contrast", "Miękka, o niskim kontraście"), "#101017", "#B7A6E9"),
    ];

    // Named accessors rather than indexer bindings ("Palettes[0]") on the page: this project
    // compiles XAML bindings ahead of time (MauiXamlInflator=SourceGen), and an indexer path is
    // exactly the kind of binding that fails silently at runtime rather than at build time — the
    // one failure mode this app cannot afford to risk on a screen with no device to catch it on.
    public PaletteOption ConsideredOption => Palettes[0];
    public PaletteOption ComposedOption => Palettes[1];
    public PaletteOption StillOption => Palettes[2];

    [ObservableProperty]
    private Palette selectedPalette;

    [ObservableProperty]
    private ThemeMode selectedMode;

    /// <summary>The stored language choice: "" (follow the phone), "en" or "pl".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLanguageSystem), nameof(IsLanguageEnglish), nameof(IsLanguagePolish))]
    private string selectedLanguage;

    public bool IsLanguageSystem => SelectedLanguage.Length == 0;
    public bool IsLanguageEnglish => SelectedLanguage == "en";
    public bool IsLanguagePolish => SelectedLanguage == "pl";

    /// <summary>The label for the row that opens onboarding back up — "Take the test" with
    /// nothing answered, "Resume · N of Total" partway through, "Retake the test" once a profile
    /// has been scored. Set from <see cref="OnboardingCopy.StartTestAction"/> until
    /// <see cref="LoadAsync"/> resolves the real state, so the row never flashes a wrong label
    /// even for the instant before that finishes.</summary>
    [ObservableProperty]
    private string onboardingEntryLabel = OnboardingCopy.StartTestAction;

    /// <summary>True exactly when <see cref="OnboardingEntryLabel"/> reads "Retake the test" —
    /// a profile has already been scored. <see cref="SettingsPage.OnOnboardingEntryTapped"/> reads
    /// this before opening onboarding, to know whether finishing it should carry retake intent
    /// through to <c>TestIntroPage</c> (see <see cref="OnboardingCompletionRouting"/>'s own doc for
    /// the rest of that hand-off).</summary>
    [ObservableProperty]
    private bool hasCompletedProfile;

    /// <summary>Reads whatever <paramref name="themeStore"/> already holds, so the screen opens
    /// with the correct row and mode already marked — never a blank or default-looking picker for
    /// someone who chose something else last time.</summary>
    public SettingsViewModel(IThemeStore themeStore, IProfileRepository repository, ILanguageStore languageStore)
    {
        _themeStore = themeStore;
        _repository = repository;
        _languageStore = languageStore;
        selectedLanguage = languageStore.StoredCode;
        selectedPalette = themeStore.Current.Palette;
        selectedMode = themeStore.Current.Mode;
    }

    /// <summary>Chooses a palette, keeping the current mode, and persists it immediately through
    /// <see cref="IThemeStore.Set"/> — which is also what applies it to every screen already on
    /// the navigation stack, not just this one.</summary>
    public void Select(Palette palette)
    {
        SelectedPalette = palette;
        _themeStore.Set(new AppearanceChoice(palette, SelectedMode));
    }

    /// <summary>Chooses a mode, keeping the current palette, and persists it the same way.</summary>
    public void Select(ThemeMode mode)
    {
        SelectedMode = mode;
        _themeStore.Set(new AppearanceChoice(SelectedPalette, mode));
    }

    /// <summary>Chooses the app's language ("" follows the phone). The store rebuilds every
    /// screen in it, so nothing else here needs to change.</summary>
    public void SelectLanguage(string code)
    {
        if (code == SelectedLanguage) return;
        SelectedLanguage = code;
        _languageStore.Set(code);
    }

    /// <summary>
    /// Loads the test's real progress and recomputes <see cref="OnboardingEntryLabel"/> from it —
    /// the same three numbers <see cref="TestIntroViewModel.LoadAsync"/> already reads, via the
    /// shared <see cref="TestProgressLabel"/> composer rather than a second copy of that decision.
    /// Called once, from the page's own <c>OnAppearing</c>.
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        var answers = await _repository.LoadAnswersAsync(ct);
        var profile = await _repository.LoadProfileAsync(ct);
        OnboardingEntryLabel = TestProgressLabel.For(answers.Responses.Count, IpipItemBank.ItemCount, profile.IsPresent);
        HasCompletedProfile = profile.IsPresent;
    }
}
