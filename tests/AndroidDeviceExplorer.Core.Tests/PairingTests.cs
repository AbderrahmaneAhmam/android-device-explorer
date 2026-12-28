using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Localization;
using AndroidDeviceExplorer.Core.Pairing;
using AndroidDeviceExplorer.Core.ViewModels;

namespace AndroidDeviceExplorer.Core.Tests;

public class PairingTests
{
    private const string Pairing = "\t_adb-tls-pairing._tcp\t10.0.0.5:4000\n";
    private const string Connect = "adb-XYZ\t_adb-tls-connect._tcp\t10.0.0.5:5000\n";

    private static readonly CancellationToken None = CancellationToken.None;

    private readonly FakeAdb _adb = new();
    private readonly PairingService _service;

    public PairingTests() =>
        _service = new PairingService(_adb, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(200), TimeSpan.Zero);

    [Fact]
    public void Codes_are_random_and_use_the_scanned_format()
    {
        var code = new QrCode();
        Assert.Matches("^WIFI:T:ADB;S:studio-[A-Za-z0-9]{10};P:[A-Za-z0-9]{12};;$", code.Payload);
        Assert.NotEqual(code.Payload, new QrCode().Payload);
    }

    [Fact]
    public void Search_tells_pairing_waiting_and_connected_phones_apart()
    {
        var phones = PairingService.Parse(
            "studio-a" + Pairing + Connect + "adb-B\t_adb-tls-connect._tcp.\t10.0.0.6:1\nold\t_adb._tcp\t10.0.0.7:5555\n",
            "adb-XYZ._adb-tls-connect._tcp\tdevice\n10.0.0.6:1\toffline\n");

        Assert.Equal(
            new[] { ("studio-a", true, false), ("adb-XYZ", false, true), ("adb-B", false, false) },
            phones.Select(p => (p.Name, p.IsPairing, p.IsConnected)));
        Assert.Equal("10.0.0.5", phones[0].Host);
    }

    [Fact]
    public async Task Qr_waits_for_its_own_phone_then_pairs_and_connects()
    {
        var code = new QrCode();
        var searches = 0;
        _adb.Query = request =>
            request == "host:mdns:services" ? (++searches < 3 ? "studio-other" + Pairing : code.Name + Pairing + Connect)
            : request.StartsWith("host:pair:") ? "Successfully paired to 10.0.0.5:4000 [guid=adb-XYZ]"
            : request.StartsWith("host:connect:") ? "connected to 10.0.0.5:5000"
            : string.Empty;
        var scanned = 0;

        Assert.Equal(PairingResult.Connected, await _service.PairAsync(code, () => scanned++, None));

        Assert.Equal(1, scanned);
        Assert.Contains($"host:pair:{code.Password}:10.0.0.5:4000", _adb.Requests);
        Assert.Contains("host:connect:10.0.0.5:5000", _adb.Requests);
    }

    [Fact]
    public async Task Phone_connected_by_adb_itself_is_not_connected_twice()
    {
        _adb.Query = request =>
            request == "host:mdns:services" ? Connect
            : request == "host:devices" ? "adb-XYZ._adb-tls-connect._tcp\tdevice\n"
            : "Successfully paired";

        Assert.Equal(PairingResult.Connected, await _service.PairAsync("10.0.0.5:4000", "123456", None));
        Assert.DoesNotContain(_adb.Requests, r => r.StartsWith("host:connect:"));
    }

    [Fact]
    public async Task Connection_that_adb_is_still_making_is_waited_for()
    {
        var service = new PairingService(_adb, TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        var checks = 0;
        _adb.Query = request =>
            request == "host:mdns:services" ? Connect
            : request == "host:devices" ? "adb-XYZ._adb-tls-connect._tcp\t" + (++checks < 4 ? "offline\n" : "device\n")
            : request.StartsWith("host:pair:") ? "Successfully paired"
            : "connected to 10.0.0.5:5000";

        Assert.Equal(PairingResult.Connected, await service.PairAsync("10.0.0.5:4000", "123456", None));
        Assert.Equal(4, checks);
        Assert.DoesNotContain(_adb.Requests, r => r.StartsWith("host:connect:"));
    }

    [Fact]
    public async Task Refusal_and_missing_connection_are_different()
    {
        _adb.Query = request => request.StartsWith("host:pair:") ? "Failed: Wrong password or connection was dropped." : string.Empty;
        Assert.Equal(PairingResult.PairingRefused, await _service.PairAsync("10.0.0.5:4000", "000000", None));

        _adb.Query = _ => throw new AdbException(AdbError.RequestRefused, "no");
        Assert.Equal(PairingResult.PairingRefused, await _service.PairAsync("10.0.0.5:4000", "000000", None));

        _adb.Query = request => request.StartsWith("host:pair:") ? "Successfully paired" : string.Empty;
        Assert.Equal(PairingResult.PairedNotConnected, await _service.PairAsync("10.0.0.5:4000", "123456", None));
    }

    [Fact]
    public async Task Dialog_checks_the_pin_and_keeps_the_address_after_a_wrong_one()
    {
        _adb.Query = _ => "Failed";
        using var dialog = new PairingViewModel(_service, new TextProvider(CultureInfo.GetCultureInfo("en-US")), _ => { });
        dialog.Address = " 10.0.0.5:4000 ";
        dialog.Pin = "12345";
        Assert.False(dialog.PairCommand.CanExecute(null));
        dialog.Pin = "123456";
        Assert.True(dialog.PairCommand.CanExecute(null));

        await dialog.PairCommand.ExecuteAsync();

        Assert.Contains("PIN", dialog.PinMessage);
        Assert.Equal(string.Empty, dialog.Pin);
        Assert.Equal(" 10.0.0.5:4000 ", dialog.Address);

        var closed = false;
        dialog.Connected += () => closed = true;
        _adb.Query = _ => "connected to x";
        await dialog.ConnectCommand.ExecuteAsync(new NetworkPhone("n", "10.0.0.5:5000", false));
        Assert.True(closed);
    }
}
