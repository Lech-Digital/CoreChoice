using System.Globalization;
using CoreChoice.Application;
using CoreChoice.Localization;

namespace CoreChoice.Services;

/// <summary>
/// Owns the app's language: the stored choice in <see cref="Preferences"/>, the OS language, and
/// the thread UI culture. Makes no decisions of its own — <see cref="LanguageChoice.Resolve"/> does.
///
/// Localised XAML resolves its strings when a page is built, so a change only reaches pages that
/// are rebuilt. <see cref="Set"/> therefore asks <see cref="App"/> to rebuild its root
/// (<see cref="RootRebuildRequested"/>), which lands the person back on the Ask tab in the new
/// language. Test answers are stored as they are given, so nothing in progress is lost.
/// </summary>
public sealed class LanguageService : ILanguageStore
{
    private const string PreferenceKey = "corechoice_language";

    public string StoredCode => Preferences.Default.Get(PreferenceKey, string.Empty);

    /// <summary>Raised after a new language is applied; <see cref="App"/> rebuilds its root page.</summary>
    public event EventHandler? RootRebuildRequested;

    /// <summary>Applies the stored choice. Called once at startup, before any page is built.</summary>
    public void Apply() => ApplyCode(StoredCode);

    public void Set(string code)
    {
        var stored = LanguageChoice.IsSupported(code) ? code.ToLowerInvariant() : string.Empty;
        if (stored == StoredCode) return;

        Preferences.Default.Set(PreferenceKey, stored);
        ApplyCode(stored);
        RootRebuildRequested?.Invoke(this, EventArgs.Empty);
    }

    private static void ApplyCode(string stored)
    {
        var resolved = LanguageChoice.Resolve(stored, OsTwoLetterCode());
        var culture = Lang.CultureFor(resolved);

        // UI culture only: number and date formatting elsewhere keeps following the phone, as it
        // did before the app had a language setting of its own.
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    private static string? OsTwoLetterCode()
    {
        try
        {
            // The phone's own language, not whatever this process last set: Java's default locale
            // is untouched by the .NET cultures assigned here, so switching back to System after
            // Polski still finds the phone's language.
#if ANDROID
            return Java.Util.Locale.Default?.Language;
#else
            return CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
#endif
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }
}
