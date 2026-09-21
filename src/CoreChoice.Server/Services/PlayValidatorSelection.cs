namespace CoreChoice.Server.Services;

internal enum PlayValidatorChoice
{
    GooglePlay,
    Development,
}

/// <summary>
/// Chooses the purchase validator. A pure function rather than an inline branch in the composition
/// root, so the rule that Production must never run unvalidated is covered by a test instead of by
/// a comment. PurePrep's ADR 0001 records what happens otherwise: a dev validator returning true
/// for any token, registered unconditionally, with two separate comments asserting it was never
/// used in production.
/// </summary>
internal static class PlayValidatorSelection
{
    public static PlayValidatorChoice Select(bool isProduction, PlayOptions options)
    {
        if (options.IsConfigured)
            return PlayValidatorChoice.GooglePlay;

        if (isProduction)
            throw new InvalidOperationException(
                "Google Play purchase validation is not configured. Set Play__ServiceAccountJsonPath " +
                "to a readable service-account JSON key with Android Publisher access. Refusing to " +
                "start: without it the server would have no way to tell a real purchase from a " +
                "forged token, and POST /api/billing/redeem mints analyses.");

        return PlayValidatorChoice.Development;
    }
}
