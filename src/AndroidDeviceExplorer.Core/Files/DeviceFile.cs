using System;

namespace AndroidDeviceExplorer.Core.Files;

public sealed class DeviceFile
{
    public DeviceFile(string name, bool isFolder, long size, DateTime modified, string permissions)
    {
        Name = name;
        IsFolder = isFolder;
        Size = size;
        Modified = modified;
        Permissions = permissions;
    }

    public string Name { get; }

    public bool IsFolder { get; }

    public long Size { get; }

    /// <summary>Local time.</summary>
    public DateTime Modified { get; }

    public string Permissions { get; }
}

public sealed class DeviceApp
{
    public DeviceApp(string package, bool canOpen)
    {
        Package = package;
        CanOpen = canOpen;
    }

    public string Package { get; }

    /// <summary>False unless the app is a debuggable build.</summary>
    public bool CanOpen { get; }
}

public enum FileError
{
    PermissionDenied,
    NotDebuggable,
    NotFound,
    AlreadyExists,
    DeviceFull,
    Other,
}

/// <summary>A command failed on the device. The message is for logs.</summary>
public sealed class DeviceFileException : Exception
{
    public DeviceFileException(FileError error, string message)
        : base(message) => Error = error;

    public FileError Error { get; }

    internal static DeviceFileException From(string message)
    {
        bool Has(string text) => message.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        var error = Has("not debuggable") || Has("unknown package") ? FileError.NotDebuggable
            : Has("permission denied") || Has("read-only") || Has("not permitted") ? FileError.PermissionDenied
            : Has("no space") ? FileError.DeviceFull
            : Has("file exists") ? FileError.AlreadyExists
            : Has("no such file") ? FileError.NotFound
            : FileError.Other;
        return new DeviceFileException(error, message.Trim());
    }
}
