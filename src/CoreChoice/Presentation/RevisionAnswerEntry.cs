namespace CoreChoice.Presentation;

/// <summary>
/// One open question in <c>Controls.RevisionSheet</c>, paired with whatever the person typed for
/// it. A plain mutable class rather than an <c>ObservableObject</c>: <see cref="Answer"/> only
/// ever needs to be read back once, when <c>RevisionSheet.ShowAsync</c> resolves, never watched
/// live elsewhere, so there is nothing here for <c>INotifyPropertyChanged</c> to buy. Lives in this
/// namespace, not <c>Controls</c>, purely so the sheet's own compiled binding (<c>x:DataType</c>)
/// can resolve it through the same <c>presentation:</c> XAML prefix every other page already uses.
/// </summary>
public sealed class RevisionAnswerEntry(string question)
{
    public string Question { get; } = question;

    public string Answer { get; set; } = string.Empty;
}
