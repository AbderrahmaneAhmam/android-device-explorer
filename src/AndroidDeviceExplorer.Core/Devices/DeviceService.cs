using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;

namespace AndroidDeviceExplorer.Core.Devices;

public interface IDeviceService
{
    /// <summary>Raised on a background thread with the full list.</summary>
    event Action<IReadOnlyList<AndroidDevice>>? DevicesChanged;

    /// <summary>Raised on a background thread. Null means adb works again.</summary>
    event Action<AdbError?>? ErrorChanged;

    void Start();

    void Stop();
}

/// <summary>Keeps the device list live while started. Start and Stop can be repeated.</summary>
public sealed class DeviceService : IDeviceService, IDisposable
{
    private static readonly TimeSpan[] ReconnectDelays =
        new[] { 1, 2, 5, 10 }.Select(seconds => TimeSpan.FromSeconds(seconds)).ToArray();

    private static readonly TimeSpan PropertiesTimeout = TimeSpan.FromSeconds(10);

    private readonly IAdbClient _adb;
    private readonly AndroidSdk _sdk;
    private readonly IProcessRunner _processes;
    private readonly Action<string> _log;
    private readonly TimeSpan _pollInterval;
    private readonly object _lock = new();
    private readonly Dictionary<string, CancellationTokenSource> _loaders = new();
    private readonly Dictionary<string, DeviceProperties> _properties = new();
    private readonly Dictionary<string, string> _shownConnections = new(); // hardware serial to adb serial
    private IReadOnlyList<AdbDevice> _connected = Array.Empty<AdbDevice>();
    private IReadOnlyList<string> _emulators = Array.Empty<string>();
    private CancellationTokenSource? _session;

    public DeviceService(
        IAdbClient adb, AndroidSdk sdk, IProcessRunner processes, Action<string> log, TimeSpan? pollInterval = null)
    {
        _adb = adb;
        _sdk = sdk;
        _processes = processes;
        _log = log;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(2);
    }

    public event Action<IReadOnlyList<AndroidDevice>>? DevicesChanged;

    public event Action<AdbError?>? ErrorChanged;

    public void Start()
    {
        CancellationToken token;
        lock (_lock)
        {
            if (_session is not null)
            {
                return;
            }

            _session = new CancellationTokenSource();
            token = _session.Token;
        }

        _ = Task.Run(() => TrackAsync(token));
        _ = Task.Run(() => ListEmulatorsAsync(token));
    }

    public void Stop()
    {
        lock (_lock)
        {
            _session?.Cancel();
            _session = null;
            _loaders.Clear(); // linked to the session, so already cancelled
            _properties.Clear();
            _shownConnections.Clear();
            _connected = Array.Empty<AdbDevice>();
        }
    }

    public void Dispose() => Stop();

