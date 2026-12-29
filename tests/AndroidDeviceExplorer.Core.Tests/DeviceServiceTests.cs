using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Devices;

namespace AndroidDeviceExplorer.Core.Tests;

public class DeviceServiceTests
{
    private readonly FakeAdb _adb = new();
    private readonly FakeProcesses _processes = new();
    private readonly FakeConsole _console = new();
    private readonly BlockingCollection<IReadOnlyList<AndroidDevice>> _lists = new();
    private readonly BlockingCollection<AdbError?> _errors = new();

    [Fact]
    public void Shows_phone_details_and_stopped_emulators()
    {
        _adb.Devices = new[] { new AdbDevice("1.2.3.4:5", "device"), new AdbDevice("usb1", "unauthorized") };
        _adb.Shell = _ => "Xiaomi\nM2103K19G\n11\n1\n\n\n";
        using var service = Create();

        service.Start();

        var list = WaitFor(l => l.Count == 4 && l[0].AndroidVersion is not null);
        Assert.Equal(("Xiaomi M2103K19G", "11", DeviceConnection.WiFi, DeviceStatus.Online),
            (list[0].Name, list[0].AndroidVersion, list[0].Connection, list[0].Status));
        Assert.Equal((DeviceConnection.Usb, DeviceStatus.Unauthorized), (list[1].Connection, list[1].Status));
        Assert.Equal(new[] { "avd:Phone_35", "avd:Pixel_36" }, list.Skip(2).Select(d => d.Id));
        Assert.All(list.Skip(2), d => Assert.Equal(DeviceStatus.Stopped, d.Status));
    }

    [Fact]
    public void Emulator_is_starting_until_android_has_booted()
    {
        var booted = false;
        _adb.Devices = new[] { new AdbDevice("emulator-5554", "device") };
        _adb.Shell = _ => $"Google\nsdk\n15\n{(booted ? "1" : string.Empty)}\nPhone_35\n\n";
        using var service = Create();

        service.Start();

        var starting = WaitFor(l => l.Any(d => d.Name == "Phone 35" && d.Serial == "emulator-5554"));
        Assert.Equal(DeviceStatus.Starting, starting[0].Status);
        booted = true;
        var online = WaitFor(l => l[0].Status == DeviceStatus.Online && l.Count == 2);
        Assert.Equal(new[] { "avd:Phone_35", "avd:Pixel_36" }, online.Select(d => d.Id));
    }

    [Fact]
    public void Starts_the_server_only_when_none_is_running()
    {
        _adb.IsRunning = false;
        using var service = Create();
        service.Start();
        WaitForTracking(_errors);
        Assert.Contains(@"C:\sdk\platform-tools\adb.exe start-server", _processes.Commands);

        var others = new FakeProcesses();
        using var second = new DeviceService(new FakeAdb(), Sdk(true), others, new FakeConsole(), _ => { });
        using var errors = new BlockingCollection<AdbError?>();
        second.ErrorChanged += errors.Add;
        second.Start();
        WaitForTracking(errors);
        Assert.DoesNotContain(others.Commands, c => c.Contains("start-server"));
    }

    [Fact]
    public void Phone_with_two_wifi_connections_is_listed_once()
    {
        const string ByAddress = "10.0.0.5:5000";
        const string ByAdb = "adb-XYZ._adb-tls-connect._tcp";
        _adb.Shell = serial => "a\nb\n11\n1\n\n\n" + (serial == "10.0.0.6:1" ? "OTHER" : "XYZ") + "\n";
        _adb.Devices = new[] { new AdbDevice(ByAdb, "device") };
        using var service = Create();
        service.Start();
        WaitFor(l => l.Count == 3 && l[0].AndroidVersion is not null);

        // The second connection comes first in adb's list. USB and other phones stay.
        _adb.Change(
            new AdbDevice(ByAddress, "device"), new AdbDevice(ByAdb, "device"),
            new AdbDevice("XYZ", "device"), new AdbDevice("10.0.0.6:1", "device"));
        var list = WaitFor(l => l.Count == 5 && l.Take(3).All(d => d.AndroidVersion is not null));
        Assert.Equal(new[] { ByAdb, "XYZ", "10.0.0.6:1" }, list.Take(3).Select(d => d.Id));

        _adb.Change(new AdbDevice(ByAddress, "device"), new AdbDevice(ByAdb, "offline"));
        WaitFor(l => l[0].Id == ByAddress && l[0].Status == DeviceStatus.Online);
    }

