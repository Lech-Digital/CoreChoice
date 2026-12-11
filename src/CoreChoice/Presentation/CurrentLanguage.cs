using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// The effective language code ("en" or "pl") for callers that pass it on explicitly — the
/// support screen, the API client. A thin alias of <see cref="Lang.Code"/>, kept so those callers
/// read as what they are asking for.
/// </summary>
public static class CurrentLanguage
{
    public static string Code() => Lang.Code;
}
