using System.Globalization;
using System.Resources;

namespace CoreChoice.Localization;

/// <summary>
/// Accessor over the embedded <c>AppResources.resx</c> string tables (English neutral, Polish
/// satellite). Same shape as PurePrep's. MAUI-free: <see cref="ResourceManager"/> is plain .NET, so
/// this file and the two resx files are linked into <c>CoreChoice.App.Tests</c> as well, and every
/// view model that uses it stays testable — in Polish too, through <see cref="Lang.Use"/>.
///
/// Lookups use <see cref="Lang.Culture"/>, not the thread's culture directly, so the test override
/// reaches these strings exactly as it reaches the composer tables.
/// </summary>
public static class AppResources
{
    private static readonly ResourceManager Manager = CreateManager();

    private static ResourceManager CreateManager()
    {
        var assembly = typeof(AppResources).Assembly;
        // The neutral table is compiled as "<something>.AppResources.resources"; discovering the
        // prefix keeps this correct in the app and in the test assembly that links the same files.
        var manifest = Array.Find(assembly.GetManifestResourceNames(),
            n => n.EndsWith("AppResources.resources", StringComparison.Ordinal));
        var baseName = manifest is null
            ? "CoreChoice.Resources.Localization.AppResources"
            : manifest[..^".resources".Length];
        return new ResourceManager(baseName, assembly);
    }

    /// <summary>The string for <paramref name="key"/> in the language in effect; the key itself if
    /// it is missing, so a typo shows up on screen instead of as a blank.</summary>
    public static string Get(string key) =>
        Manager.GetString(key, Lang.Culture) ?? key;

    /// <summary>Looks up and formats a string, formatting numbers for the language in effect.</summary>
    public static string Format(string key, params object[] args) =>
        string.Format(Lang.Culture, Get(key), args);

    /// <summary>The string for an explicit language, regardless of the one in effect.</summary>
    public static string Get(string key, string languageCode) =>
        Manager.GetString(key, Lang.CultureFor(languageCode)) ?? key;
}
