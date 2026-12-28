using System;
using System.Globalization;
using AndroidDeviceExplorer.Core.Files;

namespace AndroidDeviceExplorer.Core.ViewModels;

public sealed class FileRowViewModel
{
    public FileRowViewModel(DeviceFile file, CultureInfo culture)
    {
        File = file;
        SizeText = file.IsFolder ? string.Empty : FormatSize(file.Size, culture);
        ModifiedText = file.Modified.ToString("g", culture);
    }

    public DeviceFile File { get; }

    public string Name => File.Name;

    public bool IsFolder => File.IsFolder;

    public string SizeText { get; }

    public string ModifiedText { get; }

    public string Permissions => File.Permissions;

    internal static string FormatSize(long bytes, CultureInfo culture)
    {
        var french = culture.TwoLetterISOLanguageName == "fr";
        var units = french ? new[] { "o", "Ko", "Mo", "Go", "To" } : new[] { "B", "KB", "MB", "GB", "TB" };
        var unit = bytes < 1024 ? 0 : Math.Min((int)Math.Log(bytes, 1024), units.Length - 1);
        return (bytes / Math.Pow(1024, unit)).ToString(unit == 0 ? "N0" : "N1", culture) + " " + units[unit];
    }
}

/// <summary>Shared storage, or one app.</summary>
public sealed class PlaceViewModel
{
    public PlaceViewModel(string title, string? package, bool canOpen)
    {
        Title = title;
        Package = package;
        CanOpen = canOpen;
    }

    public string Title { get; }

    public string? Package { get; }

    public bool CanOpen { get; }

    public override string ToString() => Title; // read by screen readers and text search
}
