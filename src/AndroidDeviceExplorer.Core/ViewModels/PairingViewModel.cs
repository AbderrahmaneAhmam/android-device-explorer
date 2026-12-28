using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Localization;
using AndroidDeviceExplorer.Core.Pairing;

namespace AndroidDeviceExplorer.Core.ViewModels;

/// <summary>The pairing dialog: QR code, PIN and phones on the network. Used on the UI thread.</summary>
public sealed class PairingViewModel : ObservableObject, IDisposable
{
    private static readonly string[] SearchMessages = { "Pair_Searching", "Pair_NothingFound", "Pair_AllConnected" };
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SearchInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan NothingFoundDelay = TimeSpan.FromSeconds(10);

    private readonly IPairingService _pairing;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource? _qr;
    private QrCode? _code;
    private string? _qrMessage;
    private string? _pinMessage;
    private string? _networkMessage;
    private string _address = string.Empty;
    private string _pin = string.Empty;
    private NetworkPhone? _selected;
    private bool _isBusy;

    public PairingViewModel(IPairingService pairing, TextProvider texts, Action<string> log)
    {
        _pairing = pairing;
        _log = log;
        Texts = texts;
        NewCodeCommand = new UiCommand(_ => ShowCodeAsync(), _ => true, e => QrMessage = Explain(e));
        PairCommand = new UiCommand(_ => PairWithPinAsync(), _ => !_isBusy && IsAddress(Address) && IsPin(Pin), e => PinMessage = Explain(e));
        ConnectCommand = new UiCommand(
            phone => ConnectAsync(((NetworkPhone)phone!).Address), phone => !_isBusy && phone is NetworkPhone, e => NetworkMessage = Explain(e));
    }

    /// <summary>Raised when a phone is connected, so the dialog can close.</summary>
    public event Action? Connected;

    public TextProvider Texts { get; }

    public UiCommand NewCodeCommand { get; }

    public UiCommand PairCommand { get; }

    /// <summary>Parameter: the phone.</summary>
    public UiCommand ConnectCommand { get; }

    public ObservableCollection<NetworkPhone> ReadyToPair { get; } = new();

    public ObservableCollection<NetworkPhone> ReadyToConnect { get; } = new();

    /// <summary>The text to draw as a QR code, or null when it has expired.</summary>
    public string? QrPayload => _code?.Payload;

    public string? QrMessage { get => _qrMessage; private set => Set(ref _qrMessage, value); }

    public string? PinMessage { get => _pinMessage; private set => Set(ref _pinMessage, value); }

    public string? NetworkMessage { get => _networkMessage; private set => Set(ref _networkMessage, value); }

    public string Address
    {
        get => _address;
        set
        {
            Set(ref _address, value);
            PairCommand.Refresh();
        }
    }

    public string Pin
    {
        get => _pin;
        set
        {
            Set(ref _pin, value);
            PairCommand.Refresh();
        }
    }

    public NetworkPhone? SelectedPhone
    {
        get => _selected;
        set
        {
            Set(ref _selected, value);
            if (value is not null)
            {
                Address = value.Address;
            }
        }
    }

    public void Start()
    {
        _ = NewCodeCommand.ExecuteAsync();
        _ = new UiCommand(_ => SearchAsync(), _ => true, e => NetworkMessage = Explain(e)).ExecuteAsync();
    }

    public void Dispose()
    {
        _closed.Cancel();
        SetCode(null);
    }

    private async Task ShowCodeAsync()
    {
        _qr?.Cancel();
        using var current = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _qr = current;
        current.CancelAfter(CodeLifetime);
        var code = new QrCode();
        SetCode(code);
        QrMessage = Texts["Pair_QrWaiting"];
        var context = SynchronizationContext.Current;
        try
        {
            var result = await _pairing.PairAsync(
                code,
                () =>
                {
                    current.CancelAfter(CodeLifetime); // the scan was in time, so let pairing finish
                    if (context is null)
                    {
                        QrMessage = Texts["Pair_Pairing"];
                    }
                    else
                    {
                        context.Post(_ => QrMessage = Texts["Pair_Pairing"], null);
                    }
                },
                current.Token);
            SetCode(null);
            QrMessage = Finish(result, "Pair_QrFailed");
        }
        catch (OperationCanceledException) when (ReferenceEquals(_qr, current) && !_closed.IsCancellationRequested)
        {
            SetCode(null);
            QrMessage = Texts["Pair_QrExpired"];
        }
        finally
        {
            if (ReferenceEquals(_qr, current))
            {
                _qr = null;
            }
        }
    }

