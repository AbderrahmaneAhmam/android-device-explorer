using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AndroidDeviceExplorer.Core.Files;

public static class DevicePath
{
    private static readonly string[] ReservedNames =
        new[] { "CON", "PRN", "AUX", "NUL" }
            .Concat(Enumerable.Range(1, 9).SelectMany(n => new[] { "COM" + n, "LPT" + n })).ToArray();

    public static string Combine(string folder, string name) => folder.TrimEnd('/') + "/" + name;

    public static string GetParent(string path)
    {
        var end = path.TrimEnd('/').LastIndexOf('/');
        return end <= 0 ? "/" : path.Substring(0, end);
    }

    public static bool IsValidName(string name) =>
        name.Trim().Length > 0 && name is not ("." or "..") && name.IndexOfAny(new[] { '/', '\0', '\n' }) < 0;

    /// <summary>
    /// True for an app's root folder and for folders that Android itself relies on. They are never renamed or deleted.
    /// </summary>
    public static bool IsProtected(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                parts.RemoveRange(Math.Max(0, parts.Count - 1), Math.Min(1, parts.Count));
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        // The same shared storage under its other name.
        if (parts.Count >= 3 && parts[0] == "storage" && parts[1] is "emulated" or "self")
        {
            parts.RemoveRange(0, 3);
            parts.Insert(0, "sdcard");
        }

        return parts.Count <= 1
            || (parts[0] == "storage" && parts.Count == 2)
            || (parts[0] == "data" && parts.Count <= (parts[1] is "user" or "user_de" ? 4 : 3))
            || (parts[0] == "sdcard" && parts[1].Equals("Android", StringComparison.OrdinalIgnoreCase) && parts.Count <= 3);
    }

    /// <summary>
    /// A safe Windows name for a device file. Device names are untrusted: they must not reach another folder.
    /// </summary>
    public static string ToWindowsName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
        return safe.Length == 0 ? "_"
            : ReservedNames.Contains(safe.Split('.')[0], StringComparer.OrdinalIgnoreCase) ? "_" + safe
            : safe;
    }

    /// <summary>"photo.jpg" becomes "photo (2).jpg", then "photo (3).jpg", until the name is free.</summary>
    public static string MakeUnique(string name, Func<string, bool> exists)
    {
        var dot = name.LastIndexOf('.');
        var stem = dot > 0 ? name.Substring(0, dot) : name;
        var extension = dot > 0 ? name.Substring(dot) : string.Empty;
        return Enumerable.Range(2, int.MaxValue - 2).Select(n => $"{stem} ({n}){extension}").First(n => !exists(n));
    }
}
