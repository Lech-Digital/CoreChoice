namespace CoreChoice.Localization;

/// <summary>
/// <c>Text="{loc:Translate SettingsTitle}"</c>: the string for the language in effect when the page
/// is built. A language switch rebuilds the root page (see <c>LanguageService</c>), which is what
/// re-runs every one of these.
/// </summary>
[ContentProperty(nameof(Key))]
[AcceptEmptyServiceProvider]
public sealed class TranslateExtension : IMarkupExtension<string>
{
    public string Key { get; set; } = string.Empty;

    public string ProvideValue(IServiceProvider serviceProvider) =>
        string.IsNullOrEmpty(Key) ? string.Empty : AppResources.Get(Key);

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) =>
        ProvideValue(serviceProvider);
}
