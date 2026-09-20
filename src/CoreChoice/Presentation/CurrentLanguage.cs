using System.Globalization;
using CoreChoice.Application;

namespace CoreChoice.Presentation;

/// <summary>
/// The one place that reads <see cref="CultureInfo.CurrentUICulture"/> to resolve which of the
/// seven shipped languages is in effect right now. <see cref="LanguageChoice"/> itself is
/// deliberately ambient-free (see its own doc comment: "ambient culture cannot be varied reliably
/// inside a test run"), so this thin wrapper — the only reader of ambient culture this feature
/// needs — lives in the app project instead, for pages that need the effective language code
/// (today, only <see cref="SupportPage"/>'s two callers).
/// </summary>
public static class CurrentLanguage
{
    public static string Code() =>
        LanguageChoice.Resolve(storedCode: null, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
}
