namespace AndroidDeviceExplorer.Core.Devices;

public enum DeviceStatus
{
    Online,
    Offline,
    Unauthorized,
    Starting,
    Stopped,
}

public enum DeviceConnection
{
    Usb,
    WiFi,
    Emulator,
}

/// <summary>A phone or emulator as shown to the user. Immutable.</summary>
public sealed class AndroidDevice
{
    public AndroidDevice(
        string id, string name, string? androidVersion, DeviceConnection connection, DeviceStatus status)
    {
        Id = id;
        Name = name;
        AndroidVersion = androidVersion;
        Connection = connection;
        Status = status;
    }

    /// <summary>The adb serial, or "avd:" plus the name for a stopped emulator.</summary>
    public string Id { get; }

    public string Name { get; }

    public string? AndroidVersion { get; }

    public DeviceConnection Connection { get; }

    public DeviceStatus Status { get; }
}