    private async Task PairWithPinAsync()
    {
        SetBusy(true);
        PinMessage = Texts["Pair_Pairing"];
        try
        {
            var result = await _pairing.PairAsync(Address.Trim(), Pin.Trim(), _closed.Token);
            PinMessage = Finish(result, "Pair_PinFailed");
            if (result == PairingResult.PairingRefused)
            {
                Pin = string.Empty; // the phone shows a new one, at the same address
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ConnectAsync(string address)
    {
        SetBusy(true);
        NetworkMessage = Texts["Pair_Connecting"];
        try
        {
            if (await _pairing.ConnectAsync(address, _closed.Token))
            {
                Connected?.Invoke();
            }
            else
            {
                NetworkMessage = Texts["Pair_ConnectFailed"];
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task SearchAsync()
    {
        var started = DateTime.UtcNow;
        NetworkMessage = Texts["Pair_Searching"];
        while (true)
        {
            var phones = await _pairing.SearchAsync(_closed.Token);

            // A phone that scanned the QR code is handled there.
            Update(ReadyToPair, phones.Where(p => p.IsPairing && !p.Name.StartsWith("studio-", StringComparison.Ordinal)));
            Update(ReadyToConnect, phones.Where(p => !p.IsPairing && !p.IsConnected));
            if (!_isBusy)
            {
                if (ReadyToConnect.Count > 0 || ReadyToPair.Count > 0)
                {
                    // Only replaces messages about the search, not the result of a connection.
                    if (SearchMessages.Any(key => NetworkMessage == Texts[key]))
                    {
                        NetworkMessage = null;
                    }
                }
                else if (phones.Count > 0)
                {
                    NetworkMessage = Texts["Pair_AllConnected"];
                }
                else if (DateTime.UtcNow - started > NothingFoundDelay)
                {
                    NetworkMessage = Texts["Pair_NothingFound"];
                }
            }

            await Task.Delay(SearchInterval, _closed.Token);
        }
    }

    private string? Finish(PairingResult result, string refusedKey)
    {
        if (result == PairingResult.Connected)
        {
            Connected?.Invoke();
            return Texts["Pair_Connected"];
        }

        return Texts[result == PairingResult.PairingRefused ? refusedKey : "Pair_NotConnected"];
    }

    private string Explain(Exception error)
    {
        _log($"Pairing failed: {error.GetType().Name}");
        return Texts[error is AdbException ? "Notice_AdbUnavailable" : "Error_Other"];
    }

    private void SetCode(QrCode? code)
    {
        _code = code;
        RaiseChanged(nameof(QrPayload));
    }

    private void SetBusy(bool value)
    {
        _isBusy = value;
        PairCommand.Refresh();
        ConnectCommand.Refresh();
    }

    // Unchanged phones are kept, or the user would lose the selection every two seconds.
    private static void Update(ObservableCollection<NetworkPhone> shown, IEnumerable<NetworkPhone> found)
    {
        var phones = found.ToList();
        foreach (var gone in shown.Where(s => phones.All(p => p.Address != s.Address)).ToList())
        {
            shown.Remove(gone);
        }

        foreach (var added in phones.Where(p => shown.All(s => s.Address != p.Address)))
        {
            shown.Add(added);
        }
    }

    private static bool IsPin(string value) => Regex.IsMatch(value.Trim(), "^[0-9]{6}$");

    private static bool IsAddress(string value) => Regex.IsMatch(value.Trim(), @"^[A-Za-z0-9.\-]+:[0-9]{1,5}$");
}
