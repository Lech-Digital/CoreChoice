using System.Globalization;
using System.Runtime.CompilerServices;

namespace CoreChoice.App.Tests;

/// <summary>
/// Most tests assert English copy, so the test run reads the app in English whatever the machine's
/// own language is. Polish is asked for explicitly, per test, with <c>Lang.Use("pl")</c>.
/// </summary>
internal static class EnglishByDefault
{
    [ModuleInitializer]
    internal static void Apply()
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
    }
}
