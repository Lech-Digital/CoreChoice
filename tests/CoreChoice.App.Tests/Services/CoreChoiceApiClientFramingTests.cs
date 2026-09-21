using System.Net;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace CoreChoice.App.Tests.Services;

public class CoreChoiceApiClientFramingTests
{
    private static readonly Guid DeviceId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static IDeviceIdentity FakeDeviceIdentity()
    {
        var identity = Substitute.For<IDeviceIdentity>();
        identity.GetOrCreateAsync(Arg.Any<CancellationToken>()).Returns(DeviceId);
        return identity;
    }

    private static CoreChoiceApiClient ClientReturning(HttpStatusCode status, string json)
    {
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json, status));
        return new CoreChoiceApiClient(
            new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") },
            FakeDeviceIdentity(),
            Options.Create(new ApiOptions()));
    }

    [Fact]
    public async Task FrameAsync_ShouldReturnTheDraftedOptionsAndFlags()
    {
        // Arrange
        var json = """
        {"framingId":"11111111-1111-1111-1111-111111111111",
         "options":["Leave now","Stay and set a deadline"],
         "interpersonal":true,"contextThin":true,
         "contextPrompt":"How long has this been going on?","balance":4}
        """;
        var client = ClientReturning(HttpStatusCode.OK, json);

        // Act
        var framed = await client.FrameAsync("Things have been bad for months.");

        // Assert
        framed.Options.Should().Equal("Leave now", "Stay and set a deadline");
        framed.Interpersonal.Should().BeTrue();
        framed.ContextPrompt.Should().Be("How long has this been going on?");
        framed.Balance.Should().Be(4);
    }

    [Fact]
    public async Task FrameAsync_WithNoCoins_ShouldThrowInsufficientCoins()
    {
        // Arrange
        var client = ClientReturning(HttpStatusCode.PaymentRequired,
            """{"error":"Not enough coins.","required":1,"balance":0}""");

        // Act
        var act = async () => await client.FrameAsync("anything");

        // Assert
        await act.Should().ThrowAsync<InsufficientCoinsException>();
    }

    [Fact]
    public async Task FrameAsync_WhenTheAdvisorIsDown_ShouldThrowDecisionUnavailable()
    {
        // Arrange
        var client = ClientReturning(HttpStatusCode.ServiceUnavailable,
            """{"error":"The advisor is temporarily unavailable. Please try again."}""");

        // Act
        var act = async () => await client.FrameAsync("anything");

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
    }

    [Fact]
    public async Task FrameAsync_WhenTheAdvisorReturnsMalformedJson_ShouldThrowMalformedAdvisorResponse()
    {
        // Arrange
        var client = ClientReturning(HttpStatusCode.BadGateway,
            """{"error":"The advisor returned an unusable response."}""");

        // Act
        var act = async () => await client.FrameAsync("anything");

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task FrameAsync_ShouldPostTheDeviceIdAndDescriptionToApiDilemmaFrame()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(
            """
            {"framingId":"11111111-1111-1111-1111-111111111111",
             "options":["A","B"],"interpersonal":false,"contextThin":false,
             "contextPrompt":null,"balance":4}
            """));
        var client = new CoreChoiceApiClient(
            new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") },
            FakeDeviceIdentity(),
            Options.Create(new ApiOptions()));

        // Act
        await client.FrameAsync("Things have been bad for months.");

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/dilemma/frame");
        using var doc = System.Text.Json.JsonDocument.Parse(handler.RequestBodies.Single());
        doc.RootElement.GetProperty("deviceId").GetGuid().Should().Be(DeviceId);
        doc.RootElement.GetProperty("description").GetString().Should().Be("Things have been bad for months.");
    }

    // ===== The support path — the cheap short-circuit, before a persona is even chosen =====

    [Fact]
    public async Task FrameAsync_WhenTheServerRefusesWithSupport_ShouldReturnTheOutcomeInsteadOfOptions()
    {
        // Arrange — the carried-forward finding this task fixes: before this, FramingResponseDto
        // had no Kind/Support fields at all, so a refusal here silently read as an ordinary framing
        // with an empty options list rather than as the support outcome it actually was.
        var json = """
        {"framingId":"00000000-0000-0000-0000-000000000000",
         "options":[],"interpersonal":true,"contextThin":false,"contextPrompt":null,
         "kind":"support","support":{"kind":"harm","direction":"by_user"},"balance":4}
        """;
        var client = ClientReturning(HttpStatusCode.OK, json);

        // Act
        var framed = await client.FrameAsync("describing what happened");

        // Assert
        framed.Support.Should().Be(new SupportOutcome("harm", HarmDirection.ByUser));
        framed.FramingId.Should().Be(Guid.Empty);
        framed.Options.Should().BeEmpty();
        framed.Balance.Should().Be(4);
    }

    [Fact]
    public async Task FrameAsync_WhenTheServerRefusesWithSupport_ShouldParseAnUnrecognizedDirectionAsUnclear()
    {
        // Arrange — RelationshipContexts.ParseDirection already resolves an unreadable value to
        // Unclear; this proves the client actually calls it rather than passing the raw string
        // straight through.
        var json = """
        {"framingId":"00000000-0000-0000-0000-000000000000",
         "options":[],"interpersonal":true,"contextThin":false,"contextPrompt":null,
         "kind":"support","support":{"kind":"unlawful","direction":null},"balance":4}
        """;
        var client = ClientReturning(HttpStatusCode.OK, json);

        // Act
        var framed = await client.FrameAsync("describing what happened");

        // Assert
        framed.Support.Should().Be(new SupportOutcome("unlawful", HarmDirection.Unclear));
    }

    [Fact]
    public async Task FrameAsync_WhenTheSupportObjectIsMissingEntirely_ShouldStillBeARefusal()
    {
        // Arrange — a refusal whose "support" object this build cannot read: renamed, truncated,
        // or a shape from a later server. The kind alone must decide, or this falls through to an
        // ordinary framing with no options at all — a dead end on the one path that must never
        // have one. The defaults are the most cautious reading: Harm with an Unclear direction,
        // which shows the refusal and 112 and no guessed-at helpline.
        var json = """
        {"framingId":"00000000-0000-0000-0000-000000000000",
         "options":[],"interpersonal":true,"contextThin":false,"contextPrompt":null,
         "kind":"support","balance":4}
        """;
        var client = ClientReturning(HttpStatusCode.OK, json);

        // Act
        var framed = await client.FrameAsync("describing what happened");

        // Assert
        framed.Support.Should().NotBeNull();
        framed.Support!.Direction.Should().Be(HarmDirection.Unclear);
        SupportCopy.KindFromWire(framed.Support.Kind).Should().Be(SupportKind.Harm);
    }

    [Fact]
    public async Task FrameAsync_WhenTheServerAnswersOrdinarily_ShouldLeaveSupportNull()
    {
        // Arrange — the ordinary framing path must never be mistaken for a refusal.
        var json = """
        {"framingId":"11111111-1111-1111-1111-111111111111",
         "options":["Leave now","Stay"],"interpersonal":false,"contextThin":false,
         "contextPrompt":null,"kind":"framing","support":null,"balance":4}
        """;
        var client = ClientReturning(HttpStatusCode.OK, json);

        // Act
        var framed = await client.FrameAsync("an ordinary question");

        // Assert
        framed.Support.Should().BeNull();
        framed.Options.Should().Equal("Leave now", "Stay");
    }
}
