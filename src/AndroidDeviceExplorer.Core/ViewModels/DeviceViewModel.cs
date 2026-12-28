using AndroidDeviceExplorer.Core.Devices;
using AndroidDeviceExplorer.Core.Localization;

namespace AndroidDeviceExplorer.Core.ViewModels;

public sealed class DeviceViewModel : ObservableObject
{
    private readonly TextProvider _texts;
    private string _name = string.Empty;
    private string _details = string.Empty;
    private string _statusText = string.Empty;
    private string? _hint;
    private DeviceStatus _status;

    public DeviceViewModel(AndroidDevice device, TextProvider texts)
    {
        Id = device.Id;
        _texts = texts;
        Update(device);
    }

    public string Id { get; }

    public string Name { get => _name; private set => Set(ref _name, value); }

    public string Details { get => _details; private set => Set(ref _details, value); }

    public DeviceStatus Status { get => _status; private set => Set(ref _status, value); }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    /// <summary>What the user should do next, if anything.</summary>
    public string? Hint { get => _hint; private set => Set(ref _hint, value); }

    public void Update(AndroidDevice device)
    {
        var connection = _texts["Connection_" + device.Connection];
        Name = device.Name;
        Details = device.AndroidVersion is null
            ? connection
            : _texts.Format("Device_Details", device.AndroidVersion, connection);
        Status = device.Status;
        StatusText = _texts["Status_" + device.Status];
        Hint = device.Status == DeviceStatus.Unauthorized ? _texts["Hint_Unauthorized"] : null;
    }
}
