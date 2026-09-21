namespace CoreChoice.Server.Services;

internal enum PlayValidatorChoice
{
    GooglePlay,
    Development,
}

/// <summary>
/// Chooses the purchase validator. A small, testable function rather than an inline branch in the
/// composition root, so the rule that a server must never run unvalidated is covered by a test
/// instead of by a comment — it does touch the filesystem, via <see cref="PlayOptions.IsConfigured"/>,
/// so "pure" would overstate it. PurePrep's ADR 0001 records what happens otherwise: a dev validator
/// returning true for any token, registered unconditionally, with two separate comments asserting it
/// was never used in production.
///
/// The choice does not look at the environment name at all: it throws whenever no key is configured
/// and <see cref="PlayOptions.AllowDevValidator"/> is not set, in Production or anywhere else. A
/// server accepting forged tokens must be unreachable by configuration — a positive opt-in — not by
/// convention, where <c>ASPNETCORE_ENVIRONMENT=Staging</c>, or any typo that is not the literal
/// string <c>Production</c>, used to leave the dev validator running unnoticed.
/// </summary>
internal static class PlayValidatorSelection
{
    public static PlayValidatorChoice Select(PlayOptions options)
    {
        if (options.IsConfigured)
            return PlayValidatorChoice.GooglePlay;

        if (!options.AllowDevValidator)
            throw new InvalidOperationException(
                "Google Play purchase validation is not configured. Set Play__ServiceAccountJsonPath " +
                "to a readable service-account JSON key (and Play__PackageName to match it) with " +
                "Android Publisher access. Refusing to start: without it the server would have no " +
                "way to tell a real purchase from a forged token, and POST /api/billing/redeem mints " +
                "analyses. Running locally without a key? Set Play__AllowDevValidator=true to opt in " +
                "to the dev validator, which accepts any non-empty token.");

        return PlayValidatorChoice.Development;
    }
}
