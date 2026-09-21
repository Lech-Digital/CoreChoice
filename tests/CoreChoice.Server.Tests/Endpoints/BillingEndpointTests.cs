using System.Net;
using System.Net.Http.Json;
using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Server.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.Server.Tests.Endpoints;

public sealed class BillingEndpointTests
{
    private static object Body(Guid device, string product = AnalysisPackCatalog.TenAnalysesProductId,
        string token = "play-token") =>
        new { deviceId = device, productId = product, purchaseToken = token };

    private static IPlayPurchaseValidator ValidatorReturning(PurchaseVerdict verdict)
    {
        var validator = Substitute.For<IPlayPurchaseValidator>();
        validator.ValidateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PurchaseValidation(verdict, verdict == PurchaseVerdict.Valid ? "GPA.1" : null));
        return validator;
    }

    [Fact]
    public async Task Redeem_WithAValidPurchase_ShouldGrantTheAnalyses()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Valid),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.NewGuid()));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await response.Content.ReadFromJsonAsync<GrantDto>();
        dto!.Granted.Should().BeTrue();
        dto.Balance.Should().Be(10);
    }

    [Theory]
    [InlineData(PurchaseVerdict.NotFound, "purchase-not-found")]
    [InlineData(PurchaseVerdict.Cancelled, "purchase-cancelled")]
    [InlineData(PurchaseVerdict.Pending, "purchase-pending")]
    [InlineData(PurchaseVerdict.AlreadyConsumed, "purchase-already-consumed")]
    internal async Task Redeem_WhenGoogleRefusesThePurchase_ShouldAnswer200WithGrantedFalse(
        PurchaseVerdict verdict, string expectedReason)
    {
        // Arrange — the client reads this route through SendAsync, which throws on any non-2xx.
        // A 4xx here would be read as a transport failure and the paid ticket consumed wrongly.
        using var factory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>())
        {
            PlayValidator = ValidatorReturning(verdict),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.NewGuid()));

        // Assert — the exact reason, not merely that one is present: a transposed mapping (e.g.
        // Cancelled reported as "purchase-pending") would pass a non-blank check but is still a
        // real defect, since the reason is what the refusal screen shows the person who paid.
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await response.Content.ReadFromJsonAsync<GrantDto>();
        dto!.Granted.Should().BeFalse();
        dto.Reason.Should().Be(expectedReason);
    }

    [Fact]
    public async Task Redeem_WhenGoogleCannotBeReached_ShouldAnswer502SoTheTicketStaysUnconsumed()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Unavailable),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.NewGuid()));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task Redeem_WithAnEmptyDeviceId_ShouldReturnBadRequest()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Valid),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/billing/redeem", Body(Guid.Empty));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Redeem_WithABlankPurchaseToken_ShouldReturnBadRequest()
    {
        // Arrange
        using var factory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>())
        {
            PlayValidator = ValidatorReturning(PurchaseVerdict.Valid),
        };
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/billing/redeem", Body(Guid.NewGuid(), token: "   "));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private sealed record GrantDto(Guid DeviceId, int Balance, bool Granted, string? Reason);
}
