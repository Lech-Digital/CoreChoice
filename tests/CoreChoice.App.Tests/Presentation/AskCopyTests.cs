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
        AskCopy.FramingFailedNote.Should().NotBeNullOrWhiteSpace();
        AskCopy.DescriptionRecapHeading.Should().NotBeNullOrWhiteSpace();
        AskCopy.DescribeSectionLabel.Should().NotBeNullOrWhiteSpace();
        AskCopy.OptionPlaceholder.Should().NotBeNullOrWhiteSpace();
        AskCopy.WeightHeading.Should().NotBeNullOrWhiteSpace();
        AskCopy.AnsweringAsPrefix.Should().NotBeNullOrWhiteSpace();
        AskCopy.ChangeAdvisorAction.Should().NotBeNullOrWhiteSpace();
        AskCopy.SpeakAction.Should().NotBeNullOrWhiteSpace();
        AskCopy.ReviseAction.Should().NotBeNullOrWhiteSpace();
        AskCopy.ReviseSheetHeading.Should().NotBeNullOrWhiteSpace();
        AskCopy.ReviseSheetIntro.Should().NotBeNullOrWhiteSpace();
        AskCopy.ReviseSubmitAction.Should().NotBeNullOrWhiteSpace();
        AskCopy.ReviseCancelAction.Should().NotBeNullOrWhiteSpace();
        AskCopy.RevisedNote.Should().NotBeNullOrWhiteSpace();
        AskCopy.RevisionAlreadyUsedNote.Should().NotBeNullOrWhiteSpace();
        AskCopy.RevisionUnavailableNote.Should().NotBeNullOrWhiteSpace();
        AskCopy.RevisionFailedNote.Should().NotBeNullOrWhiteSpace();
        AskCopy.SkipStripHeadline.Should().NotBeNullOrWhiteSpace();
        AskCopy.GenericAnswerNote.Should().NotBeNullOrWhiteSpace();
        AskCopy.GenericAnswerAction.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void SkipStripHeadline_ShouldBeFirstPerson()
    {
        // Arrange & Act — the owner's own direction: the advisor speaking about itself ("I'll
        // answer better once I know you"), not "the advice" described from outside.
        var headline = AskCopy.SkipStripHeadline;

        // Assert
        headline.Should().StartWith("I ");
        headline.Should().NotContainEquivalentOf("the advice");
    }

    [Fact]
    public void RevisionAlreadyUsedNote_ShouldNotReadAsAnError()
    {
        // Arrange & Act — a spent free revision is not a failure: the person has their answer, they
        // have simply used it once already, so the copy must stay plain rather than alarming.
        var note = AskCopy.RevisionAlreadyUsedNote;

        // Assert
        note.Should().NotContainEquivalentOf("error");
        note.Should().NotContainEquivalentOf("failed");
        note.Should().NotContainEquivalentOf("sorry");
    }

    [Fact]
    public void RevisionUnavailableNote_ShouldSayNothingWasSpent()
    {
        // Arrange & Act — the whole point of this copy: a 502 must not leave the person worrying
        // their free revision was silently taken.
        var note = AskCopy.RevisionUnavailableNote;

        // Assert
        note.Should().ContainEquivalentOf("nothing was spent");
    }

    [Theory]
    [InlineData(0, "Option 1")]
    [InlineData(1, "Option 2")]
    [InlineData(2, "Option 3")]
    public void OptionOrdinal_ForEachZeroBasedIndex_ShouldReturnItsOneBasedLabel(int index, string expected)
    {
        // Arrange & Act & Assert
        AskCopy.OptionOrdinal(index).Should().Be(expected);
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
