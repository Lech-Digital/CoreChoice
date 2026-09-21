using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class BackNavigationTests
{
    [Fact]
    public void Decide_WhenTheCurrentTabsStackCanPop_ShouldPopRegardlessOfWhichTabItIs()
    {
        // Arrange & Act
        var onPrimary = BackNavigation.Decide(canPopCurrentStack: true, isOnPrimaryTab: true);
        var onSecondary = BackNavigation.Decide(canPopCurrentStack: true, isOnPrimaryTab: false);

        // Assert — a pushed page always wins over which tab it happens to be pushed onto.
        onPrimary.Should().Be(BackNavigationAction.PopStack);
        onSecondary.Should().Be(BackNavigationAction.PopStack);
    }

    [Fact]
    public void Decide_AtTheRootOfANonPrimaryTabWithNothingToPop_ShouldReturnToThePrimaryTab()
    {
        // Arrange
        // Act
        var action = BackNavigation.Decide(canPopCurrentStack: false, isOnPrimaryTab: false);

        // Assert — Profile, Analyses and Settings never leave the person with no way out.
        action.Should().Be(BackNavigationAction.GoToPrimaryTab);
    }

    [Fact]
    public void Decide_AtTheRootOfThePrimaryTabWithNothingToPop_ShouldExitTheApp()
    {
        // Arrange
        // Act
        var action = BackNavigation.Decide(canPopCurrentStack: false, isOnPrimaryTab: true);

        // Assert — standard Android behaviour: back at the app's true home exits.
        action.Should().Be(BackNavigationAction.ExitApp);
    }

    [Fact]
    public void Decide_OnThePrimaryTabsConfirmSubStageWithNothingPushed_ShouldReturnToDescribe()
    {
        // Arrange — the Ask tab's Confirm/options screen is not a pushed page (it is the same
        // DilemmaPage toggling which half is visible), so canPopCurrentStack alone can never see
        // it. Before this case existed, back here fell straight through to ExitApp — the reported
        // defect: pressing system Back mid-question quit the app instead of returning to Describe.
        var action = BackNavigation.Decide(
            canPopCurrentStack: false, isOnPrimaryTab: true, isPrimaryTabShowingASubStage: true);

        // Assert
        action.Should().Be(BackNavigationAction.ReturnToDescribeStage);
    }

    [Fact]
    public void Decide_WithASubStageFlagOnANonPrimaryTab_ShouldStillGoToThePrimaryTab()
    {
        // Arrange — the sub-stage flag only means anything on the Ask tab itself; a stray true
        // here (there should never be one) must not leak into ExitApp/ReturnToDescribeStage logic
        // for a tab that is not even current.
        var action = BackNavigation.Decide(
            canPopCurrentStack: false, isOnPrimaryTab: false, isPrimaryTabShowingASubStage: true);

        // Assert
        action.Should().Be(BackNavigationAction.GoToPrimaryTab);
    }

    [Fact]
    public void Decide_WhenTheStackCanPopEvenOnTheConfirmSubStage_ShouldStillPopFirst()
    {
        // Arrange — a pushed page (e.g. the advisor picker, reached from Confirm) always wins:
        // back must close that page before it ever considers the sub-stage underneath it.
        var action = BackNavigation.Decide(
            canPopCurrentStack: true, isOnPrimaryTab: true, isPrimaryTabShowingASubStage: true);

        // Assert
        action.Should().Be(BackNavigationAction.PopStack);
    }
}
