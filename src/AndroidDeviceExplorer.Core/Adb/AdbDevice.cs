using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AndroidDeviceExplorer.Core.Adb;

/// <summary>One line of the adb server's device list.</summary>
public sealed class AdbDevice
{
    // Wi-Fi serials can contain spaces, e.g. "adb-XYZ (2)._adb-tls-connect._tcp", so the state anchors the match.
    private static readonly Regex Line = new(
        @"^(?<serial>\S.*?)\s+(?<state>device|offline|unauthorized|authorizing|connecting|recovery|rescue|sideload|bootloader|host|detached|no permissions)\b(?<rest>.*)$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Model = new(@"\bmodel:(?<value>\S+)", RegexOptions.CultureInvariant);

    public AdbDevice(string serial, string state, string? model = null)
    {
        Serial = serial;
        State = state;
        ModelName = model;
    }

    public string Serial { get; }

    public string State { get; }

    public string? ModelName { get; }

    public bool IsOnline => State == "device";

    public bool IsEmulator => Serial.StartsWith("emulator-", StringComparison.Ordinal);

    public bool IsNetwork =>
        !IsEmulator && (Serial.Contains("._adb") || Regex.IsMatch(Serial, @":\d+$", RegexOptions.CultureInvariant));

    public static IReadOnlyList<AdbDevice> ParseList(string text) =>
        text.Split('\n')
            .Select(line => Line.Match(line.TrimEnd('\r')))
            .Where(match => match.Success)
            .Select(match =>
            {
                var model = Model.Match(match.Groups["rest"].Value);
                return new AdbDevice(
                    match.Groups["serial"].Value,
                    match.Groups["state"].Value,
                    model.Success ? model.Groups["value"].Value.Replace('_', ' ') : null);
            })
            .ToList();
}