    [Fact]
    public async Task Emulator_keeps_one_row_from_start_to_stop()
    {
        var booted = false;
        _adb.Shell = _ => $"Google\nsdk\n15\n{(booted ? "1" : string.Empty)}\nPhone_35\n\n";
        using var service = Create();
        service.Start();
        WaitForTracking(_errors);
        WaitFor(l => l.Count == 2);

        var running = service.StartEmulatorAsync("avd:Phone_35");
        WaitFor(l => l[0].Status == DeviceStatus.Starting);
        Assert.Contains("C:\\sdk\\emulator\\emulator.exe -avd \"Phone_35\"", _processes.Commands);
        await service.StartEmulatorAsync("avd:Phone_35"); // a second click does nothing
        Assert.Single(_processes.Commands, c => c.Contains("-avd "));

        // adb sees it before its name can be read.
        _adb.Change(new AdbDevice("emulator-5554", "offline"));
        var list = WaitFor(_ => true);
        Assert.Equal(new[] { "avd:Phone_35", "avd:Pixel_36" }, list.Select(d => d.Id));
        Assert.Equal(DeviceStatus.Starting, list[0].Status);

        _adb.Change(new AdbDevice("emulator-5554", "device"));
        WaitFor(l => l[0].Serial == "emulator-5554" && l[0].Status == DeviceStatus.Starting && l.Count == 2);
        booted = true;
        WaitFor(l => l[0].Status == DeviceStatus.Online);

        var stopping = service.StopEmulatorAsync("avd:Phone_35");
        WaitFor(l => l[0].Status == DeviceStatus.Stopping);
        Assert.Equal(new[] { "emulator-5554" }, _console.Stopped);
        _console.Closed.SetResult(true);
        _adb.Change(new AdbDevice("emulator-5554", "offline"));
        list = WaitFor(_ => true);
        Assert.Equal(new[] { "avd:Phone_35", "avd:Pixel_36" }, list.Select(d => d.Id));
        Assert.Equal(DeviceStatus.Stopping, list[0].Status);

        // adb no longer sees it, but it can't be started again until its program has ended.
        _adb.Change();
        await Task.Delay(200);
        Assert.False(stopping.IsCompleted);
        Assert.Equal(DeviceStatus.Stopping, WaitFor(l => l[0].Serial is null)[0].Status);
        _processes.Exit.SetResult(1); // it had started, so this isn't a failure to start
        await stopping;
        await running;
        WaitFor(l => l.Count == 2 && l[0].Status == DeviceStatus.Stopped);
    }

    [Fact]
    public async Task Emulator_can_be_stopped_before_android_answers()
    {
        _console.Name = "Phone_35";
        using var service = Create();
        service.Start();
        WaitForTracking(_errors);
        WaitFor(l => l.Count == 2);
        var running = service.StartEmulatorAsync("avd:Phone_35");
        _adb.Change(new AdbDevice("emulator-5554", "offline"));
        var list = WaitFor(l => l[0].Serial == "emulator-5554");
        Assert.Equal((2, "avd:Phone_35", DeviceStatus.Starting), (list.Count, list[0].Id, list[0].Status));

        var stopping = service.StopEmulatorAsync("avd:Phone_35");
        WaitFor(l => l[0].Status == DeviceStatus.Stopping);
        _console.Closed.SetResult(true);
        _processes.Exit.SetResult(1);
        _adb.Change();

        await stopping;
        await running; // no error: the user asked for it
        WaitFor(l => l.Count == 2 && l[0].Status == DeviceStatus.Stopped);
    }

    [Fact]
    public async Task Reports_why_an_emulator_did_not_start()
    {
        using var service = Create();
        service.Start();
        WaitFor(l => l.Count == 2);
        _processes.ProgramOutput = new[]
        {
            "INFO         | Checking system compatibility:",
            "ERROR        | Not enough space to create userdata partition. Available: 1 MB at C:\\x, need 2 MB.",
            "INFO         | bye",
        };
        _processes.Exit.SetResult(1);

        var error = await Assert.ThrowsAsync<EmulatorException>(() => service.StartEmulatorAsync("avd:Phone_35"));

        Assert.Equal("Not enough space to create userdata partition. Available: 1 MB at C:\\x, need 2 MB.", error.Reason);
        WaitFor(l => l[0].Status == DeviceStatus.Starting);
        WaitFor(l => l[0].Status == DeviceStatus.Stopped);
    }

