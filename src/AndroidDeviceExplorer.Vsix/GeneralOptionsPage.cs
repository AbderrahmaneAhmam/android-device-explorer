using System;
using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using AndroidDeviceExplorer.Core.Localization;
using Microsoft.VisualStudio.Shell;

namespace AndroidDeviceExplorer.Vsix;

/// <summary>Tools > Options > Device Explorer for Android. Labels follow Visual Studio's language, like the page around them.</summary>
[Guid("7b4d9e18-c2f5-4067-ae31-58d6b90c7f12")]
public sealed class GeneralOptionsPage : DialogPage
{
    /// <summary>A culture name, or empty for Visual Studio's language.</summary>
    [LocalizedCategory("Options_Category")]
    [LocalizedName("Options_Language")]
    [LocalizedDescription("Options_LanguageDescription")]
    [TypeConverter(typeof(LanguageConverter))]
    public string Language { get; set; } = string.Empty;

    [LocalizedCategory("Options_Category")]
    [LocalizedName("Options_SdkFolder")]
    [LocalizedDescription("Options_SdkFolderDescription")]
    [Editor(typeof(System.Windows.Forms.Design.FolderNameEditor), typeof(System.Drawing.Design.UITypeEditor))]
    public string SdkFolder { get; set; } = string.Empty;

    // Attributes can be read from any thread. Visual Studio sets its language as the default UI culture.
    internal static TextProvider Texts => new(CultureInfo.CurrentUICulture);
}

[AttributeUsage(AttributeTargets.Property)]
internal sealed class LocalizedCategoryAttribute : CategoryAttribute
{
    public LocalizedCategoryAttribute(string key)
        : base(key)
    {
    }

    protected override string GetLocalizedString(string value) => GeneralOptionsPage.Texts[value];
}

[AttributeUsage(AttributeTargets.Property)]
internal sealed class LocalizedNameAttribute : DisplayNameAttribute
{
    public LocalizedNameAttribute(string key)
        : base(key)
    {
    }

    public override string DisplayName => GeneralOptionsPage.Texts[DisplayNameValue];
}

[AttributeUsage(AttributeTargets.Property)]
internal sealed class LocalizedDescriptionAttribute : DescriptionAttribute
{
    public LocalizedDescriptionAttribute(string key)
        : base(key)
    {
    }

    public override string Description => GeneralOptionsPage.Texts[DescriptionValue];
}

/// <summary>Lists each language by its own name.</summary>
internal sealed class LanguageConverter : StringConverter
{
    /// <summary>Add each new translation here.</summary>
    private static readonly string[] Languages = { string.Empty, "en", "fr" };

    public override bool GetStandardValuesSupported(ITypeDescriptorContext context) => true;

    public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) => true;

    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) =>
        new((ICollection)Languages);

    // Without a context the value is being saved or loaded, and must stay a culture name.
    public override object? ConvertTo(
        ITypeDescriptorContext? context, CultureInfo culture, object? value, Type destinationType) =>
        context is not null && destinationType == typeof(string) && value is string name
            ? ToDisplayName(name)
            : base.ConvertTo(context, culture, value, destinationType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo culture, object value) =>
        context is not null && value is string text
            ? Languages.FirstOrDefault(name => ToDisplayName(name) == text) ?? string.Empty
            : base.ConvertFrom(context, culture, value);

    private static string ToDisplayName(string name) =>
        name.Length == 0
            ? GeneralOptionsPage.Texts["Options_LanguageDefault"]
            : CultureInfo.GetCultureInfo(name).NativeName;
}
