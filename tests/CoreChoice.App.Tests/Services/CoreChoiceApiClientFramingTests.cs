using System.Net;
using CoreChoice.Application;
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
}
