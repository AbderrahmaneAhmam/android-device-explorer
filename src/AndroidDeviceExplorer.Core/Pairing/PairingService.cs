using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;

namespace AndroidDeviceExplorer.Core.Pairing;

public enum PairingResult
{
    Connected,

    /// <summary>Wrong or expired code, or the phone closed its pairing screen.</summary>
    PairingRefused,

    /// <summary>Paired, but no connection yet. Only the connection needs a retry.</summary>
    PairedNotConnected,
}

/// <summary>A phone announced on the local network by wireless debugging.</summary>
public sealed class NetworkPhone
{
    public NetworkPhone(string name, string address, bool isPairing, bool isConnected = false)
    {
        Name = name;
        Address = address;
        IsPairing = isPairing;
        IsConnected = isConnected;
    }

    public string Name { get; }

    /// <summary>IP address and port.</summary>
    public string Address { get; }

    /// <summary>True while the phone shows its pairing screen, false when it accepts connections.</summary>
    public bool IsPairing { get; }

    /// <summary>True when the phone is already in the device list.</summary>
    public bool IsConnected { get; }

    public string Host => Address.Substring(0, Math.Max(0, Address.LastIndexOf(':')));
}

/// <summary>The name and password in one QR code. Never saved or logged.</summary>
public sealed class QrCode
{
    // Letters and digits only: the QR format gives ; : , \ and quotes a special meaning.
    private const string Characters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    public QrCode()
    {
        Name = "studio-" + Random(10);
        Password = Random(12);
    }

    public string Name { get; }

    public string Password { get; }

    /// <summary>The format Android's wireless debugging screen scans.</summary>
    public string Payload => $"WIFI:T:ADB;S:{Name};P:{Password};;";

    private static string Random(int length)
    {
        using var generator = RandomNumberGenerator.Create();
        var bytes = new byte[length * 4];
        generator.GetBytes(bytes);
        return new string(Enumerable.Range(0, length)
            .Select(i => Characters[(int)(BitConverter.ToUInt32(bytes, i * 4) % (uint)Characters.Length)]).ToArray());
    }
}

public interface IPairingService
{
    Task<IReadOnlyList<NetworkPhone>> SearchAsync(CancellationToken cancellationToken);

    /// <summary>Waits for a phone to scan the code, then pairs and connects.</summary>
    /// <param name="code">The code on screen.</param>
    /// <param name="onScanned">Called when a phone has scanned it.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    Task<PairingResult> PairAsync(QrCode code, Action onScanned, CancellationToken cancellationToken);

    Task<PairingResult> PairAsync(string address, string pin, CancellationToken cancellationToken);

    Task<bool> ConnectAsync(string address, CancellationToken cancellationToken);
}

/// <summary>Pairs through the adb server. Codes go over its local socket, so they never show in a process list.</summary>
public sealed class PairingService : IPairingService
{
    private readonly IAdbClient _adb;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _ownConnectDelay;

    public PairingService(
        IAdbClient adb, TimeSpan? pollInterval = null, TimeSpan? connectTimeout = null, TimeSpan? ownConnectDelay = null)
    {
        _adb = adb;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(1);
        _connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(12);
        _ownConnectDelay = ownConnectDelay ?? TimeSpan.FromSeconds(4);
    }

    public async Task<IReadOnlyList<NetworkPhone>> SearchAsync(CancellationToken cancellationToken)
    {
        var services = await _adb.QueryAsync("host:mdns:services", cancellationToken).ConfigureAwait(false);
        var devices = await _adb.QueryAsync("host:devices", cancellationToken).ConfigureAwait(false);
        return Parse(services, devices);
    }

    public async Task<PairingResult> PairAsync(QrCode code, Action onScanned, CancellationToken cancellationToken)
    {
        while (true)
        {
            var phone = (await SearchAsync(cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(p => p.IsPairing && p.Name == code.Name);
            if (phone is not null)
            {
                onScanned();
                return await PairAsync(phone.Address, code.Password, cancellationToken).ConfigureAwait(false);
            }

            await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<PairingResult> PairAsync(string address, string pin, CancellationToken cancellationToken)
    {
        string reply;
        try
        {
            reply = await _adb.QueryAsync($"host:pair:{pin}:{address}", cancellationToken).ConfigureAwait(false);
        }
        catch (AdbException e) when (e.Error == AdbError.RequestRefused)
        {
            return PairingResult.PairingRefused;
        }

        if (!reply.StartsWith("Successfully paired", StringComparison.OrdinalIgnoreCase))
        {
            return PairingResult.PairingRefused;
        }

        // The connection uses another port, which the phone announces separately.
        var host = new NetworkPhone(string.Empty, address, true).Host;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_connectTimeout);
        Stopwatch? announced = null;
        try
        {
            while (true)
            {
                foreach (var phone in (await SearchAsync(timeout.Token).ConfigureAwait(false))
                    .Where(p => !p.IsPairing && p.Host == host))
                {
                    // adb normally connects a phone it just paired by itself, which takes a moment.
                    // Connecting too early would make a second connection to the same phone.
                    announced ??= Stopwatch.StartNew();
                    if (phone.IsConnected
                        || (announced.Elapsed >= _ownConnectDelay
                            && await ConnectAsync(phone.Address, timeout.Token).ConfigureAwait(false)))
                    {
                        return PairingResult.Connected;
                    }
                }

                await Task.Delay(_pollInterval, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return PairingResult.PairedNotConnected;
        }
    }

    public async Task<bool> ConnectAsync(string address, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await _adb.QueryAsync($"host:connect:{address}", cancellationToken).ConfigureAwait(false);
            return reply.StartsWith("connected to", StringComparison.OrdinalIgnoreCase)
                || reply.StartsWith("already connected", StringComparison.OrdinalIgnoreCase);
        }
        catch (AdbException e) when (e.Error == AdbError.RequestRefused)
        {
            return false;
        }
    }

    internal static IReadOnlyList<NetworkPhone> Parse(string services, string devices)
    {
        // A device is named after its address, or after its service when adb connected it by itself.
        var connected = ReadColumns(devices)
            .Where(parts => parts.Length >= 2 && parts[1] == "device").Select(parts => parts[0]).ToList();
        return ReadColumns(services)
            .Where(parts => parts.Length >= 3 && parts[1].StartsWith("_adb-tls-", StringComparison.Ordinal))
            .Select(parts => new NetworkPhone(
                parts[0],
                parts[2],
                parts[1].StartsWith("_adb-tls-pairing", StringComparison.Ordinal),
                connected.Any(id => id == parts[2] || id.StartsWith(parts[0] + "._adb-tls-connect", StringComparison.Ordinal))))
            .ToList();
    }

    private static IEnumerable<string[]> ReadColumns(string reply) =>
        reply.Split('\n').Select(line => line.Split('\t').Select(part => part.Trim()).ToArray());
}
