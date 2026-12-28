using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AndroidDeviceExplorer.Core.Adb;

/// <summary>Finds the SDK tools, trying the user's choice first and the usual folders last.</summary>
public sealed class AndroidSdk
{
    private readonly Func<IEnumerable<string?>> _candidates;
    private readonly Func<string, bool> _fileExists;

    public AndroidSdk(Func<IEnumerable<string?>> candidates, Func<string, bool>? fileExists = null)
    {
        _candidates = candidates;
        _fileExists = fileExists ?? File.Exists;
    }

    public string? FindAdb() => Find("platform-tools", "adb.exe");

    public string? FindEmulator() => Find("emulator", "emulator.exe");

    public static IEnumerable<string?> GetDefaultFolders()
    {
        yield return Environment.GetEnvironmentVariable("ANDROID_HOME");
        yield return Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Android", "android-sdk");
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");
    }

    private string? Find(string folder, string file) =>
        _candidates()
            .Where(root => !string.IsNullOrWhiteSpace(root)
                && root!.IndexOfAny(Path.GetInvalidPathChars()) < 0
                && Path.IsPathRooted(root))
            .Select(root => Path.Combine(root!, folder, file))
            .FirstOrDefault(_fileExists);
}
