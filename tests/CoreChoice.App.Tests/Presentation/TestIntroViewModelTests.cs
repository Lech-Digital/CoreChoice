using CoreChoice.Domain;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class TestIntroViewModelTests
{
    [Fact]
    public async Task LoadAsync_OnAFreshInstall_ShouldReportNeitherResumingNorAnExistingProfile()
    {
        // Arrange
        var vm = new TestIntroViewModel(new FakeProfileRepository(), new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.AnsweredCount.Should().Be(0);
        vm.IsResuming.Should().BeFalse();
        vm.HasExistingProfile.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_WithSomeButNotAllItemsAnswered_ShouldReportResuming()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(Enumerable.Range(1, 12).Select(n => new KeyValuePair<int, int>(n, 3)));
        var vm = new TestIntroViewModel(repository, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.AnsweredCount.Should().Be(12);
        vm.IsResuming.Should().BeTrue();
        vm.HasExistingProfile.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_WhenAProfileAlreadyExists_ShouldReportAnExistingProfileAndNotResuming()
    {
        // Arrange — a finished test: every item answered, and the profile already scored.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(50), TraitScore.From(50), TraitScore.From(50),
            TraitScore.From(50), TraitScore.From(50)));
        var vm = new TestIntroViewModel(repository, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.HasExistingProfile.Should().BeTrue();
        vm.IsResuming.Should().BeFalse();
        vm.ShouldShowProfile.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_WithAllItemsAnsweredButNoProfileScoredYet_ShouldNotShowProfile()
    {
        // Arrange — every item answered but ProfileViewModel.LoadAsync has never run, so no
        // profile has been scored and saved yet. The Profile tab must still land on this screen,
        // never speculatively on ProfilePage.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        var vm = new TestIntroViewModel(repository, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.ShouldShowProfile.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_OnAFreshInstall_ShouldNotShowProfile()
    {
        // Arrange
        var vm = new TestIntroViewModel(new FakeProfileRepository(), new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.ShouldShowProfile.Should().BeFalse();
    }

    // ===== RetakeRequested — the "retake" intent carried from Settings =====

    [Fact]
    public async Task ShouldShowProfile_WhenRetakeIsRequestedWithACompletedProfile_ShouldBeFalse()
    {
        // Arrange — a finished test with a profile already scored, exactly the state that would
        // otherwise make ShouldShowProfile true and send this visit straight to ProfilePage.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(50), TraitScore.From(50), TraitScore.From(50),
            TraitScore.From(50), TraitScore.From(50)));
        var vm = new TestIntroViewModel(repository, new FakeProfileGrantStore());
        await vm.LoadAsync();

        // Act — the person explicitly asked to retake (Settings → onboarding → finish).
        vm.RetakeRequested = true;

        // Assert — retake intent must win over an otherwise-complete profile, so neither the
        // button label nor TestIntroPage.OnAppearing's auto-navigation shows the profile instead.
        vm.ShouldShowProfile.Should().BeFalse();
    }

    [Fact]
    public async Task ShouldShowProfile_WhenNotRequestingARetakeWithACompletedProfile_ShouldStillBeTrue()
    {
        // Arrange — the normal (non-retake) case must be completely unaffected: someone who lands
        // here with a finished profile and no retake intent still sees it, exactly as before.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(50), TraitScore.From(50), TraitScore.From(50),
            TraitScore.From(50), TraitScore.From(50)));
        var vm = new TestIntroViewModel(repository, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.RetakeRequested.Should().BeFalse();
        vm.ShouldShowProfile.Should().BeTrue();
    }

    [Fact]
    public async Task RetakeAsync_ShouldClearTheStoredAnswers()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        var vm = new TestIntroViewModel(repository, new FakeProfileGrantStore());

        // Act
        await vm.RetakeAsync();

        // Assert
        (await repository.LoadAnswersAsync()).Responses.Should().BeEmpty();
    }

    [Fact]
    public async Task RetakeAsync_ShouldLeaveTheExistingProfileInPlace()
    {
        // Arrange — same guarantee as ProfileViewModel.RetakeAsync: clearing answers must never
        // clear the scored profile, so an abandoned retake is not left with nothing.
        var repository = new FakeProfileRepository();
        var existing = new OceanProfile(
            TraitScore.From(70), TraitScore.From(60), TraitScore.From(50),
            TraitScore.From(40), TraitScore.From(30));
        await repository.SaveProfileAsync(existing);
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        var vm = new TestIntroViewModel(repository, new FakeProfileGrantStore());

        // Act
        await vm.RetakeAsync();

        // Assert
        (await repository.LoadProfileAsync()).Should().Be(existing);
    }

    // --- The completion bonus the intro promises. The server pays it once per device, so the
    // promise has to disappear once it is spent (see IProfileGrantStore). ---

    [Fact]
    public void ShowsCompletionBonus_WhenTheBonusHasNotBeenSettled_ShouldBeTrue()
    {
        // Arrange
        var grants = new FakeProfileGrantStore { CompletionBonusSettled = false };

        // Act
        var vm = new TestIntroViewModel(new FakeProfileRepository(), grants);

        // Assert
        vm.ShowsCompletionBonus.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_WhenTheBonusWasSettledAfterThisPageWasBuilt_ShouldRaiseChangeForIt()
    {
        // Arrange — the flag is set by ProfileViewModel, not here, and this page is a cached Shell
        // tab root: without a change notification the row keeps promising a spent bonus forever.
        var grants = new FakeProfileGrantStore { CompletionBonusSettled = false };
        var vm = new TestIntroViewModel(new FakeProfileRepository(), grants);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        grants.CompletionBonusSettled = true;

        // Act
        await vm.LoadAsync();

        // Assert
        raised.Should().Contain(nameof(TestIntroViewModel.ShowsCompletionBonus));
        vm.ShowsCompletionBonus.Should().BeFalse();
    }

    [Fact]
    public void ShowsCompletionBonus_WhenTheBonusHasAlreadyBeenSettled_ShouldBeFalse()
    {
        // Arrange
        var grants = new FakeProfileGrantStore { CompletionBonusSettled = true };

        // Act
        var vm = new TestIntroViewModel(new FakeProfileRepository(), grants);

        // Assert
        vm.ShowsCompletionBonus.Should().BeFalse();
    }
}
