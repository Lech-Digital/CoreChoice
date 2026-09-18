using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.App.Tests.Presentation;

public class OnboardingViewModelTests
{
    private static OnboardingViewModel Build(IOnboardingStore? store = null) =>
        new(store ?? Substitute.For<IOnboardingStore>());

    [Fact]
    public void Current_OnCreation_ShouldBeTheFirstScreen()
    {
        // Arrange
        var vm = Build();

        // Act & Assert
        vm.CurrentIndex.Should().Be(0);
        vm.Current.Should().Be(OnboardingCopy.Screens[0]);
    }

    [Fact]
    public void Advance_ThroughEveryScreen_ShouldReachTheLastAndStop()
    {
        // Arrange
        var vm = Build();

        // Act
        for (var i = 0; i < 10; i++) vm.Advance();

        // Assert
        vm.CurrentIndex.Should().Be(OnboardingCopy.Screens.Count - 1);
        vm.IsLastScreen.Should().BeTrue();
    }

    [Fact]
    public void Skip_ShouldMarkOnboardingSeen()
    {
        // Arrange
        var store = Substitute.For<IOnboardingStore>();
        var vm = Build(store);

        // Act
        vm.Skip();

        // Assert
        store.Received().HasSeenOnboarding = true;
    }

    [Fact]
    public void Finish_ShouldMarkOnboardingSeen()
    {
        // Arrange
        var store = Substitute.For<IOnboardingStore>();
        var vm = Build(store);

        // Act
        vm.Finish();

        // Assert
        store.Received().HasSeenOnboarding = true;
    }

    [Fact]
    public void ProgressDots_ShouldMarkOnlyTheCurrentScreen()
    {
        // Arrange
        var vm = Build();

        // Act
        vm.Advance();

        // Assert
        vm.ProgressDots.Should().HaveCount(OnboardingCopy.Screens.Count);
        vm.ProgressDots.Where(d => d).Should().HaveCount(1);
        vm.ProgressDots[1].Should().BeTrue();
    }
}
