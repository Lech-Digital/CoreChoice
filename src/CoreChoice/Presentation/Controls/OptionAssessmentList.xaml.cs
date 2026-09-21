using CoreChoice.Domain;

namespace CoreChoice.Presentation.Controls;

/// <summary>
/// The "{option} — strengths and risks" cards, one per <see cref="OptionAssessment"/> — see the
/// header comment in <c>OptionAssessmentList.xaml</c> for why this is its own control rather than
/// a template repeated in both <see cref="AnswerView"/> and <see cref="BothSidesDialog"/>.
/// </summary>
public partial class OptionAssessmentList : ContentView
{
    public static readonly BindableProperty OptionsProperty = BindableProperty.Create(
        nameof(Options), typeof(IReadOnlyList<OptionAssessment>), typeof(OptionAssessmentList),
        Array.Empty<OptionAssessment>());

    public OptionAssessmentList() => InitializeComponent();

    public IReadOnlyList<OptionAssessment> Options
    {
        get => (IReadOnlyList<OptionAssessment>)GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }
}
