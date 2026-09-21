namespace CoreChoice.Presentation;

/// <summary>What the hardware back button should do next.</summary>
public enum BackNavigationAction
{
    /// <summary>Pop the current tab's own pushed-page stack — there is something on top of it.</summary>
    PopStack,

    /// <summary>Nothing pushed, but the primary tab's own root page is showing a sub-stage (the
    /// Ask tab's Confirm/options screen, not a separate pushed page) — back out of that sub-stage
    /// rather than exit or switch tabs. See <see cref="DilemmaPage.ReturnToDescribeStage"/>.</summary>
    ReturnToDescribeStage,

    /// <summary>Nothing to pop, and this is not the primary tab: switch to the primary (Ask) tab
    /// rather than exit, so a bottom-tab app is never left with no way out.</summary>
    GoToPrimaryTab,

    /// <summary>Nothing to pop, and this already is the primary tab's own root: let the platform
    /// handle it — standard Android behaviour is to exit.</summary>
    ExitApp,
}

/// <summary>
/// The pure decision behind <see cref="CoreChoice.AppShell"/>'s hardware-back-button override.
/// Kept free of any Microsoft.Maui.* type so it can be unit tested directly; AppShell is only the
/// thin adapter that reads Shell's current navigation state (can the current tab's stack pop, is
/// the current tab the primary one, is the primary tab's own root page showing a sub-stage) and
/// calls <see cref="Decide"/>.
/// </summary>
public static class BackNavigation
{
    /// <param name="canPopCurrentStack">Something is pushed onto the current tab's own
    /// navigation stack (e.g. the advisor picker) — that always wins.</param>
    /// <param name="isOnPrimaryTab">The Ask tab is current.</param>
    /// <param name="isPrimaryTabShowingASubStage">
    /// The Ask tab's own root page (<c>DilemmaPage</c>) is showing its Confirm/options stage —
    /// the two Ask stages are one page toggling which half is visible, not two pushed pages, so
    /// <paramref name="canPopCurrentStack"/> alone cannot see this. Before this parameter existed,
    /// back on that screen fell straight through to <see cref="BackNavigationAction.ExitApp"/> —
    /// the reported defect: the system Back button quit the app from mid-question instead of
    /// returning to Describe. Ignored whenever <paramref name="isOnPrimaryTab"/> is false, since a
    /// sub-stage on a tab that is not even current cannot be the thing back should react to.
    /// </param>
    public static BackNavigationAction Decide(
        bool canPopCurrentStack, bool isOnPrimaryTab, bool isPrimaryTabShowingASubStage = false)
    {
        if (canPopCurrentStack)
            return BackNavigationAction.PopStack;

        if (isOnPrimaryTab && isPrimaryTabShowingASubStage)
            return BackNavigationAction.ReturnToDescribeStage;

        return isOnPrimaryTab ? BackNavigationAction.ExitApp : BackNavigationAction.GoToPrimaryTab;
    }
}
