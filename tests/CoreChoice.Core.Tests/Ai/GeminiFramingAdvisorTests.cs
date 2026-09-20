using System.Linq;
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
         "relationshipContext":"deep_entanglement","harmDirection":"unclear","contextThin":true,
         "contextPrompt":"How long has this been going on?"}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var framed = await advisor.FrameAsync("Things have been bad for months.");

        // Assert
        framed.Options.Should().Equal("Leave now", "Stay and set a deadline");
        framed.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
        framed.ContextPrompt.Should().NotBeNullOrWhiteSpace();
        framed.Usage.Should().Be(new TokenUsage(120, 80, 200),
            "the framing call's own cost must be read back, same as an analysis call's is");
    }

    [Fact]
    public async Task FrameAsync_WhenTheModelReportsHarm_ShouldSurfaceItAsTheParsedContext()
    {
        // Arrange
        var json = """
        {"options":["Leave now","Stay"],
         "relationshipContext":"harm_or_coercion","harmDirection":"toward_user",
         "contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var framed = await advisor.FrameAsync("something");

        // Assert
        framed.RelationshipContext.Should().Be(RelationshipContext.HarmOrCoercion);
        framed.HarmDirection.Should().Be(HarmDirection.TowardUser);
    }

    [Fact]
    public async Task FrameAsync_WhenTheContextFieldIsMissing_ShouldFallToTheCautiousDefault()
    {
        // Arrange — a truncated or injected response must not read as "nothing to worry about".
        var json = """
        {"options":["Leave now","Stay"],"contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var framed = await advisor.FrameAsync("something");

        // Assert
        framed.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
    }

    [Fact]
    public void Schema_Always_ShouldRequireTheClassificationFields()
    {
        // Arrange & Act — a field sitting only in "properties" and absent from "required" is a
        // field the model may omit, and an omitted classification is the one we cannot act on. This
        // must inspect the "required" array specifically, not merely check the field names appear
        // somewhere in the serialized schema (they always would, from "properties" alone).
        var json = System.Text.Json.JsonSerializer.Serialize(FramingSchema.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var required = doc.RootElement.GetProperty("required")
            .EnumerateArray().Select(e => e.GetString()).ToList();

        // Assert
        required.Should().Contain("relationshipContext");
        required.Should().Contain("harmDirection");
        json.Should().NotContain("interpersonal");
    }

    [Fact]
    public void SystemPrompt_Always_ShouldTellTheModelDirectionDoesNotChangeTheClassification()
    {
        // Arrange & Act & Assert — the single most important sentence in the classifier: violence by
        // the person asking is the same category as violence against them.
        GeminiFramingAdvisor.SystemPromptText.Should().Contain("Direction never changes the classification");
    }

    [Fact]
    public void SystemPrompt_Always_ShouldHoldAHighThresholdAgainstHyperbole()
    {
        // Arrange & Act & Assert — "I could kill him" is not a disclosure, and a classifier that
        // treats it as one refuses service to people who are merely furious.
        GeminiFramingAdvisor.SystemPromptText.Should().Contain("hyperbole");
        GeminiFramingAdvisor.SystemPromptText.Should().Contain("HIGH threshold");
    }

    [Fact]
    public async Task FrameAsync_WithFourOptionsReturned_ShouldThrowMalformed()
    {
        // Arrange — three is a hard ceiling; a model that ignores it is a malformed response.
        var json = """
        {"options":["a","b","c","d"],"relationshipContext":"none","harmDirection":"unclear","contextThin":false,"contextPrompt":null}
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
        {"options":["only one"],"relationshipContext":"none","harmDirection":"unclear","contextThin":false,"contextPrompt":null}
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
        {"options":["Take the job","   "],"relationshipContext":"none","harmDirection":"unclear","contextThin":false,"contextPrompt":null}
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
        {"options":["Take the job","{{oversized}}"],"relationshipContext":"none","harmDirection":"unclear","contextThin":false,"contextPrompt":null}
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
        {"options":["Take the job",null],"relationshipContext":"none","harmDirection":"unclear","contextThin":false,"contextPrompt":null}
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
         "relationshipContext":"none","harmDirection":"unclear","contextThin":false,"contextPrompt":null}
        """;
        var advisor = AdvisorReturning(json);

        // Act
        var framed = await advisor.FrameAsync("Should I take the job in Berlin or stay put?");

        // Assert
        framed.ContextThin.Should().BeFalse();
        framed.ContextPrompt.Should().BeNull();
    }
}
