using Microsoft.Data.Sqlite;
using CoreChoice.Application;
using CoreChoice.Data;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.App.Tests.Presentation;

public class TestViewModelTests
{
    [Fact]
    public async Task LoadAsync_OnAFreshInstall_ShouldReturnTheFirstThreeItemsWithNullResponses()
    {
        // Arrange
        var vm = new TestViewModel(new FakeProfileRepository());

        // Act
        await vm.LoadAsync();

        // Assert
        vm.CurrentPage.Should().HaveCount(3);
        vm.CurrentPage.Select(i => i.Number).Should().Equal(1, 2, 3);
        vm.CurrentPage.Should().OnlyContain(i => i.Response == null);
        vm.AnsweredCount.Should().Be(0);
    }

    [Fact]
    public async Task AnswerAsync_ShouldPersistTheAnswerThroughTheRepository()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        var vm = new TestViewModel(repository);
        await vm.LoadAsync();

        // Act
        await vm.AnswerAsync(1, 4);

        // Assert — the repository, not just the view model's in-memory state, holds the answer.
        var stored = await repository.LoadAnswersAsync();
        stored.Responses.Should().ContainKey(1).WhoseValue.Should().Be(4);
    }

    [Fact]
    public async Task LoadAsync_WhenSomeItemsAreAlreadyAnswered_ShouldSkipThemOnCurrentPage()
    {
        // Arrange — items 1 and 2 were answered in an earlier session.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers([new(1, 3), new(2, 5)]);
        var vm = new TestViewModel(repository);

        // Act
        await vm.LoadAsync();

        // Assert
        vm.CurrentPage.Select(i => i.Number).Should().Equal(3, 4, 5);
    }

    [Fact]
    public async Task LoadAsync_ShouldReportAnsweredCountFromStorageNotFromThisSession()
    {
        // Arrange — five answers already on disk before this view model ever ran.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(Enumerable.Range(1, 5).Select(n => new KeyValuePair<int, int>(n, 3)));
        var vm = new TestViewModel(repository);

        // Act
        await vm.LoadAsync();

        // Assert
        vm.AnsweredCount.Should().Be(5);
    }

    [Fact]
    public async Task AdvanceAsync_ShouldReturnFalseUntilAllFiftyAreAnswered_AndTrueAtFifty()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        var vm = new TestViewModel(repository);
        await vm.LoadAsync();

        // Act / Assert — answer every item three at a time, checking AdvanceAsync after each trio.
        // Bounded deliberately. If the page ever stops advancing — the skip-answered filter
        // regressing is the realistic way — an unbounded loop here spins forever and the suite
        // reports a CI timeout instead of a failed assertion, which is no signal at all.
        var maxPages = IpipItemBank.ItemCount;   // far above the 17 pages fifty items can fill
        var results = new List<bool>();
        while (vm.CurrentPage.Count > 0)
        {
            foreach (var item in vm.CurrentPage.ToList())
                await vm.AnswerAsync(item.Number, 3);

            results.Add(await vm.AdvanceAsync());

            results.Count.Should().BeLessThan(maxPages,
                "the page must keep advancing; if it stops, fail here rather than hang");
        }

        results.Take(results.Count - 1).Should().OnlyContain(r => r == false);
        results[^1].Should().BeTrue();
        vm.AnsweredCount.Should().Be(IpipItemBank.ItemCount);
    }

    // ===== Back navigation =====

    [Fact]
    public async Task LoadAsync_OnTheFirstPage_ShouldReportCanGoBackAsFalse()
    {
        // Arrange / Act — the first page has nothing behind it; the page must hide the control
        // rather than show a dead one.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();

        // Assert
        vm.CanGoBack.Should().BeFalse();
    }

    [Fact]
    public async Task BackAsync_AfterAdvancingPastTheFirstPage_ShouldReportCanGoBackAsTrue()
    {
        // Arrange
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        foreach (var item in vm.CurrentPage.ToList())
            await vm.AnswerAsync(item.Number, 3);
        await vm.AdvanceAsync();

        // Assert
        vm.CanGoBack.Should().BeTrue();
    }

    [Fact]
    public async Task BackAsync_FromTheSecondPage_ShouldShowTheFirstThreeItemsWithTheirStoredAnswers()
    {
        // Arrange — answer page one (1, 2, 3), advance to page two (4, 5, 6).
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        await vm.AnswerAsync(1, 5);
        await vm.AnswerAsync(2, 4);
        await vm.AnswerAsync(3, 1);
        await vm.AdvanceAsync();

        // Act
        await vm.BackAsync();

        // Assert — the earlier answers are shown, not blanked out, so they can be corrected.
        vm.CurrentPage.Select(i => i.Number).Should().Equal(1, 2, 3);
        vm.CurrentPage.Select(i => i.Response).Should().Equal(5, 4, 1);
        vm.CanGoBack.Should().BeFalse();
    }

    [Fact]
    public async Task BackAsync_OnTheFirstPage_ShouldDoNothing()
    {
        // Arrange
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        var before = vm.CurrentPage;

        // Act
        await vm.BackAsync();

        // Assert
        vm.CurrentPage.Should().Equal(before);
        vm.CanGoBack.Should().BeFalse();
    }

    [Fact]
    public async Task BackAsync_ThenAnsweringDifferently_ShouldOverwriteTheStoredAnswerWithoutLosingLaterOnes()
    {
        // Arrange — finish pages one and two, so item 4 (page two) carries a real answer further
        // forward than the page being corrected.
        var repository = new FakeProfileRepository();
        var vm = new TestViewModel(repository);
        await vm.LoadAsync();
        await vm.AnswerAsync(1, 5);
        await vm.AnswerAsync(2, 4);
        await vm.AnswerAsync(3, 1);
        await vm.AdvanceAsync();
        await vm.AnswerAsync(4, 2);
        await vm.AnswerAsync(5, 2);
        await vm.AnswerAsync(6, 2);

        // Act — go back to page one and correct a mis-tap on item 1.
        await vm.BackAsync();
        await vm.AnswerAsync(1, 2);

        // Assert — item 1 changed, item 4 (further forward) is untouched.
        var stored = await repository.LoadAnswersAsync();
        stored.Responses[1].Should().Be(2);
        stored.Responses[4].Should().Be(2);
        stored.Responses.Should().HaveCount(6);
    }

    [Fact]
    public async Task AdvanceAsync_AfterGoingBack_ShouldStepToTheNextPageRatherThanJumpingToTheFrontier()
    {
        // Arrange — complete three pages, then go back to page one.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 1: 1-3
        await vm.AdvanceAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 2: 4-6
        await vm.AdvanceAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 3: 7-9
        await vm.AdvanceAsync();                                                            // now on page 4 (10-12)

        await vm.BackAsync(); // page 3 (7-9)
        await vm.BackAsync(); // page 2 (4-6)
        vm.CurrentPage.Select(i => i.Number).Should().Equal(4, 5, 6);

        // Act — one step forward from page two.
        await vm.AdvanceAsync();

        // Assert — lands on page three, not back on the unanswered frontier (page four).
        vm.CurrentPage.Select(i => i.Number).Should().Equal(7, 8, 9);
        vm.CurrentPage.Should().OnlyContain(i => i.Response == 3);
    }

    [Fact]
    public async Task AdvanceAsync_SteppingAllTheWayForwardFromABackVisitedPage_ShouldReachTheRealFrontier()
    {
        // Arrange — complete two pages, go back to the first, then advance twice.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 1: 1-3
        await vm.AdvanceAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 2: 4-6
        await vm.AdvanceAsync();                                                            // page 3 (7-9), unanswered

        await vm.BackAsync(); // page 2
        await vm.BackAsync(); // page 1

        // Act — advance twice: page 1 -> page 2 -> the real frontier, page 3.
        await vm.AdvanceAsync();
        await vm.AdvanceAsync();

        // Assert
        vm.CurrentPage.Select(i => i.Number).Should().Equal(7, 8, 9);
        vm.CurrentPage.Should().OnlyContain(i => i.Response == null);
        vm.CanGoBack.Should().BeTrue();
    }

    [Fact]
    public async Task DisplayPosition_OnTheFrontierPage_ShouldMatchAnsweredCount()
    {
        // Arrange — complete two pages; the frontier (page three, items 7-9) is now showing.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 1: 1-3
        await vm.AdvanceAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 2: 4-6
        await vm.AdvanceAsync();

        // Assert — the two remain interchangeable for forward-only use, the case every earlier
        // round's testing already covered.
        vm.DisplayPosition.Should().Be(6);
        vm.AnsweredCount.Should().Be(6);
    }

    [Fact]
    public async Task DisplayPosition_AfterGoingBackToAnEarlierPage_ShouldReportThatPageNotTheFrontier()
    {
        // Arrange — complete two pages (now on the page-three frontier, DisplayPosition 6), then
        // go back to page one. This is the reported defect: the header read "7 of 50" while items
        // 1-3 were what was actually on screen.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 1: 1-3
        await vm.AdvanceAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 2: 4-6
        await vm.AdvanceAsync();

        // Act
        await vm.BackAsync(); // page 2 (4-6)
        await vm.BackAsync(); // page 1 (1-3)

        // Assert — DisplayPosition follows the page on screen; AnsweredCount does not move at all
        // (nothing was un-answered), which is exactly why the header cannot keep using it.
        vm.CurrentPage.Select(i => i.Number).Should().Equal(1, 2, 3);
        vm.DisplayPosition.Should().Be(0);
        vm.AnsweredCount.Should().Be(6);
    }

    [Fact]
    public async Task DisplayPosition_AfterGoingBackThenForwardAgain_ShouldReportTheIntermediatePageNotTheFurthestReached()
    {
        // Arrange — complete three pages (frontier: page four, DisplayPosition 9), rewind to page
        // one, then step forward exactly once.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 1: 1-3
        await vm.AdvanceAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 2: 4-6
        await vm.AdvanceAsync();
        foreach (var item in vm.CurrentPage.ToList()) await vm.AnswerAsync(item.Number, 3); // page 3: 7-9
        await vm.AdvanceAsync();                                                            // frontier: page 4

        await vm.BackAsync(); // page 3
        await vm.BackAsync(); // page 2
        await vm.BackAsync(); // page 1

        // Act — one step forward from page one.
        await vm.AdvanceAsync();

        // Assert — lands on page two (DisplayPosition 3), not the furthest page ever reached.
        vm.CurrentPage.Select(i => i.Number).Should().Equal(4, 5, 6);
        vm.DisplayPosition.Should().Be(3);
    }

    [Fact]
    public async Task DisplayPosition_OnceEveryItemIsAnswered_ShouldBeCappedAtTheTotal()
    {
        // Arrange — answer all fifty items, three (or two, on the last page) at a time.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();
        while (true)
        {
            foreach (var item in vm.CurrentPage.ToList())
                await vm.AnswerAsync(item.Number, 3);
            if (await vm.AdvanceAsync())
                break;
        }

        // Assert — PageIndex * PageSize would otherwise read 51 (17 pages * 3), past the 50 total.
        vm.DisplayPosition.Should().Be(50);
    }

    [Fact]
    public void Scoring_AnIncompleteSetOfResponses_ShouldThrowIncompleteProfileExceptionRatherThanScoreIt()
    {
        // Arrange — forty-nine of fifty answered. The view model relies on this guard: it never
        // attempts to interpret a partial set as a real, if smaller, profile.
        var responses = IpipItemBank.Items.Take(49).ToDictionary(i => i.Number, _ => 3);

        // Act
        var act = () => IpipScoring.Score(responses);

        // Assert
        act.Should().Throw<IncompleteProfileException>().Which.Answered.Should().Be(49);
    }

    [Fact]
    public async Task CanAdvance_WithThePageOnlyPartlyAnswered_ShouldBeFalse()
    {
        // Arrange — the "Next three" control binds to this. If it went true on the first tap, a
        // person could skip two items and reach the end with an unanswerable set.
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();

        // Act — one of the three.
        await vm.AnswerAsync(vm.CurrentPage[0].Number, 3);

        // Assert
        vm.CanAdvance.Should().BeFalse();
    }

    [Fact]
    public async Task CanAdvance_WithEveryItemOnThePageAnswered_ShouldBeTrue()
    {
        // Arrange
        var vm = new TestViewModel(new FakeProfileRepository());
        await vm.LoadAsync();

        // Act
        foreach (var item in vm.CurrentPage.ToList())
            await vm.AnswerAsync(item.Number, 3);

        // Assert
        vm.CanAdvance.Should().BeTrue();
    }

    [Fact]
    public async Task CanAdvance_WithNoItemsLeft_ShouldBeFalse()
    {
        // Arrange — an empty page is the finished state, not an advanceable one.
        var repository = new FakeProfileRepository();
        foreach (var item in IpipItemBank.Items)
            await repository.SaveAnswerAsync(item.Number, 3);
        var vm = new TestViewModel(repository);

        // Act
        await vm.LoadAsync();

        // Assert
        vm.CurrentPage.Should().BeEmpty();
        vm.CanAdvance.Should().BeFalse();
    }

    [Fact]
    public async Task Resume_AfterTwelveAnswersAndAFullRestart_ShouldLandOnItemThirteenWithThePreviousTwelveIntact()
    {
        // Arrange — a REAL file-backed SQLite database, not ":memory:": an in-memory connection
        // drops its schema the moment it is closed, so it cannot express "the app was force-stopped
        // and everything, including the connection, went away and came back." This is the single
        // behaviour that decides whether a low-conscientiousness user ever finishes the test.
        var dbPath = Path.Combine(Path.GetTempPath(), $"corechoice-resume-{Guid.NewGuid():N}.db");
        try
        {
            {
                await using var firstFactory = new FileBackedContextFactory(dbPath);
                IDbContextFactory<LocalDbContext> firstFactoryPort = firstFactory;
                await using (var db = await firstFactoryPort.CreateDbContextAsync())
                    await db.Database.EnsureCreatedAsync();

                var firstRepository = new SqliteProfileRepository(firstFactory);
                var firstViewModel = new TestViewModel(firstRepository);
                await firstViewModel.LoadAsync();

                for (var number = 1; number <= 12; number++)
                    await firstViewModel.AnswerAsync(number, 3);

                // Everything — the view model, the repository, and the context factory holding the
                // connection — is torn down here, mirroring a force-stopped app.
            }

            // Act — a brand-new view model, repository, and context factory over the same file.
            await using var secondFactory = new FileBackedContextFactory(dbPath);
            var secondRepository = new SqliteProfileRepository(secondFactory);
            var secondViewModel = new TestViewModel(secondRepository);
            await secondViewModel.LoadAsync();

            // Assert
            secondViewModel.AnsweredCount.Should().Be(12);
            secondViewModel.CurrentPage.Select(i => i.Number).Should().Equal(13, 14, 15);

            var stored = await secondRepository.LoadAnswersAsync();
            stored.Responses.Should().HaveCount(12);
            for (var number = 1; number <= 12; number++)
                stored.Responses.Should().ContainKey(number).WhoseValue.Should().Be(3);
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task Resume_WhenTheDatabaseFileIsDeletedBetweenRuns_ShouldNotStillReportTheAnswers()
    {
        // Arrange — a guard on the fixture, not on the app. The resume test above is only
        // meaningful if losing the file actually loses the data; with connection pooling left on it
        // did not, and the resume test passed with the file deleted. If this ever goes green again,
        // the resume test has stopped proving persistence.
        var dbPath = Path.Combine(Path.GetTempPath(), $"corechoice-resume-guard-{Guid.NewGuid():N}.db");
        try
        {
            {
                await using var firstFactory = new FileBackedContextFactory(dbPath);
                IDbContextFactory<LocalDbContext> port = firstFactory;
                await using (var db = await port.CreateDbContextAsync())
                    await db.Database.EnsureCreatedAsync();

                var repository = new SqliteProfileRepository(firstFactory);
                var viewModel = new TestViewModel(repository);
                await viewModel.LoadAsync();
                for (var number = 1; number <= 12; number++)
                    await viewModel.AnswerAsync(number, 3);
            }

            File.Delete(dbPath);

            // Act
            await using var secondFactory = new FileBackedContextFactory(dbPath);
            var secondViewModel = new TestViewModel(new SqliteProfileRepository(secondFactory));
            Func<Task> act = async () => await secondViewModel.LoadAsync();

            // Assert — either it throws because the schema is gone, or it comes back empty. What it
            // must never do is report the twelve answers that were deleted with the file.
            try
            {
                await act();
                secondViewModel.AnsweredCount.Should().Be(0,
                    "the answers went away with the file; reporting them means a pooled connection "
                    + "is still serving the old inode and the resume test is vacuous");
            }
            catch (SqliteException)
            {
                // The schema went with the file. Equally good evidence.
            }
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    /// <summary>
    /// A real <see cref="IDbContextFactory{TContext}"/> over a file path, with connection pooling
    /// OFF. Pooling defeats the whole point of this fixture: Microsoft.Data.Sqlite pools native
    /// connections by connection string, so a "restarted" factory silently receives a pooled handle
    /// still attached to the original inode. The test then passes even if the database file has
    /// been deleted outright — proving nothing about persistence, which is all it exists to prove.
    /// Disposing also clears the pool, so nothing leaks into the next test.
    /// </summary>
    private sealed class FileBackedContextFactory(string dbPath) : IDbContextFactory<LocalDbContext>, IAsyncDisposable
    {
        private readonly string _connectionString = $"Filename={dbPath};Pooling=False";

        private DbContextOptions<LocalDbContext> Options =>
            new DbContextOptionsBuilder<LocalDbContext>().UseSqlite(_connectionString).Options;

        public LocalDbContext CreateDbContext() => new(Options);

        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearPool(new SqliteConnection(_connectionString));
            return ValueTask.CompletedTask;
        }
    }
}
