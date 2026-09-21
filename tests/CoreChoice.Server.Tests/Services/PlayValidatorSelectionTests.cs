using CoreChoice.Server.Services;
using FluentAssertions;

namespace CoreChoice.Server.Tests.Services;

public sealed class PlayValidatorSelectionTests
{
    [Fact]
    public void PlayOptions_ByDefault_ShouldNotAllowTheDevValidator()
    {
        // This default IS the safety property every test below exercises: every one of them sets
        // AllowDevValidator explicitly, so if the default in PlayOptions itself ever flipped to
        // true, all five would keep passing while a server with no explicit config would silently
        // accept forged purchase tokens in every environment, production included. Pin it here so
        // that change cannot slip through unnoticed.
        new PlayOptions().AllowDevValidator.Should().BeFalse();
    }

    [Fact]
    public void Select_WithNoKeyConfiguredAndNoOptIn_ShouldThrowRatherThanRunUnvalidated()
    {
        // Arrange — the whole point of the rule: an unconfigured server must not boot with a dev
        // validator that accepts any token. This is the fix itself: "not Production" used to be
        // enough to fall back to the dev validator (ASPNETCORE_ENVIRONMENT=Staging, or any typo
        // that is not literally "Production", would have reached it silently). Select no longer
        // even takes an environment name — only this flag decides, in every environment alike.
        var options = new PlayOptions { ServiceAccountJsonPath = null, AllowDevValidator = false };

        // Act
        var act = () => PlayValidatorSelection.Select(options);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Play__ServiceAccountJsonPath*")
            .WithMessage("*Play__AllowDevValidator*");
    }

    [Fact]
    public void Select_WithAKeyPathThatDoesNotExistAndNoOptIn_ShouldThrow()
    {
        // Arrange — a path that is set but unreadable is the likelier production failure: a
        // missing volume mount, not a missing setting. IsConfigured is false either way (see
        // PlayOptions), so this takes the same "unconfigured, no opt-in" path as no path at all.
        var options = new PlayOptions
        {
            ServiceAccountJsonPath = "/nonexistent/play.json",
            AllowDevValidator = false,
        };

        // Act
        var act = () => PlayValidatorSelection.Select(options);

        // Assert
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Select_WithNoKeyConfiguredButTheOptInFlagSet_ShouldChooseTheDevelopmentValidator()
    {
        // Arrange
        var options = new PlayOptions { ServiceAccountJsonPath = null, AllowDevValidator = true };

        // Act
        var choice = PlayValidatorSelection.Select(options);

        // Assert
        choice.Should().Be(PlayValidatorChoice.Development);
    }

    [Fact]
    public void Select_WithAReadableKeyFile_ShouldChooseGooglePlayEvenWithoutTheOptInFlag()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"play-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{}");
        try
        {
            var options = new PlayOptions { ServiceAccountJsonPath = path, AllowDevValidator = false };

            // Act
            var choice = PlayValidatorSelection.Select(options);

            // Assert
            choice.Should().Be(PlayValidatorChoice.GooglePlay);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Select_WithAReadableKeyButABlankPackageName_ShouldThrow()
    {
        // Arrange — IsConfigured now requires both settings, not just the key path; a blank
        // package name must not boot cleanly and then ask Google about the wrong app.
        var path = Path.Combine(Path.GetTempPath(), $"play-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{}");
        try
        {
            var options = new PlayOptions
            {
                ServiceAccountJsonPath = path,
                PackageName = "   ",
                AllowDevValidator = false,
            };

            // Act
            var act = () => PlayValidatorSelection.Select(options);

            // Assert
            act.Should().Throw<InvalidOperationException>();
        }
        finally
        {
            File.Delete(path);
        }
    }
}
