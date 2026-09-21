namespace CoreChoice.Server.Services;

/// <summary>Google Play Developer API configuration. Bound from the "Play" configuration section.</summary>
internal sealed class PlayOptions
{
    public const string SectionName = "Play";

    /// <summary>The app's Play package name. Must match the AAB uploaded to the Play Console.</summary>
    public string PackageName { get; set; } = "com.adziusmaster.corechoice";

    /// <summary>Path to the mounted service-account JSON key file.</summary>
    public string? ServiceAccountJsonPath { get; set; }

    /// <summary>True only when real Google validation can actually be performed.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ServiceAccountJsonPath) && File.Exists(ServiceAccountJsonPath);
}
