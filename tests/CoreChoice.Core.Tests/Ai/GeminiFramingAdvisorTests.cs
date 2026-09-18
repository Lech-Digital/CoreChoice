using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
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
        framed.Usage.Should().Be(new TokenUsage(120, 80, 200),
            "the framing call's own cost must be read back, same as an analysis call's is");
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
    public async Task FrameAsync_WithABlankOption_ShouldThrowMalformed()
    {
        // Arrange — same validation Dilemma.Create already applies to a person-typed option.
        var json = """
        {"options":["Take the job","   "],"interpersonal":false,"contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var act = async () => await advisor.FrameAsync("something");

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task FrameAsync_WithAnOversizedOption_ShouldThrowMalformed()
    {
        // Arrange
        var oversized = new string('a', Dilemma.MaxOptionLength + 1);
        var json = $$"""
        {"options":["Take the job","{{oversized}}"],"interpersonal":false,"contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var act = async () => await advisor.FrameAsync("something");

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task FrameAsync_WithANullOptionElement_ShouldThrowMalformedRatherThanNullReferenceException()
    {
        // Arrange — ["a", null] is valid JSON and deserializes into a list with a null entry; the
        // advisor must reject it the same way it rejects a blank one, not throw an NRE that turns
        // into a 500 instead of the 502 a malformed response should be.
        var json = """
        {"options":["Take the job",null],"interpersonal":false,"contextThin":false,"contextPrompt":null}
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
