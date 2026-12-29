using System;

namespace AndroidDeviceExplorer.Core.Devices;

/// <summary>An emulator that couldn't be started. The message is English and meant for logs.</summary>
public sealed class EmulatorException : Exception
{
    public EmulatorException(string message, string? reason = null)
        : base(message) => Reason = reason;

    /// <summary>What the emulator itself reported, in English, or null.</summary>
    public string? Reason { get; }
}
