using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Localization;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.App.Tests.Presentation;

public class SettingsViewModelTests
{
    private static SettingsViewModel BuildVm(
        IThemeStore? store = null, IProfileRepository? repository = null, ILanguageStore? languages = null)
    {
        store ??= Substitute.For<IThemeStore>();
        if (store.Current == default)
            store.Current.Returns(AppearanceChoice.Default);

        if (languages is null)
        {
            languages = Substitute.For<ILanguageStore>();
            languages.StoredCode.Returns(string.Empty);
        }

        return new SettingsViewModel(store, repository ?? new FakeProfileRepository(), languages);
    }

    [Fact]
    public void Constructor_WhenTheStoreAlreadyHoldsAChoice_ShouldExposeItAsSelected()
    {
        // Arrange
        var store = Substitute.For<IThemeStore>();
        store.Current.Returns(new AppearanceChoice(Palette.Still, ThemeMode.Light));

        // Act
        var vm = BuildVm(store);

        // Assert
        vm.SelectedPalette.Should().Be(Palette.Still);
        vm.SelectedMode.Should().Be(ThemeMode.Light);
    }

    [Fact]
    public void Select_Palette_ShouldPersistThroughTheThemeStore()
    {
        // Arrange
        var store = Substitute.For<IThemeStore>();
        store.Current.Returns(new AppearanceChoice(Palette.Considered, ThemeMode.Dark));
        var vm = BuildVm(store);

        // Act
        vm.Select(Palette.Composed);

        // Assert
        vm.SelectedPalette.Should().Be(Palette.Composed);
        store.Received(1).Set(new AppearanceChoice(Palette.Composed, ThemeMode.Dark));
    }

    [Fact]
    public void Select_Mode_ShouldPersistThroughTheThemeStore()
    {
        // Arrange
        var store = Substitute.For<IThemeStore>();
        store.Current.Returns(new AppearanceChoice(Palette.Considered, ThemeMode.Dark));
        var vm = BuildVm(store);

        // Act
        vm.Select(ThemeMode.System);

        // Assert
        vm.SelectedMode.Should().Be(ThemeMode.System);
        store.Received(1).Set(new AppearanceChoice(Palette.Considered, ThemeMode.System));
    }

    [Fact]
    public void Select_Mode_ShouldKeepTheAlreadyChosenPaletteRatherThanResettingIt()
    {
        // Arrange — choosing a mode must not silently discard an earlier palette choice.
        var store = Substitute.For<IThemeStore>();
        store.Current.Returns(new AppearanceChoice(Palette.Considered, ThemeMode.Dark));
        var vm = BuildVm(store);
        vm.Select(Palette.Still);

        // Act
        vm.Select(ThemeMode.Light);

        // Assert
        store.Received(1).Set(new AppearanceChoice(Palette.Still, ThemeMode.Light));
    }

    [Fact]
    public void Palettes_ShouldOfferConsideredComposedAndStillWithDistinctSwatchColours()
    {
        // Arrange
        var store = Substitute.For<IThemeStore>();
        store.Current.Returns(AppearanceChoice.Default);

        // Act
        var vm = BuildVm(store);

        // Assert
        vm.Palettes.Select(p => p.Value).Should().BeEquivalentTo(
            [Palette.Considered, Palette.Composed, Palette.Still], o => o.WithStrictOrdering());
        vm.Palettes.Select(p => p.GroundHex).Should().OnlyHaveUniqueItems();
        vm.Palettes.Select(p => p.AccentHex).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(Palette.Considered, "Clear and awake")]
    [InlineData(Palette.Composed, "Cool and quiet")]
    [InlineData(Palette.Still, "Soft and low-contrast")]
    public void Palettes_ShouldCarryTheApprovedCopyExactly(Palette palette, string expectedDescription)
    {
        // Arrange
        var store = Substitute.For<IThemeStore>();
        store.Current.Returns(AppearanceChoice.Default);

        // Act
        var vm = BuildVm(store);

        // Assert
        vm.Palettes.Single(p => p.Value == palette).Description.Should().Be(expectedDescription);
    }

    // ===== The onboarding/test entry, reflecting real progress =====