    [Fact]
    public void Reports_a_missing_sdk()
    {
        _adb.IsRunning = false;
        using var service = Create(hasSdk: false);

        service.Start();

        Assert.True(_errors.TryTake(out var error, TimeSpan.FromSeconds(10)));
        Assert.Equal(AdbError.AdbNotFound, error);
    }

    [Fact]
    public async Task Stop_ends_tracking_and_start_resumes_it()
    {
        _adb.Devices = new[] { new AdbDevice("usb1", "device") };
        _adb.Shell = _ => "a\nb\n11\n1\n\n\n";
        using var service = Create();
        service.Start();
        WaitFor(l => l.Count == 3 && l[0].AndroidVersion is not null);

        service.Stop();
        while (_lists.TryTake(out _))
        {
        }

        await Task.Delay(200);
        Assert.Empty(_lists);

        service.Start();
        WaitFor(l => l.Count == 3 && l[0].AndroidVersion is not null);
    }

    private DeviceService Create(bool hasSdk = true)
    {
        var service = new DeviceService(_adb, Sdk(hasSdk), _processes, _console, _ => { }, TimeSpan.FromMilliseconds(20));
        service.DevicesChanged += _lists.Add;
        service.ErrorChanged += _errors.Add;
        return service;
    }

    private static AndroidSdk Sdk(bool exists) => new(() => new[] { @"C:\sdk" }, _ => exists);

    private IReadOnlyList<AndroidDevice> WaitFor(Func<IReadOnlyList<AndroidDevice>, bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return _lists.GetConsumingEnumerable(timeout.Token).First(condition);
    }

    /// <summary>Tracking starts after the server check. The emulator list arrives independently, so it proves nothing.</summary>
    private static void WaitForTracking(BlockingCollection<AdbError?> errors)
    {
        Assert.True(errors.TryTake(out var error, TimeSpan.FromSeconds(10)));
        Assert.Null(error);
    }

    private sealed class FakeAdb : IAdbClient
    {
        private Action<IReadOnlyList<AdbDevice>>? _onChanged;

        public bool IsRunning { get; set; } = true;

        public IReadOnlyList<AdbDevice> Devices { get; set; } = Array.Empty<AdbDevice>();

        public Func<string, string> Shell { get; set; } = _ => string.Empty;

        public void Change(params AdbDevice[] devices) => _onChanged!(devices);

        public Task<bool> IsServerRunningAsync(CancellationToken cancellationToken) => Task.FromResult(IsRunning);

        public Task TrackDevicesAsync(
            Action<IReadOnlyList<AdbDevice>> onChanged, CancellationToken cancellationToken)
        {
            _onChanged = onChanged;
            onChanged(Devices);
            return Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public Task<ShellResult> ShellAsync(
            string serial, string command, Stream? input, Stream? output, CancellationToken cancellationToken) =>
            Task.FromResult(new ShellResult(Shell(serial), string.Empty, 0));

        public Task<string> QueryAsync(string service, CancellationToken cancellationToken) => Task.FromResult(string.Empty);
    }

    private sealed class FakeConsole : IEmulatorConsole
    {
        public ConcurrentQueue<string> Stopped { get; } = new();

        /// <summary>Null when the console doesn't answer.</summary>
        public string? Name { get; set; }

        public Task<string> GetNameAsync(string serial, CancellationToken cancellationToken) =>
            Name is null
                ? Task.FromException<string>(new AdbException(AdbError.ServerUnavailable, "no console"))
                : Task.FromResult(Name);

        public TaskCompletionSource<bool> Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task StopAsync(string serial, CancellationToken cancellationToken)
        {
            Stopped.Enqueue(serial);
            return Closed.Task;
        }
    }

    private sealed class FakeProcesses : IProcessRunner
    {
        public ConcurrentQueue<string> Commands { get; } = new();

        public string[] ProgramOutput { get; set; } = Array.Empty<string>();

        public TaskCompletionSource<int> Exit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<int> RunProgramAsync(string fileName, string arguments, Action<string> onOutputLine)
        {
            Commands.Enqueue($"{fileName} {arguments}");
            Array.ForEach(ProgramOutput, onOutputLine);
            return Exit.Task;
        }

        public Task<string> RunAsync(string fileName, string arguments, CancellationToken cancellationToken)
        {
            Commands.Enqueue($"{fileName} {arguments}");
            return Task.FromResult(
                arguments == "-list-avds" ? "INFO    | Storing crashdata\r\nPhone_35\r\nPixel_36\r\n" : string.Empty);
        }
    }
}
