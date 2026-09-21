using CoreChoice.Server.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.Server.Tests.Services;

public sealed class PlayPurchaseValidatorTests
{
    private static IPlayPurchaseLookup LookupReturning(PlayPurchase? purchase)
    {
        var lookup = Substitute.For<IPlayPurchaseLookup>();
        lookup.GetProductPurchaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(purchase);
        return lookup;
    }

    [Fact]
    internal async Task ValidateAsync_WhenGoogleReportsAPurchasedUnconsumedOrder_ShouldBeValid()
    {
        // Arrange
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(0, 0, "GPA.1234")));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.Valid);
        result.OrderId.Should().Be("GPA.1234");
    }

    [Fact]
    internal async Task ValidateAsync_WhenGoogleKnowsNothingAboutTheToken_ShouldReportNotFound()
    {
        // Arrange
        var validator = new PlayPurchaseValidator(LookupReturning(null));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "forged");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.NotFound);
    }

    [Theory]
    [InlineData(1, PurchaseVerdict.Cancelled)]
    [InlineData(2, PurchaseVerdict.Pending)]
    [InlineData(-1, PurchaseVerdict.Cancelled)]
    internal async Task ValidateAsync_WhenThePurchaseIsNotInThePurchasedState_ShouldReportThatState(
        int purchaseState, PurchaseVerdict expected)
    {
        // Arrange — -1 is the sentinel value used by the adapter when Google returns no value for PurchaseState,
        // so it must never be treated as valid.
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(purchaseState, 0, "GPA.1")));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(expected);
    }

    [Fact]
    internal async Task ValidateAsync_WhenThePurchaseWasAlreadyConsumed_ShouldRefuse()
    {
        // Arrange — consumed elsewhere. Our own replays never reach here: the marker row answers first.
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(0, 1, "GPA.1")));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.AlreadyConsumed);
    }

    [Fact]
    internal async Task ValidateAsync_WhenThePurchaseCarriesNoOrderId_ShouldRefuse()
    {
        // Arrange
        var validator = new PlayPurchaseValidator(LookupReturning(new PlayPurchase(0, 0, null)));

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.NotFound);
    }

    [Fact]
    internal async Task ValidateAsync_WhenGoogleIsUnreachable_ShouldReportUnavailableRatherThanInvalid()
    {
        // Arrange — an outage must never mint coins, but it must also not be reported to the person
        // as "your purchase was refused": the ticket has to stay un-consumed and retryable.
        var lookup = Substitute.For<IPlayPurchaseLookup>();
        lookup.GetProductPurchaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<PlayPurchase?>>(_ => throw new HttpRequestException("network down"));
        var validator = new PlayPurchaseValidator(lookup);

        // Act
        var result = await validator.ValidateAsync("corechoice.analyses.10", "token");

        // Assert
        result.Verdict.Should().Be(PurchaseVerdict.Unavailable);
    }

    [Fact]
    internal async Task ValidateAsync_WhenTheCallerCancels_ShouldPropagateRatherThanReportUnavailable()
    {
        // Arrange
        var lookup = Substitute.For<IPlayPurchaseLookup>();
        lookup.GetProductPurchaseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<PlayPurchase?>>(_ => throw new OperationCanceledException());
        var validator = new PlayPurchaseValidator(lookup);
        var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await validator.ValidateAsync("corechoice.analyses.10", "token", cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