    [Fact]
    public async Task LoadAsync_OnAFreshInstall_ShouldLabelTheEntryTakeTheTest()
    {
        // Arrange
        var vm = BuildVm(repository: new FakeProfileRepository());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.OnboardingEntryLabel.Should().Be("Take the test");
    }

    [Fact]
    public async Task LoadAsync_WithSomeButNotAllItemsAnswered_ShouldLabelTheEntryResumeWithProgress()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(Enumerable.Range(1, 12).Select(n => new KeyValuePair<int, int>(n, 3)));
        var vm = BuildVm(repository: repository);

        // Act
        await vm.LoadAsync();

        // Assert
        vm.OnboardingEntryLabel.Should().Be($"Resume · 12 of {IpipItemBank.ItemCount}");
    }

    [Fact]
    public async Task LoadAsync_WhenAProfileAlreadyExists_ShouldLabelTheEntryRetake()
    {
        // Arrange — a finished test with a profile already scored from it.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(50), TraitScore.From(50), TraitScore.From(50),
            TraitScore.From(50), TraitScore.From(50)));
        var vm = BuildVm(repository: repository);

        // Act
        await vm.LoadAsync();

        // Assert
        vm.OnboardingEntryLabel.Should().Be("Retake the test");
    }

    // ===== HasCompletedProfile — whether re-entering onboarding carries retake intent =====

    [Fact]
    public async Task LoadAsync_WhenAProfileAlreadyExists_ShouldReportHasCompletedProfile()
    {
        // Arrange — SettingsPage.OnOnboardingEntryTapped reads this, before onboarding opens, to
        // decide whether finishing it should hand TestIntroPage retake intent.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(50), TraitScore.From(50), TraitScore.From(50),
            TraitScore.From(50), TraitScore.From(50)));
        var vm = BuildVm(repository: repository);

        // Act
        await vm.LoadAsync();

        // Assert
        vm.HasCompletedProfile.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public async Task LoadAsync_WithNoProfileScoredYet_ShouldReportHasCompletedProfileFalse(int answeredCount)
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(Enumerable.Range(1, answeredCount).Select(n => new KeyValuePair<int, int>(n, 3)));
        var vm = BuildVm(repository: repository);

        // Act
        await vm.LoadAsync();

        // Assert
        vm.HasCompletedProfile.Should().BeFalse();
    }

    [Fact]
    public void Constructor_ShouldMarkTheStoredLanguage()
    {
        // Arrange
        var languages = Substitute.For<ILanguageStore>();
        languages.StoredCode.Returns("pl");

        // Act
        var vm = BuildVm(languages: languages);

        // Assert
        vm.IsLanguagePolish.Should().BeTrue();
        vm.IsLanguageEnglish.Should().BeFalse();
        vm.IsLanguageSystem.Should().BeFalse();
    }

    [Fact]
    public void Constructor_WithNothingStored_ShouldMarkSystem()
    {
        var vm = BuildVm();

        vm.IsLanguageSystem.Should().BeTrue();
    }

    [Fact]
    public void SelectLanguage_ShouldPersistThroughTheLanguageStoreAndMoveTheMark()
    {
        // Arrange
        var languages = Substitute.For<ILanguageStore>();
        languages.StoredCode.Returns(string.Empty);
        var vm = BuildVm(languages: languages);

        // Act
        vm.SelectLanguage("pl");

        // Assert
        languages.Received(1).Set("pl");
        vm.IsLanguagePolish.Should().BeTrue();
        vm.IsLanguageSystem.Should().BeFalse();
    }

    [Fact]
    public void SelectLanguage_TheSameChoiceAgain_ShouldNotRebuildAnything()
    {
        var languages = Substitute.For<ILanguageStore>();
        languages.StoredCode.Returns("en");
        var vm = BuildVm(languages: languages);

        vm.SelectLanguage("en");

        languages.DidNotReceive().Set(Arg.Any<string>());
    }

    [Fact]
    public void Palettes_InPolish_ShouldUsePolishNames()
    {
        using (Lang.Use("pl"))
        {
            var vm = BuildVm();

            vm.Palettes.Select(p => p.Name).Should().Equal("Rozważna", "Opanowana", "Wyciszona");
        }
    }
}
