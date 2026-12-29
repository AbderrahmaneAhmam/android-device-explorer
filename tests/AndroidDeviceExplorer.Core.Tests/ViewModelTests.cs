using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Devices;
using AndroidDeviceExplorer.Core.Localization;
using AndroidDeviceExplorer.Core.ViewModels;

namespace AndroidDeviceExplorer.Core.Tests;

public class ViewModelTests
{
    private readonly FakeService _service = new();
    private readonly DeviceListViewModel _viewModel;

    public ViewModelTests()
    {
        var texts = new TextProvider(CultureInfo.GetCultureInfo("fr-FR"));
        var user = new FakeUser();
        var files = new FileExplorerViewModel(new FakeAdb(), texts, user, action => action(), _ => { }, "unused");
        _viewModel = new DeviceListViewModel(_service, files, user, texts, action => action(), _ => { });
    }

    [Fact]
    public void Files_follow_the_selected_online_device()
    {
        _viewModel.SetActive(true);
        _service.Raise(Device("a", DeviceStatus.Offline), Device("b"));
        Assert.Equal("b", _viewModel.SelectedDevice!.Id);
        Assert.True(_viewModel.Files.HasDevice);

        _service.Raise(Device("a", DeviceStatus.Offline), Device("b", DeviceStatus.Offline));
        Assert.Equal("b", _viewModel.SelectedDevice!.Id);
        Assert.False(_viewModel.Files.HasDevice);

        _viewModel.SetActive(false);
        Assert.Null(_viewModel.SelectedDevice);
    }

    [Fact]
    public void Tracks_only_while_the_solution_has_an_android_project()
    {
        Assert.False(_service.IsStarted);
        Assert.Contains(".NET MAUI", _viewModel.Notice);

        _viewModel.SetActive(true);
        Assert.True(_service.IsStarted);
        _service.Raise(Device("a"));
        Assert.Single(_viewModel.Devices);

        _viewModel.SetActive(false);
        Assert.False(_service.IsStarted);
        _service.Raise(Device("late"));
        Assert.Empty(_viewModel.Devices);
        Assert.Contains(".NET MAUI", _viewModel.Notice);
    }

    [Fact]
    public void Keeps_rows_and_order_when_the_list_changes()
    {
        _viewModel.SetActive(true);
        _service.Raise(Device("a"), Device("b"), Device("c"));
        var row = _viewModel.Devices[2];

        _service.Raise(Device("c", DeviceStatus.Unauthorized), Device("d"), Device("a"));

        Assert.Equal(new[] { "c", "d", "a" }, _viewModel.Devices.Select(d => d.Id));
        Assert.Same(row, _viewModel.Devices[0]);
        Assert.Equal("Non autorisé", row.StatusText);
        Assert.NotNull(row.Hint);
        Assert.Equal("Android 11 · USB", row.Details);
    }

    [Fact]
    public void Explains_errors_and_clears_them()
    {
        _viewModel.SetActive(true);
        _service.RaiseError(AdbError.AdbNotFound);
        Assert.Contains("introuvables", _viewModel.Notice);

        _service.RaiseError(null);
        _service.Raise();
        Assert.Contains("Aucun appareil", _viewModel.Notice);

        _service.Raise(Device("a"));
        Assert.Null(_viewModel.Notice);
    }

    [Fact]
    public void Emulator_buttons_follow_its_status()
    {
        _viewModel.SetActive(true);
        _service.Raise(Device("usb"), Emulator(DeviceStatus.Stopped, null));
        var phone = _viewModel.Devices[0];
        var emulator = _viewModel.Devices[1];
        Assert.Equal((false, false), (phone.CanStart, phone.CanStop));
        Assert.Equal((true, false), (emulator.CanStart, emulator.CanStop));
        Assert.Equal("Démarrer Phone 35", emulator.StartText);

        _viewModel.SelectedDevice = emulator;
        _viewModel.StartCommand.Execute(emulator);
        _viewModel.StopCommand.Execute(emulator); // not running yet
        _viewModel.StopCommand.Execute(phone);
        Assert.Equal(new[] { "start avd:Phone_35" }, _service.Calls);

        _service.Raise(Device("usb"), Emulator(DeviceStatus.Starting, null));
        Assert.Equal((false, false), (emulator.CanStart, emulator.CanStop));
        _service.Raise(Emulator(DeviceStatus.Starting, "emulator-5554"), Device("usb"));
        Assert.Equal((false, true), (emulator.CanStart, emulator.CanStop));
        Assert.False(_viewModel.Files.HasDevice);

        // The row the user started stays selected and shows its files.
        _service.Raise(Emulator(DeviceStatus.Online, "emulator-5554"), Device("usb"));
        Assert.Same(emulator, _viewModel.SelectedDevice);
        Assert.True(_viewModel.Files.HasDevice);

        _viewModel.StopCommand.Execute(emulator);
        Assert.Equal("stop avd:Phone_35", _service.Calls.Last());
        _service.Raise(Emulator(DeviceStatus.Stopping, "emulator-5554"));
        Assert.Equal((false, false), (emulator.CanStart, emulator.CanStop));
        Assert.False(_viewModel.Files.HasDevice);
    }

    [Fact]
    public void Shows_why_an_emulator_did_not_start_until_the_next_try()
    {
        _viewModel.SetActive(true);
        _service.Raise(Emulator(DeviceStatus.Stopped, null));
        var row = _viewModel.Devices[0];

        _service.Failure = new EmulatorException("code 1", "Not enough space");
        _viewModel.StartCommand.Execute(row);
        Assert.EndsWith("Not enough space", _viewModel.Notice);

        _service.Failure = new EmulatorException("code 1");
        _viewModel.StartCommand.Execute(row);
        Assert.Contains("fenêtre Sortie", _viewModel.Notice);

        _service.Failure = null;
        _viewModel.StartCommand.Execute(row);
        Assert.Null(_viewModel.Notice);
    }

    private static AndroidDevice Device(string id, DeviceStatus status = DeviceStatus.Online) =>
        new(id, id, "11", DeviceConnection.Usb, status, id);

    private static AndroidDevice Emulator(DeviceStatus status, string? serial) =>
        new("avd:Phone_35", "Phone 35", null, DeviceConnection.Emulator, status, serial);

    private sealed class FakeService : IDeviceService
    {
        public event Action<IReadOnlyList<AndroidDevice>>? DevicesChanged;

        public event Action<AdbError?>? ErrorChanged;

        public bool IsStarted { get; private set; }

        public void Start() => IsStarted = true;

        public void Stop() => IsStarted = false;

        public List<string> Calls { get; } = new();

        public Exception? Failure { get; set; }

        public Task StartEmulatorAsync(string deviceId) => Call("start " + deviceId);

        public Task StopEmulatorAsync(string deviceId) => Call("stop " + deviceId);

        private Task Call(string call)
        {
            Calls.Add(call);
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }

        public void Raise(params AndroidDevice[] devices) => DevicesChanged?.Invoke(devices);

        public void RaiseError(AdbError? error) => ErrorChanged?.Invoke(error);
    }
}
