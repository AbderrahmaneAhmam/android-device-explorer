using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        _viewModel = new DeviceListViewModel(_service, files, user, texts, action => action());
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

    private static AndroidDevice Device(string id, DeviceStatus status = DeviceStatus.Online) =>
        new(id, id, "11", DeviceConnection.Usb, status);

    private sealed class FakeService : IDeviceService
    {
        public event Action<IReadOnlyList<AndroidDevice>>? DevicesChanged;

        public event Action<AdbError?>? ErrorChanged;

        public bool IsStarted { get; private set; }

        public void Start() => IsStarted = true;

        public void Stop() => IsStarted = false;

        public void Raise(params AndroidDevice[] devices) => DevicesChanged?.Invoke(devices);

        public void RaiseError(AdbError? error) => ErrorChanged?.Invoke(error);
    }
}
