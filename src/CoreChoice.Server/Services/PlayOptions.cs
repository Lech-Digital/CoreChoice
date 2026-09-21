namespace CoreChoice.Server.Services;

/// <summary>Google Play Developer API configuration. Bound from the "Play" configuration section.</summary>
internal sealed class PlayOptions
{
    public const string SectionName = "Play";

    /// <summary>The app's Play package name. Must match the AAB uploaded to the Play Console.</summary>
    public string PackageName { get; set; } = "com.adziusmaster.corechoice";

    /// <summary>Path to the mounted service-account JSON key file.</summary>
    public string? ServiceAccountJsonPath { get; set; }

    /// <summary>
    /// Positive opt-in to run the dev validator (which accepts any non-empty token) when no key is
    /// configured. Defaults to false, so the dangerous state is unreachable by configuration rather
    /// than by convention — see <see cref="PlayValidatorSelection"/>. A developer running locally
    /// without a key must set this explicitly (e.g. <c>Play__AllowDevValidator=true</c>).
    /// </summary>
    public bool AllowDevValidator { get; set; }

    /// <summary>True only when real Google validation can actually be performed.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ServiceAccountJsonPath)
        && !string.IsNullOrWhiteSpace(PackageName)
        && File.Exists(ServiceAccountJsonPath);
}
