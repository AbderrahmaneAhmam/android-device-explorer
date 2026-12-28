using System;
using System.Linq;

namespace AndroidDeviceExplorer.Core.Devices;

/// <summary>What one shell call reports about an online device.</summary>
internal sealed class DeviceProperties
{
    // One property per line, in the order Parse reads them. The emulator name moved in newer images.
    public const string Command =
        "getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.build.version.release; "
        + "getprop sys.boot_completed; getprop ro.boot.qemu.avd_name; getprop ro.kernel.qemu.avd_name";

    private DeviceProperties(string name, string? androidVersion, bool isBooted, string? emulatorName)
    {
        Name = name;
        AndroidVersion = androidVersion;
        IsBooted = isBooted;
        EmulatorName = emulatorName;
    }

    public string Name { get; }

    public string? AndroidVersion { get; }

    public bool IsBooted { get; }

    public string? EmulatorName { get; }

    public static DeviceProperties Parse(string output)
    {
        var lines = output.Split('\n').Select(line => line.Trim()).ToArray();
        string? Line(int index) => index < lines.Length && lines[index].Length > 0 ? lines[index] : null;

        var maker = Line(0);
        var model = Line(1) ?? string.Empty;
        var name = maker is null || model.StartsWith(maker, StringComparison.OrdinalIgnoreCase)
            ? model
            : $"{maker} {model}".Trim();
        return new DeviceProperties(name, Line(2), Line(3) == "1", Line(4) ?? Line(5));
    }
}
