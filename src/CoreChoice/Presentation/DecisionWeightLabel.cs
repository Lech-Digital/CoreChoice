using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// Short, plain-language stand-in for the numeric decision weight (1-5), shared by every screen
/// that names it: <see cref="DilemmaViewModel"/>'s slider label and <see cref="AnswerDetailViewModel"/>'s
/// past-decision detail both need the exact same words for the exact same number, so this is the
/// one place either can drift from. Deliberately not <see cref="Domain.DecisionWeight.Description"/>
/// — that full sentence is written for the advisor prompt, not a short label next to a slider or a
/// past answer.
/// </summary>
public static class DecisionWeightLabel
{
    public static string For(int weight) => weight switch
    {
        <= 1 => Lang.Pick("Barely anything", "Prawie nic"),
        2 => Lang.Pick("Not much", "Niewiele"),
        3 => Lang.Pick("A fair amount", "Sporo"),
        4 => Lang.Pick("Quite a lot", "Dużo"),
        _ => Lang.Pick("A great deal", "Bardzo dużo"),
    };
}
