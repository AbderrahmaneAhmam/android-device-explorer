using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AndroidDeviceExplorer.Core.Devices;
using AndroidDeviceExplorer.Core.Files;
using AndroidDeviceExplorer.Core.Localization;
using AndroidDeviceExplorer.Core.Projects;

namespace AndroidDeviceExplorer.Core.Tests;

public class LocalizationTests
{
    /// <summary>Add each new translation here.</summary>
    public static IEnumerable<object[]> Languages => new[] { new object[] { "fr" } };

    [Theory]
    [MemberData(nameof(Languages))]
    public void Translations_are_complete(string language)
    {
        var english = Load(CultureInfo.InvariantCulture);
        var translated = Load(CultureInfo.GetCultureInfo(language));

        Assert.Equal(english.Keys.OrderBy(k => k), translated.Keys.OrderBy(k => k));
        Assert.All(english, text => Assert.Equal(Placeholders(text.Value), Placeholders(translated[text.Key])));
        Assert.All(translated.Values, value => Assert.False(string.IsNullOrWhiteSpace(value)));
    }

    [Fact]
    public void Every_status_and_connection_has_a_text()
    {
        var keys = Load(CultureInfo.InvariantCulture).Keys;
        Assert.All(Enum.GetNames(typeof(DeviceStatus)), name => Assert.Contains("Status_" + name, keys));
        Assert.All(Enum.GetNames(typeof(DeviceConnection)), name => Assert.Contains("Connection_" + name, keys));
        Assert.All(Enum.GetNames(typeof(FileError)), name => Assert.Contains("Error_" + name, keys));
    }

    [Fact]
    public void Language_follows_the_setting_then_visual_studio()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("fr", TextProvider.ResolveCulture("fr", english).Name);
        Assert.Same(english, TextProvider.ResolveCulture("", english));
        Assert.Same(english, TextProvider.ResolveCulture("not a language!", english));
        Assert.Equal("En ligne", new TextProvider(CultureInfo.GetCultureInfo("fr-CA"))["Status_Online"]);
    }

    [Fact]
    public void Untranslated_languages_use_english_and_keep_their_direction()
    {
        var arabic = new TextProvider(CultureInfo.GetCultureInfo("ar-MA"));
        Assert.Equal("Online", arabic["Status_Online"]);
        Assert.True(arabic.IsRightToLeft);
    }

    [Theory]
    [InlineData("net10.0-android", true)]
    [InlineData("net9.0-ios;net9.0-Android35.0", true)]
    [InlineData("net9.0-ios; net9.0-windows10.0.19041.0", false)]
    [InlineData("net10.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Finds_android_among_target_frameworks(string? value, bool expected) =>
        Assert.Equal(expected, AndroidTarget.IsIn(value));

    private static Dictionary<string, string> Load(CultureInfo culture) =>
        TextProvider.Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);

    private static string Placeholders(string text) =>
        string.Join(",", Regex.Matches(text, @"\{\d+").Cast<Match>().Select(m => m.Value).OrderBy(v => v));
}
