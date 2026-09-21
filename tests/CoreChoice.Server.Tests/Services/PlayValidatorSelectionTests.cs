using CoreChoice.Server.Services;
using FluentAssertions;

namespace CoreChoice.Server.Tests.Services;

public sealed class PlayValidatorSelectionTests
{
    [Fact]
    public void Select_InProductionWithNoKeyConfigured_ShouldThrowRatherThanRunUnvalidated()
    {
        // Arrange
        var options = new PlayOptions { ServiceAccountJsonPath = null };

        // Act
        var act = () => PlayValidatorSelection.Select(isProduction: true, options);

        // Assert — the whole point of the rule: a misconfigured production server must not boot.
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Play__ServiceAccountJsonPath*");
    }

    [Fact]
    public void Select_InProductionWithAKeyPathThatDoesNotExist_ShouldThrow()
    {
        // Arrange — a path that is set but unreadable is the likelier production failure: a
        // missing volume mount, not a missing setting.
        var options = new PlayOptions { ServiceAccountJsonPath = "/nonexistent/play.json" };

        // Act
        var act = () => PlayValidatorSelection.Select(isProduction: true, options);

        // Assert
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Select_OutsideProductionWithNoKey_ShouldChooseTheDevelopmentValidator()
    {
        // Arrange
        var options = new PlayOptions { ServiceAccountJsonPath = null };

        // Act
        var choice = PlayValidatorSelection.Select(isProduction: false, options);

        // Assert
        choice.Should().Be(PlayValidatorChoice.Development);
    }

    [Fact]
    public void Select_WithAReadableKeyFile_ShouldChooseGooglePlayEvenOutsideProduction()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"play-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{}");
        try
        {
            var options = new PlayOptions { ServiceAccountJsonPath = path };

            // Act
            var choice = PlayValidatorSelection.Select(isProduction: false, options);

            // Assert
            choice.Should().Be(PlayValidatorChoice.GooglePlay);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
