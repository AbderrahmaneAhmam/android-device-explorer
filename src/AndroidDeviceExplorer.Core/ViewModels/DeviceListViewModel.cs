using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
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
    private string? _failure;
    private DeviceViewModel? _selected;

    /// <param name="service">The live device list.</param>
    /// <param name="files">The explorer that follows the selected device.</param>
    /// <param name="user">Dialogs.</param>
    /// <param name="texts">The language of the window.</param>
    /// <param name="runOnUiThread">Queues an action on the UI thread, in order.</param>
    /// <param name="log">Receives details that aren't shown to the user.</param>
    public DeviceListViewModel(
        IDeviceService service, FileExplorerViewModel files, IUserInteraction user, TextProvider texts, Action<Action> runOnUiThread,
        Action<string> log)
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
                return Task.CompletedTask;
            },
            _ => _isActive,
            _ => { });
        StartCommand = CreateEmulatorCommand(service.StartEmulatorAsync, row => row.CanStart, "Error_EmulatorStart");
        StopCommand = CreateEmulatorCommand(service.StopEmulatorAsync, row => row.CanStop, "Error_EmulatorStop");
        UpdateNotice();

        UiCommand CreateEmulatorCommand(Func<string, Task> action, Func<DeviceViewModel, bool> isAllowed, string errorKey) => new(
            row =>
            {
                if (row is not DeviceViewModel device || !isAllowed(device))
                {
                    return Task.CompletedTask;
                }

                ShowFailure(null);
                return action(device.Id);
            },
            _ => true, // WPF doesn't ask again when the row changes, so the button is hidden instead
            e =>
            {
                log($"{e.GetType().Name}: {e.Message}");
                ShowFailure(e is EmulatorException { Reason: { } reason }
                    ? texts.Format("Error_EmulatorStartReason", reason)
                    : texts[errorKey]);
            });
    }

    public FileExplorerViewModel Files { get; }

    public UiCommand PairCommand { get; }

    /// <summary>Starts the emulator given as parameter. Its row shows the button only when that makes sense.</summary>
    public UiCommand StartCommand { get; }

    public UiCommand StopCommand { get; }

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
            _failure = null;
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
        Files.SetDevice(_selected is { Status: DeviceStatus.Online } device ? device.Serial : null);

    private void ShowFailure(string? message)
    {
        _failure = message;
        UpdateNotice();
    }

    private void UpdateNotice()
    {
        var key = !_isActive ? "Notice_NoAndroidProject"
            : _error == AdbError.AdbNotFound ? "Notice_AdbNotFound"
            : _error is not null ? "Notice_AdbUnavailable"
            : !_hasList ? "Notice_Searching"
            : Devices.Count == 0 ? "Notice_NoDevices"
            : null;
        Notice = key is null ? _failure : Texts[key];
    }
}
