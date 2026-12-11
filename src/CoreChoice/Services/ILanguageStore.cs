namespace CoreChoice.Services;

/// <summary>
/// The MAUI-free surface of <see cref="LanguageService"/>, for <c>SettingsViewModel</c>: the stored
/// choice ("" for System, "en", "pl") and a way to change it. Same split as <see cref="IThemeStore"/>.
/// </summary>
public interface ILanguageStore
{
    /// <summary>The stored choice: empty for "follow the phone", otherwise a shipped code.</summary>
    string StoredCode { get; }

    /// <summary>Persists <paramref name="code"/>, applies it, and rebuilds the interface in it.</summary>
    void Set(string code);
}
