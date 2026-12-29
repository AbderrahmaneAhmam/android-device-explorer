using System;
using System.Collections.Generic;
using System.IO;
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

    /// <summary>
    /// Starts a stopped emulator. Ends when the emulator closes, or fails with <see cref="EmulatorException"/>
    /// if it closes before Android answers.
    /// </summary>
    Task StartEmulatorAsync(string deviceId);

    /// <summary>Closes a running emulator and waits until it is gone.</summary>
    Task StopEmulatorAsync(string deviceId);
}

/// <summary>Keeps the device list live while started. Start and Stop can be repeated.</summary>
public sealed class DeviceService : IDeviceService, IDisposable
{
    private static readonly TimeSpan[] ReconnectDelays =
        new[] { 1, 2, 5, 10 }.Select(seconds => TimeSpan.FromSeconds(seconds)).ToArray();

    private static readonly TimeSpan PropertiesTimeout = TimeSpan.FromSeconds(10);

    // Saving the emulator's state for the next start can take a while on a slow disk.
    private static readonly TimeSpan StopTimeout = TimeSpan.FromMinutes(2);

    private const string EmulatorIdPrefix = "avd:";

    private readonly IAdbClient _adb;
    private readonly AndroidSdk _sdk;
    private readonly IProcessRunner _processes;
    private readonly IEmulatorConsole _console;
    private readonly Action<string> _log;
    private readonly TimeSpan _pollInterval;
    private readonly object _lock = new();
    private readonly Dictionary<string, CancellationTokenSource> _loaders = new();
    private readonly Dictionary<string, DeviceProperties> _properties = new();
    private readonly Dictionary<string, string> _shownConnections = new(); // hardware serial to adb serial
    private readonly Dictionary<string, string> _emulatorNames = new(); // adb serial to emulator name
    private readonly HashSet<string> _starting = new(); // device IDs, until Android answers
    private readonly HashSet<string> _stopping = new(); // device IDs
    private readonly Dictionary<string, Task> _programs = new(); // device ID to the emulator started here, while it runs
    private IReadOnlyList<AdbDevice> _connected = Array.Empty<AdbDevice>();
    private IReadOnlyList<string> _emulators = Array.Empty<string>();
    private CancellationTokenSource? _session;

