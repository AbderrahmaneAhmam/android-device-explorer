using System;

namespace AndroidDeviceExplorer.Core.Adb;

public enum AdbError
{
    /// <summary>No adb.exe in any known SDK folder.</summary>
    AdbNotFound,

    /// <summary>The adb server can't be reached or started.</summary>
    ServerUnavailable,

    /// <summary>The server answered FAIL.</summary>
    RequestRefused,

    /// <summary>The connection ended before the reply was complete.</summary>
    ConnectionLost,

    /// <summary>The device lacks a feature the operation needs.</summary>
    DeviceTooOld,
}

/// <summary>A typed adb failure. The message is English and meant for logs, never for the user.</summary>
public sealed class AdbException : Exception
{
    public AdbException(AdbError error, string message, Exception? inner = null)
        : base(message, inner) => Error = error;

    public AdbError Error { get; }
}