    private async Task TrackAsync(CancellationToken cancellationToken)
    {
        var failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await EnsureServerAsync(cancellationToken).ConfigureAwait(false);
                await _adb.TrackDevicesAsync(
                    devices =>
                    {
                        failures = 0;
                        ErrorChanged?.Invoke(null);
                        OnConnectedChanged(devices, cancellationToken);
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                _log($"Device tracking stopped: {e.Message}");
                OnConnectedChanged(Array.Empty<AdbDevice>(), cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                {
                    ErrorChanged?.Invoke((e as AdbException)?.Error ?? AdbError.ServerUnavailable);
                }
            }

            try
            {
                var delay = ReconnectDelays[Math.Min(failures++, ReconnectDelays.Length - 1)];
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task EnsureServerAsync(CancellationToken cancellationToken)
    {
        // A running server is always used as is: another adb version would restart it and cut debugging sessions.
        if (await _adb.IsServerRunningAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var adb = _sdk.FindAdb()
            ?? throw new AdbException(AdbError.AdbNotFound, "adb.exe wasn't found in any SDK folder.");
        _log($"Starting the adb server: {adb}");
        await _processes.RunAsync(adb, "start-server", cancellationToken).ConfigureAwait(false);
    }

    private async Task ListEmulatorsAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_sdk.FindEmulator() is not { } emulator)
            {
                return;
            }

            var output = await _processes.RunAsync(emulator, "-list-avds", cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                // The tool can print "INFO    | ..." lines. Emulator names never contain spaces.
                _emulators = output.Split('\n')
                    .Select(line => line.Trim())
                    .Where(line => line.Length > 0 && !line.Contains(' '))
                    .ToList();
            }

            Publish(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception e)
        {
            _log($"Emulators couldn't be listed: {e.Message}");
        }
    }

    private void OnConnectedChanged(IReadOnlyList<AdbDevice> devices, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _connected = devices;
            var online = new HashSet<string>(devices.Where(d => d.IsOnline).Select(d => d.Serial));
            foreach (var serial in _loaders.Keys.Where(serial => !online.Contains(serial)).ToList())
            {
                _loaders[serial].Cancel();
                _loaders.Remove(serial);
                _properties.Remove(serial);
            }

            foreach (var device in devices.Where(d => d.IsOnline && !_loaders.ContainsKey(d.Serial)))
            {
                var loader = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _loaders[device.Serial] = loader;
                _ = Task.Run(() => LoadPropertiesAsync(device, loader.Token));
            }
        }

        Publish(cancellationToken);
    }

    /// <summary>Repeats until the device is read, and for an emulator until Android has finished starting.</summary>
    private async Task LoadPropertiesAsync(AdbDevice device, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(PropertiesTimeout);
                var result = await _adb
                    .ShellAsync(device.Serial, DeviceProperties.Command, timeout.Token).ConfigureAwait(false);
                var properties = DeviceProperties.Parse(result.Output);
                lock (_lock)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    _properties[device.Serial] = properties;
                }

                Publish(cancellationToken);
                if (!device.IsEmulator || properties.IsBooted)
                {
                    return;
                }
            }
            catch (Exception e) when (e is AdbException or OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                _log($"Properties of {device.Serial} couldn't be read: {e.Message}");
            }

            try
            {
                await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Publish(CancellationToken cancellationToken)
    {
        // Raised inside the lock so that lists reach the subscriber in order. Subscribers only queue work.
        lock (_lock)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                DevicesChanged?.Invoke(BuildList());
            }
        }
    }

    private List<AndroidDevice> BuildList()
    {
        var devices = _connected.Where(IsShown).Select(ToDevice).ToList();
        var running = new HashSet<string>(_properties.Values.Select(p => p.EmulatorName).OfType<string>());
        devices.AddRange(_emulators
            .Where(name => !running.Contains(name))
            .Select(name => new AndroidDevice(
                "avd:" + name, ToDisplayName(name), null, DeviceConnection.Emulator, DeviceStatus.Stopped)));
        return devices;
    }

    /// <summary>
    /// adb can hold two Wi-Fi connections to one phone: its own, and one made by address.
    /// The first one read stays in the list while it is online, so the selection doesn't jump.
    /// </summary>
    private bool IsShown(AdbDevice device)
    {
        if (!device.IsNetwork || !device.IsOnline
            || !_properties.TryGetValue(device.Serial, out var properties) || properties.HardwareSerial is not { } hardware)
        {
            return true;
        }

        if (_shownConnections.TryGetValue(hardware, out var shown)
            && _connected.Any(other => other.Serial == shown && other.IsOnline))
        {
            return shown == device.Serial;
        }

        _shownConnections[hardware] = device.Serial;
        return true;
    }

    private AndroidDevice ToDevice(AdbDevice device)
    {
        _properties.TryGetValue(device.Serial, out var properties);
        var name = device.IsEmulator && properties?.EmulatorName is { } emulator
            ? ToDisplayName(emulator)
            : properties?.Name is { Length: > 0 } known ? known : device.ModelName ?? device.Serial;
        var connection = device.IsEmulator ? DeviceConnection.Emulator
            : device.IsNetwork ? DeviceConnection.WiFi
            : DeviceConnection.Usb;
        var status = device.State switch
        {
            "device" when device.IsEmulator && properties?.IsBooted != true => DeviceStatus.Starting,
            "device" => DeviceStatus.Online,
            "unauthorized" => DeviceStatus.Unauthorized,
            "authorizing" or "connecting" => DeviceStatus.Starting,
            _ => DeviceStatus.Offline,
        };
        return new AndroidDevice(device.Serial, name, properties?.AndroidVersion, connection, status);
    }

    private static string ToDisplayName(string emulatorName) => emulatorName.Replace('_', ' ');
}
