using CoreChoice.Presentation.Controls;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation.Controls;

public class InfoDialogSizingTests
{
    [Fact]
    public void ComputeMessageScrollCap_OnATallPixelLikeScreen_ShouldBeGenerousEnoughForFiveParagraphs()
    {
        // Arrange — roughly the Pixel 10's own available height in device-independent units, the
        // screen the reported defect (a fifth paragraph cut mid-line) was verified against.

        // Act
        var cap = InfoDialogSizing.ComputeMessageScrollCap(overlayHeight: 900);

        // Assert — 900 * 0.8 - 200 = 520: comfortably more room for the message body than the
        // previous half-of-height cap (450) ever offered, with no untracked chrome eating into it.
        cap.Should().Be(520);
    }

    [Fact]
    public void ComputeMessageScrollCap_OnAShortScreen_ShouldShrinkButStayUsable()
    {
        // Arrange — an ordinary short phone, well under the Pixel's own height.

        // Act
        var cap = InfoDialogSizing.ComputeMessageScrollCap(overlayHeight: 600);

        // Assert — 600 * 0.8 - 200 = 280: smaller than the tall-screen case, but still a real,
        // comfortably scrollable region rather than a sliver.
        cap.Should().Be(280);
    }

    [Fact]
    public void ComputeMessageScrollCap_OnADegenerateScreenWhereTheBudgetWouldGoBelowTheFloor_ShouldClampToTheMinimum()
    {
        // Arrange — a screen short enough that (height * fraction) - chrome would otherwise go
        // negative or below the usable floor.

        // Act
        var cap = InfoDialogSizing.ComputeMessageScrollCap(overlayHeight: 300);

        // Assert — 300 * 0.8 - 200 = 40, which is below MinimumScrollHeight (160), so the floor
        // wins: the scroll body never shrinks to something unusable.
        cap.Should().Be(InfoDialogSizing.MinimumScrollHeight);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ComputeMessageScrollCap_BeforeTheOverlayHasBeenLaidOut_ShouldFallBackToTheMinimum(double overlayHeight)
    {
        // Arrange — Height is -1 (or, defensively, 0) until the first SizeChanged fires; the same
        // pre-layout moment the XAML's own MaximumHeightRequest="360" fallback exists for.

        // Act
        var cap = InfoDialogSizing.ComputeMessageScrollCap(overlayHeight);

        // Assert
        cap.Should().Be(InfoDialogSizing.MinimumScrollHeight);
    }

    [Fact]
    public void ComputeMessageScrollCap_AsTheScreenGetsTaller_ShouldGrowRatherThanStayFixed()
    {
        // Arrange & Act — the whole point of sizing against the overlay's own real height rather
        // than a fixed guess: a taller screen must end up with more room, not the same cap.
        var shortCap = InfoDialogSizing.ComputeMessageScrollCap(overlayHeight: 600);
        var tallCap = InfoDialogSizing.ComputeMessageScrollCap(overlayHeight: 1200);

        // Assert
        tallCap.Should().BeGreaterThan(shortCap);
    }
}
