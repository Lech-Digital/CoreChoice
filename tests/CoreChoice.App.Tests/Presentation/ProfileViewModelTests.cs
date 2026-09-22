using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.App.Tests.Presentation;

public class ProfileViewModelTests
{
    private static Dictionary<int, int> AllFiftyAnswered() =>
        IpipItemBank.Items.ToDictionary(i => i.Number, _ => 3);

    [Fact]
    public async Task LoadAsync_WhenNoProfileIsSavedYet_ShouldScoreFromAnswersAndSaveIt()
    {
        // Arrange — happy path: the test just finished, nothing scored yet.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ReturnsForAnyArgs(new GrantResult(true, 50, null));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.IsPresent.Should().BeTrue();
        vm.Summary.Should().NotBeEmpty();
        vm.Note.Should().NotBeEmpty();
        repository.SaveProfileCallCount.Should().Be(1);
        repository.SavedProfile.Should().Be(vm.Profile);
    }

    [Fact]
    public async Task LoadAsync_ShouldSplitTheTraitPassagesIntoTheTwoTiersWithoutMixingThem()
    {
        // Arrange — high openness, low conscientiousness, moderate extraversion, high
        // agreeableness, low neuroticism: three cells the research supports, two it does not.
        var repository = new FakeProfileRepository();
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(90), TraitScore.From(10), TraitScore.From(50),
            TraitScore.From(90), TraitScore.From(10)));
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ReturnsForAnyArgs(new GrantResult(false, 10, null));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert — the screen renders these as two headed groups, so an interpretive passage
        // leaking into the evidence list is the failure this guards against.
        vm.EvidencePassages.Select(p => p.Trait).Should().Equal(Trait.Openness, Trait.Conscientiousness);
        vm.InterpretedPassages.Select(p => p.Trait).Should()
            .Equal(Trait.Extraversion, Trait.Agreeableness, Trait.Neuroticism);
        vm.EvidencePassages.Should().OnlyContain(p => p.Tier == PassageTier.Established);
        vm.InterpretedPassages.Should().OnlyContain(p => p.Tier == PassageTier.Interpretation);
        vm.HasEvidencePassages.Should().BeTrue();
        vm.HasInterpretedPassages.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_ForAnEntirelyModerateProfile_ShouldShowNoEvidenceGroupAtAll()
    {
        // Arrange — nothing in the research describes mid-scorers, so the evidence group is empty
        // and the page hides its heading rather than standing it over nothing.
        var repository = new FakeProfileRepository();
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(50), TraitScore.From(50), TraitScore.From(50),
            TraitScore.From(50), TraitScore.From(50)));
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ReturnsForAnyArgs(new GrantResult(false, 10, null));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.EvidencePassages.Should().BeEmpty();
        vm.HasEvidencePassages.Should().BeFalse();
        vm.InterpretedPassages.Should().HaveCount(5);
        vm.HasInterpretedPassages.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_WhenAProfileIsAlreadySaved_ShouldNotRescoreOrResave()
    {
        // Arrange — a retake-free load: the profile already exists on disk.
        var repository = new FakeProfileRepository();
        var existing = new OceanProfile(
            TraitScore.From(70), TraitScore.From(60), TraitScore.From(50),
            TraitScore.From(40), TraitScore.From(30));
        await repository.SaveProfileAsync(existing);
        var saveCallsBefore = repository.SaveProfileCallCount;
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ReturnsForAnyArgs(new GrantResult(false, 50, "already-granted"));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.Should().Be(existing);
        repository.SaveProfileCallCount.Should().Be(saveCallsBefore);
    }

    [Fact]
    public async Task LoadAsync_WhenAnswersAreIncomplete_ShouldThrowIncompleteProfileExceptionRatherThanScorePartially()
    {
        // Arrange — this screen should only ever be reached at fifty of fifty; if it is not, the
        // failure must be loud rather than a plausible-looking, wrong profile.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Take(30).ToDictionary(i => i.Number, _ => 3));
        var ledger = Substitute.For<ICoinLedgerClient>();
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        Func<Task> act = async () => await vm.LoadAsync();

        // Assert
        await act.Should().ThrowAsync<IncompleteProfileException>();
        repository.SaveProfileCallCount.Should().Be(0);
    }

    [Fact]
    public async Task LoadAsync_WhenTheGrantCallThrows_ShouldStillRenderTheProfileWithNoGrantMessage()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ThrowsForAnyArgs(new HttpRequestException("offline"));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.IsPresent.Should().BeTrue();
        vm.GrantMessage.Should().BeNull();
    }

    [Fact]
    public async Task LoadAsync_WithALedgerThatThrowsOnEveryCall_ShouldStillScoreSaveAndExposeTheFreeResult()
    {
        // Arrange — the free-test invariant, proven with a stub that throws on every ledger
        // method (not just the one this view model happens to call today), so a future call added
        // here cannot silently reintroduce a paywall on a ten-minute result.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var vm = new ProfileViewModel(repository, new AlwaysThrowingCoinLedgerClient(), new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.IsPresent.Should().BeTrue();
        repository.SaveProfileCallCount.Should().Be(1);
        vm.GrantMessage.Should().BeNull();
    }

    public static TheoryData<Exception> LedgerFailures =>
    [
        new HttpRequestException("offline"),
        new MalformedAdvisorResponseException("the response body was not valid JSON"),
        new DecisionUnavailableException("The request timed out."),
        new TimeoutException("the socket gave up"),
        new InvalidOperationException("something nobody predicted"),
    ];

    [Theory]
    [MemberData(nameof(LedgerFailures))]
    public async Task LoadAsync_WhateverTheLedgerThrows_ShouldStillRenderTheFreeResult(Exception failure)
    {
        // Arrange — the free-test promise must not depend on WHICH failure the ledger produces.
        // Every prior test here threw HttpRequestException alone, so narrowing the catch to that
        // one type stayed green: the invariant was asserted for a single exception shape, which is
        // how a too-narrow catch survives. This repo has already shipped three of those.
        var repository = new FakeProfileRepository();
        foreach (var item in IpipItemBank.Items)
            await repository.SaveAnswerAsync(item.Number, 3);

        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ThrowsForAnyArgs(failure);
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.IsPresent.Should().BeTrue();
        vm.Summary.Should().NotBeNullOrWhiteSpace();
        vm.GrantMessage.Should().BeNull();
    }

    [Fact]
    public async Task LoadAsync_WhenTheCallerCancels_ShouldNotSwallowTheCancellation()
    {
        // Arrange — the inverse guard. The catch is filtered on !ct.IsCancellationRequested, so a
        // caller who navigates away gets a cancellation rather than a silently "successful" load.
        // Without this, "catch everything" would look identical to the correct implementation.
        var repository = new FakeProfileRepository();
        foreach (var item in IpipItemBank.Items)
            await repository.SaveAnswerAsync(item.Number, 3);

        var ledger = Substitute.For<ICoinLedgerClient>();
        using var cts = new CancellationTokenSource();
        ledger.ClaimProfileGrantAsync(default).ThrowsForAnyArgs(_ =>
        {
            cts.Cancel();
            return new OperationCanceledException(cts.Token);
        });
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        Func<Task> act = async () => await vm.LoadAsync(cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // ===== RetakeAsync =====

    [Fact]
    public async Task RetakeAsync_ShouldClearTheStoredAnswers()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var ledger = Substitute.For<ICoinLedgerClient>();
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.RetakeAsync();

        // Assert
        (await repository.LoadAnswersAsync()).Responses.Should().BeEmpty();
    }

    // ===== LoadAsync after a retake =====

    [Fact]
    public async Task LoadAsync_AfterACompletedRetake_ShouldRescoreFromTheNewAnswersAndReplaceTheStoredProfile()
    {
        // Arrange — a completed retake: the old profile is still on disk (RetakeAsync never
        // touches it), but a brand new, complete set of fifty answers has since been saved and
        // scores to a different profile. LoadAsync must treat the fresh answers as the source of
        // truth rather than short-circuiting on the presence of the old profile.
        var repository = new FakeProfileRepository();
        var oldProfile = new OceanProfile(
            TraitScore.From(70), TraitScore.From(60), TraitScore.From(50),
            TraitScore.From(40), TraitScore.From(30));
        await repository.SaveProfileAsync(oldProfile);
        repository.SeedAnswers(IpipItemBank.Items.ToDictionary(i => i.Number, _ => 1));
        var expectedRescored = IpipScoring.Score(IpipItemBank.Items.ToDictionary(i => i.Number, _ => 1));
        var saveCallsBefore = repository.SaveProfileCallCount;
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ReturnsForAnyArgs(new GrantResult(false, 50, "already-granted"));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.Should().Be(expectedRescored);
        vm.Profile.Should().NotBe(oldProfile);
        repository.SavedProfile.Should().Be(expectedRescored);
        repository.SaveProfileCallCount.Should().Be(saveCallsBefore + 1);
    }

    [Fact]
    public async Task LoadAsync_WhenARetakeIsAbandonedPartway_ShouldKeepTheOldProfileAndNotRescore()
    {
        // Arrange — a retake started but not finished: fewer than fifty answers are on disk, and
        // the previous profile must survive untouched, exactly as ClearAnswersAsync intends.
        var repository = new FakeProfileRepository();
        var oldProfile = new OceanProfile(
            TraitScore.From(70), TraitScore.From(60), TraitScore.From(50),
            TraitScore.From(40), TraitScore.From(30));
        await repository.SaveProfileAsync(oldProfile);
        repository.SeedAnswers(IpipItemBank.Items.Take(30).ToDictionary(i => i.Number, _ => 1));
        var saveCallsBefore = repository.SaveProfileCallCount;
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ReturnsForAnyArgs(new GrantResult(false, 50, "already-granted"));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.Should().Be(oldProfile);
        repository.SaveProfileCallCount.Should().Be(saveCallsBefore);
    }

    [Fact]
    public async Task LoadAsync_WhenTheStoredAnswersAlreadyScoreToTheStoredProfile_ShouldNotResave()
    {
        // Arrange — a plain reload (e.g. reopening the Profile page) with a complete answer set
        // that has already been scored and saved once. Scoring is deterministic, so re-scoring an
        // unchanged result must not write again.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var already = IpipScoring.Score(AllFiftyAnswered());
        await repository.SaveProfileAsync(already);
        var saveCallsBefore = repository.SaveProfileCallCount;
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(default).ReturnsForAnyArgs(new GrantResult(false, 50, "already-granted"));
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.Profile.Should().Be(already);
        repository.SaveProfileCallCount.Should().Be(saveCallsBefore);
    }

    [Fact]
    public async Task RetakeAsync_ShouldLeaveTheExistingProfileInPlace()
    {
        // Arrange — someone who abandons a retake before finishing the new fifty must not be left
        // with nothing: ClearAnswersAsync is specified to remove only the answers.
        var repository = new FakeProfileRepository();
        var existing = new OceanProfile(
            TraitScore.From(70), TraitScore.From(60), TraitScore.From(50),
            TraitScore.From(40), TraitScore.From(30));
        await repository.SaveProfileAsync(existing);
        repository.SeedAnswers(AllFiftyAnswered());
        var ledger = Substitute.For<ICoinLedgerClient>();
        var vm = new ProfileViewModel(repository, ledger, new FakeProfileGrantStore());

        // Act
        await vm.RetakeAsync();

        // Assert
        (await repository.LoadProfileAsync()).Should().Be(existing);
        repository.SavedProfile.Should().Be(existing);
    }

    // --- Recording that the once-per-device completion bonus is spent. This is the only moment
    // the app is told, so getting the condition wrong either keeps promising coins that will
    // never arrive, or silently withdraws a promise that is still good. ---

    [Fact]
    public async Task LoadAsync_WhenTheGrantIsAwarded_ShouldRecordTheBonusAsSettled()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(Arg.Any<CancellationToken>())
            .Returns(new GrantResult(true, 12, null));
        var grants = new FakeProfileGrantStore();
        var vm = new ProfileViewModel(repository, ledger, grants);

        // Act
        await vm.LoadAsync();

        // Assert
        grants.CompletionBonusSettled.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_WhenTheGrantWasAlreadyClaimed_ShouldRecordTheBonusAsSettled()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(Arg.Any<CancellationToken>())
            .Returns(new GrantResult(false, 7, "already-granted"));
        var grants = new FakeProfileGrantStore();
        var vm = new ProfileViewModel(repository, ledger, grants);

        // Act
        await vm.LoadAsync();

        // Assert
        grants.CompletionBonusSettled.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_WhenTheGrantIsRefusedForAnotherReason_ShouldLeaveTheBonusUnsettled()
    {
        // Arrange — an origin cap can stop applying later, so the promise is still good.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var ledger = Substitute.For<ICoinLedgerClient>();
        ledger.ClaimProfileGrantAsync(Arg.Any<CancellationToken>())
            .Returns(new GrantResult(false, 3, "origin-cap"));
        var grants = new FakeProfileGrantStore();
        var vm = new ProfileViewModel(repository, ledger, grants);

        // Act
        await vm.LoadAsync();

        // Assert
        grants.CompletionBonusSettled.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_WhenTheLedgerThrows_ShouldLeaveTheBonusUnsettled()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(AllFiftyAnswered());
        var grants = new FakeProfileGrantStore();
        var vm = new ProfileViewModel(repository, new AlwaysThrowingCoinLedgerClient(), grants);

        // Act
        await vm.LoadAsync();

        // Assert
        grants.CompletionBonusSettled.Should().BeFalse();
    }
}

/// <summary>In-memory <see cref="IProfileGrantStore"/> — the completion bonus is a device flag,
/// so a test needs to set it, read it back, and start from "not yet settled".</summary>
internal sealed class FakeProfileGrantStore : IProfileGrantStore
{
    public bool CompletionBonusSettled { get; set; }
}
