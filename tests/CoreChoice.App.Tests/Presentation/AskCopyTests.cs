using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class AskCopyTests
{
    [Fact]
    public void EveryMember_ShouldBeNonEmpty()
    {
        // Arrange & Act & Assert
        AskCopy.DescribePrompt.Should().NotBeNullOrWhiteSpace();
        AskCopy.DescribePlaceholder.Should().NotBeNullOrWhiteSpace();
        AskCopy.DescribeAction.Should().NotBeNullOrWhiteSpace();
        AskCopy.ManualEscapeHatch.Should().NotBeNullOrWhiteSpace();
        AskCopy.ConfirmHeading.Should().NotBeNullOrWhiteSpace();
        AskCopy.ConfirmHelp.Should().NotBeNullOrWhiteSpace();
        AskCopy.AddContextHeading.Should().NotBeNullOrWhiteSpace();
        AskCopy.SubmitAction.Should().NotBeNullOrWhiteSpace();
        AskCopy.ResumeFramingPrefix.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void DescribeActionAndSubmitAction_ShouldDiffer()
    {
        // Arrange & Act & Assert — two distinct steps in the flow; the same label on both would
        // read as if nothing happened between "describe" and "submit".
        AskCopy.DescribeAction.Should().NotBe(AskCopy.SubmitAction);
    }

    [Fact]
    public void ConfirmHeading_ShouldBeTentativeRatherThanDeclarative()
    {
        // Arrange & Act — a tentative "Sounds like..." invites correction; a declarative heading
        // ("Your options are...") does not, and the drafted options are a guess to be edited, not
        // a fact to be accepted.
        var heading = AskCopy.ConfirmHeading;

        // Assert
        heading.Should().NotContain("Your options are");
    }

    [Fact]
    public void ManualEscapeHatch_ShouldMentionOptions()
    {
        // Arrange & Act & Assert
        AskCopy.ManualEscapeHatch.Should().ContainEquivalentOf("options");
    }
}