    public DeviceService(
        IAdbClient adb, AndroidSdk sdk, IProcessRunner processes, IEmulatorConsole console, Action<string> log,
        TimeSpan? pollInterval = null)
    {
        _adb = adb;
        _sdk = sdk;
        _processes = processes;
        _console = console;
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
            _emulatorNames.Clear();
            _connected = Array.Empty<AdbDevice>();
        }
    }

    public void Dispose() => Stop();

    public async Task StartEmulatorAsync(string deviceId)
    {
        if (!deviceId.StartsWith(EmulatorIdPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"'{deviceId}' isn't an emulator.", nameof(deviceId));
        }

        var emulator = _sdk.FindEmulator() ?? throw new EmulatorException("emulator.exe wasn't found in any SDK folder.");
        lock (_lock)
        {
            if (!_starting.Add(deviceId))
            {
                return;
            }
        }

        PublishCurrent();
        var name = deviceId.Substring(EmulatorIdPrefix.Length);
        string? reason = null;
        try
        {
            _log($"Starting the emulator {name}: {emulator}");
            var program = _processes.RunProgramAsync(
                emulator, $"-avd \"{name}\"", line => reason = ReadReason(line) ?? reason);
            lock (_lock)
            {
                _programs[deviceId] = program;
            }

            var exitCode = await program.ConfigureAwait(false);
            bool hasStarted;
            lock (_lock)
            {
                hasStarted = !_starting.Contains(deviceId);
            }

            if (exitCode != 0 && !hasStarted)
            {
                throw new EmulatorException($"The emulator {name} ended with code {exitCode}: {reason}", reason);
            }
        }
        finally
        {
            lock (_lock)
            {
                _starting.Remove(deviceId);
                _programs.Remove(deviceId);
            }

            PublishCurrent();
        }
    }

    public async Task StopEmulatorAsync(string deviceId)
    {
        string? serial;
        Task? program;
        lock (_lock)
        {
            serial = BuildList().FirstOrDefault(device => device.Id == deviceId)?.Serial;
            if (serial is null || !_stopping.Add(deviceId))
            {
                return;
            }

            _programs.TryGetValue(deviceId, out program);
            _starting.Remove(deviceId); // so that closing it now isn't a failure to start
        }

        PublishCurrent();
        try
        {
            _log($"Stopping the emulator {deviceId} ({serial})");
            using var timeout = new CancellationTokenSource(StopTimeout);
            await _console.StopAsync(serial, timeout.Token).ConfigureAwait(false);

            // The program ends some seconds after its connections, and can't be started again before that.
            while (IsConnected(serial) || program is { IsCompleted: false })
            {
                await Task.Delay(_pollInterval, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException e)
        {
            throw new TimeoutException($"The emulator {deviceId} is still running.", e);
        }
        finally
        {
            lock (_lock)
            {
                _stopping.Remove(deviceId);
            }

            PublishCurrent();
        }
    }

    /// <summary>The emulator prints "ERROR | reason" and, before older messages, "PANIC: reason".</summary>
    private static string? ReadReason(string line)
    {
        var end = line.IndexOfAny(new[] { '|', ':' });
        return end > 0 && line.Substring(0, end).Trim() is "ERROR" or "FATAL" or "PANIC"
            ? line.Substring(end + 1).Trim()
            : null;
    }

    private bool IsConnected(string serial)
    {
        lock (_lock)
        {
            return _connected.Any(device => device.Serial == serial);
        }
    }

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

            foreach (var serial in _emulatorNames.Keys.Where(serial => devices.All(d => d.Serial != serial)).ToList())
            {
                _emulatorNames.Remove(serial);
            }

            foreach (var device in devices.Where(d => d.IsEmulator && !_emulatorNames.ContainsKey(d.Serial)))
            {
                _ = Task.Run(() => LoadEmulatorNameAsync(device.Serial, cancellationToken));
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

    /// <summary>Lets the user recognize and stop an emulator while Android is still starting in it.</summary>
    private async Task LoadEmulatorNameAsync(string serial, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(PropertiesTimeout);
            var name = await _console.GetNameAsync(serial, timeout.Token).ConfigureAwait(false);
            lock (_lock)
            {
                if (cancellationToken.IsCancellationRequested || _connected.All(device => device.Serial != serial))
                {
                    return;
                }

                _emulatorNames[serial] = name;
            }

            Publish(cancellationToken);
        }
        catch (Exception e) when (e is AdbException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                _log($"The name of {serial} couldn't be read yet: {e.Message}"); // Android gives it later
            }
        }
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
                    if (device.IsEmulator && properties.EmulatorName is { } name)
                    {
                        _emulatorNames[device.Serial] = name;
                        _starting.Remove(EmulatorIdPrefix + name);
                    }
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

    private void PublishCurrent()
    {
        lock (_lock)
        {
            if (_session is not null)
            {
                Publish(_session.Token);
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
        var devices = new List<AndroidDevice>();
        var ids = new HashSet<string>();
        foreach (var device in _connected.Where(IsShown))
        {
            // The same emulator can run twice in read-only mode. The second one is listed by its serial.
            var id = _emulatorNames.TryGetValue(device.Serial, out var name) && ids.Add(EmulatorIdPrefix + name)
                ? EmulatorIdPrefix + name
                : device.Serial;
            devices.Add(ToDevice(device, id, name));
        }

        devices.AddRange(_emulators
            .Where(name => !ids.Contains(EmulatorIdPrefix + name))
            .Select(name =>
            {
                var id = EmulatorIdPrefix + name;
                var status = _stopping.Contains(id) ? DeviceStatus.Stopping
                    : _starting.Contains(id) ? DeviceStatus.Starting
                    : DeviceStatus.Stopped;
                return new AndroidDevice(id, ToDisplayName(name), null, DeviceConnection.Emulator, status, null);
            }));
        return devices;
    }

    /// <summary>
    /// adb can hold two Wi-Fi connections to one phone: its own, and one made by address.
    /// The first one read stays in the list while it is online, so the selection doesn't jump.
    /// </summary>
    private bool IsShown(AdbDevice device)
    {
        // Until its name is known, a starting emulator would be listed twice: by name and by serial.
        if (device.IsEmulator && _starting.Count > 0 && !_emulatorNames.ContainsKey(device.Serial)
            && !_properties.ContainsKey(device.Serial))
        {
            return false;
        }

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

    private AndroidDevice ToDevice(AdbDevice device, string id, string? emulatorName)
    {
        _properties.TryGetValue(device.Serial, out var properties);
        var name = emulatorName is not null
            ? ToDisplayName(emulatorName)
            : properties?.Name is { Length: > 0 } known ? known : device.ModelName ?? device.Serial;
        var connection = device.IsEmulator ? DeviceConnection.Emulator
            : device.IsNetwork ? DeviceConnection.WiFi
            : DeviceConnection.Usb;
        var status = device.State switch
        {
            _ when _stopping.Contains(id) => DeviceStatus.Stopping,
            "device" when device.IsEmulator && properties?.IsBooted != true => DeviceStatus.Starting,
            "device" => DeviceStatus.Online,
            "unauthorized" => DeviceStatus.Unauthorized,
            "authorizing" or "connecting" => DeviceStatus.Starting,
            "offline" when _starting.Contains(id) => DeviceStatus.Starting,
            _ => DeviceStatus.Offline,
        };
        return new AndroidDevice(id, name, properties?.AndroidVersion, connection, status, device.Serial);
    }

    private static string ToDisplayName(string emulatorName) => emulatorName.Replace('_', ' ');
}
