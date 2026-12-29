namespace AndroidDeviceExplorer.Core.Devices;

public enum DeviceStatus
{
    Online,
    Offline,
    Unauthorized,
    Starting,
    Stopping,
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
        string id, string name, string? androidVersion, DeviceConnection connection, DeviceStatus status,
        string? serial)
    {
        Id = id;
        Name = name;
        AndroidVersion = androidVersion;
        Connection = connection;
        Status = status;
        Serial = serial;
    }

    /// <summary>Stays the same while an emulator starts and stops: "avd:" plus its name. Otherwise the adb serial.</summary>
    public string Id { get; }

    public string Name { get; }

    public string? AndroidVersion { get; }

    public DeviceConnection Connection { get; }

    public DeviceStatus Status { get; }

    /// <summary>Null when adb doesn't see the device, as for a stopped emulator.</summary>
    public string? Serial { get; }
}
