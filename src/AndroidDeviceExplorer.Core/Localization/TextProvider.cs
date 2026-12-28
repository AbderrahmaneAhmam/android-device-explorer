using System.Globalization;
using System.Resources;

namespace AndroidDeviceExplorer.Core.Localization;

/// <summary>Texts in one language, with English for anything missing. Never touches the thread's culture.</summary>
public sealed class TextProvider
{
    internal static readonly ResourceManager Resources =
        new("AndroidDeviceExplorer.Core.Localization.Strings", typeof(TextProvider).Assembly);

    public TextProvider(CultureInfo culture) => Culture = culture;

    public CultureInfo Culture { get; }

    public bool IsRightToLeft => Culture.TextInfo.IsRightToLeft;

    /// <summary>Bindable from XAML as {Binding Texts[Key]}.</summary>
    public string this[string key] => Resources.GetString(key, Culture) ?? key;

    public string Format(string key, params object[] values) => string.Format(Culture, this[key], values);

    /// <summary>An empty or unknown setting means Visual Studio's language.</summary>
    public static CultureInfo ResolveCulture(string? setting, CultureInfo visualStudioCulture)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return visualStudioCulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(setting!);
        }
        catch (CultureNotFoundException)
        {
            return visualStudioCulture;
        }
    }
}
