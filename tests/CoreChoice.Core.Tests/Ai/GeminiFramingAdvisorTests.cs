using CoreChoice.Ai;
using CoreChoice.Application;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CoreChoice.Core.Tests.Ai;

public class GeminiFramingAdvisorTests
{
    private static GeminiFramingAdvisor AdvisorReturning(string analysisJson)
    {
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(analysisJson)));
        return new GeminiFramingAdvisor(
            new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") },
            Options.Create(new GeminiOptions { ApiKey = "test-key", Model = "gemini-flash-lite-latest" }));
    }

    [Fact]
    public async Task FrameAsync_ShouldReturnTheDraftedOptions()
    {
        // Arrange
        var json = """
        {"options":["Leave now","Stay and set a deadline"],
         "interpersonal":true,"contextThin":true,
         "contextPrompt":"How long has this been going on?"}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var framed = await advisor.FrameAsync("Things have been bad for months.");

        // Assert
        framed.Options.Should().Equal("Leave now", "Stay and set a deadline");
        framed.Interpersonal.Should().BeTrue();
        framed.ContextPrompt.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task FrameAsync_WithFourOptionsReturned_ShouldThrowMalformed()
    {
        // Arrange — three is a hard ceiling; a model that ignores it is a malformed response.
        var json = """
        {"options":["a","b","c","d"],"interpersonal":false,"contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var act = async () => await advisor.FrameAsync("something");

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task FrameAsync_WithOneOptionReturned_ShouldThrowMalformed()
    {
        // Arrange
        var json = """
        {"options":["only one"],"interpersonal":false,"contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var act = async () => await advisor.FrameAsync("something");

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task FrameAsync_WithContextNotThin_ShouldReturnNoContextPrompt()
    {
        // Arrange
        var json = """
        {"options":["Take the job","Stay put"],
         "interpersonal":false,"contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var framed = await advisor.FrameAsync("Should I take the job in Berlin or stay put?");

        // Assert
        framed.ContextThin.Should().BeFalse();
        framed.ContextPrompt.Should().BeNull();
    }
}
