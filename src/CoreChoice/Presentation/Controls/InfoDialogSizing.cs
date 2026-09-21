namespace CoreChoice.Presentation.Controls;

/// <summary>
/// The pure arithmetic behind <see cref="InfoDialog"/>'s scrolling message area — kept free of any
/// Microsoft.Maui.* type (same reasoning as <see cref="CoreChoice.Presentation.BackNavigation"/>) so
/// it can be unit tested directly against both a tall screen and a short one; <c>InfoDialog.xaml.cs</c>
/// is only the thin adapter that reads the overlay's own real height and applies the result.
/// </summary>
public static class InfoDialogSizing
{
    /// <summary>Deliberately generous fixed allowance for everything in the card besides the
    /// scrolling message body: the title, the button, the <c>VerticalStackLayout</c>'s own spacing
    /// between the three of them (18 twice), and the <c>Border</c>'s own padding (roughly 50
    /// vertical) and margin (96 vertical) — see <c>InfoDialog.xaml</c>. Not measured live, because
    /// the title and button may not have been arranged yet at the point <c>OnSizeChanged</c> first
    /// fires (the same pre-layout problem <see cref="MinimumScrollHeight"/>'s own fallback already
    /// existed for) — a fixed, roomy overestimate is simpler and cannot be caught out by measuring
    /// too early, at the cost of being slightly more conservative than it strictly needs to be for a
    /// single-line title.</summary>
    public const double ChromeBudget = 200;

    /// <summary>The floor below which the scroll body never shrinks, even on a degenerate or not
    /// yet fully laid out screen — same value the XAML's own pre-layout fallback used.</summary>
    public const double MinimumScrollHeight = 160;

    /// <summary>The largest fraction of the whole overlay's own height (which, per
    /// <see cref="InfoDialog.OnSizeChanged"/>'s own doc, already <em>is</em> the real available
    /// screen height) the entire card — chrome plus scroll body together — may occupy.</summary>
    public const double DefaultCardFraction = 0.8;

    /// <summary>
    /// What <c>MessageScroll.MaximumHeightRequest</c> should be, given the overlay's own real
    /// height. Capping only the scroll body at a flat fraction of that height — the previous
    /// approach, half of it — left the title, button, spacing, padding and margin as an untracked
    /// addition on top of that cap: on a message long enough that the scroll body actually reached
    /// its cap, the card's true total height (cap plus all of that untracked chrome) could still
    /// leave the last line and the button short of fitting, with nothing about the ScrollView's own
    /// behaviour making it obvious that scrolling further would reveal them — the reported defect.
    /// Subtracting <see cref="ChromeBudget"/> from the card's overall budget before handing the rest
    /// to the scroll body keeps the whole card, button included, inside
    /// <see cref="DefaultCardFraction"/> of the screen by construction, so on an ordinarily tall
    /// screen the five paragraphs this control was built to show simply fit without scrolling at
    /// all, while <see cref="MinimumScrollHeight"/> still guarantees a real, usable scroll region —
    /// not a sliver — on a screen short enough that the full budget would otherwise collapse toward
    /// nothing.
    /// </summary>
    public static double ComputeMessageScrollCap(double overlayHeight, double cardFraction = DefaultCardFraction)
    {
        if (overlayHeight <= 0)
            return MinimumScrollHeight;

        return Math.Max(MinimumScrollHeight, overlayHeight * cardFraction - ChromeBudget);
    }
}
