using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Devices;
using AndroidDeviceExplorer.Core.Localization;

namespace AndroidDeviceExplorer.Core.ViewModels;

/// <summary>The tool window's content. All members are used on the UI thread.</summary>
public sealed class DeviceListViewModel : ObservableObject
{
    private readonly IDeviceService _service;
    private bool _isActive;
    private bool _hasList;
    private AdbError? _error;
    private string? _notice;
    private DeviceViewModel? _selected;

    /// <param name="service">The live device list.</param>
    /// <param name="files">The explorer that follows the selected device.</param>
    /// <param name="user">Dialogs.</param>
    /// <param name="texts">The language of the window.</param>
    /// <param name="runOnUiThread">Queues an action on the UI thread, in order.</param>
    public DeviceListViewModel(
        IDeviceService service, FileExplorerViewModel files, IUserInteraction user, TextProvider texts, Action<Action> runOnUiThread)
    {
        _service = service;
        Files = files;
        Texts = texts;
        service.DevicesChanged += devices => runOnUiThread(() => Show(devices));
        service.ErrorChanged += error => runOnUiThread(() =>
        {
            _error = error;
            UpdateNotice();
        });
        PairCommand = new UiCommand(
            _ =>
            {
                user.ShowPairing();
                return System.Threading.Tasks.Task.CompletedTask;
            },
            _ => _isActive,
            _ => { });
        UpdateNotice();
    }

    public FileExplorerViewModel Files { get; }

    public UiCommand PairCommand { get; }

    public DeviceViewModel? SelectedDevice
    {
        get => _selected;
        set
        {
            Set(ref _selected, value);
            UpdateFiles();
        }
    }

    public TextProvider Texts { get; }

    public ObservableCollection<DeviceViewModel> Devices { get; } = new();

    /// <summary>The one message shown above the list, or null.</summary>
    public string? Notice { get => _notice; private set => Set(ref _notice, value); }

    /// <summary>Follows the solution: tracking runs only while it has an Android project.</summary>
    public void SetActive(bool isActive)
    {
        if (_isActive == isActive)
        {
            return;
        }

        _isActive = isActive;
        PairCommand.Refresh();
        if (isActive)
        {
            _service.Start();
        }
        else
        {
            _service.Stop();
            Devices.Clear();
            SelectedDevice = null;
            _hasList = false;
            _error = null;
        }

        UpdateNotice();
    }

    private void Show(IReadOnlyList<AndroidDevice> devices)
    {
        if (!_isActive)
        {
            return; // queued before the stop
        }

        // Rows are updated in place to keep the user's selection.
        for (var i = Devices.Count - 1; i >= 0; i--)
        {
            if (devices.All(device => device.Id != Devices[i].Id))
            {
                Devices.RemoveAt(i);
            }
        }

        for (var i = 0; i < devices.Count; i++)
        {
            var current = Devices.FirstOrDefault(row => row.Id == devices[i].Id);
            if (current is null)
            {
                Devices.Insert(i, new DeviceViewModel(devices[i], Texts));
                continue;
            }

            current.Update(devices[i]);
            var index = Devices.IndexOf(current);
            if (index != i)
            {
                Devices.Move(index, i);
            }
        }

        _hasList = true;
        if (SelectedDevice is null || !Devices.Contains(SelectedDevice))
        {
            SelectedDevice = Devices.FirstOrDefault(row => row.Status == DeviceStatus.Online);
        }

        UpdateFiles();
        UpdateNotice();
    }

    private void UpdateFiles() =>
        Files.SetDevice(_selected is { Status: DeviceStatus.Online } device ? device.Id : null);

    private void UpdateNotice()
    {
        var key = !_isActive ? "Notice_NoAndroidProject"
            : _error == AdbError.AdbNotFound ? "Notice_AdbNotFound"
            : _error is not null ? "Notice_AdbUnavailable"
            : !_hasList ? "Notice_Searching"
            : Devices.Count == 0 ? "Notice_NoDevices"
            : null;
        Notice = key is null ? null : Texts[key];
    }
}
