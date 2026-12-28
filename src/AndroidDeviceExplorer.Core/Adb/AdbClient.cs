using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Adb;

public interface IAdbClient
{
    Task<bool> IsServerRunningAsync(CancellationToken cancellationToken);

    /// <summary>Calls back with the full device list now and after every change, until cancelled or disconnected.</summary>
    Task TrackDevicesAsync(Action<IReadOnlyList<AdbDevice>> onChanged, CancellationToken cancellationToken);

    Task<ShellResult> ShellAsync(string serial, string command, CancellationToken cancellationToken);
}

/// <summary>Speaks the adb server protocol. It never starts or stops the server.</summary>
public sealed class AdbClient : IAdbClient
{
    public const int DefaultPort = 5037;

    private const byte StdoutPacket = 1;
    private const byte StderrPacket = 2;
    private const byte ExitPacket = 3;
    private const int MaxPacketLength = 16 * 1024 * 1024;

    private readonly int _port;

    public AdbClient(int port = DefaultPort) => _port = port;

    /// <summary>The port adb itself would use, honoring ANDROID_ADB_SERVER_PORT.</summary>
    public static int GetConfiguredPort(string? environmentValue) =>
        int.TryParse(environmentValue, out var port) && port is > 0 and <= 65535 ? port : DefaultPort;

    public async Task<bool> IsServerRunningAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var connection = await AdbConnection.OpenAsync(_port, cancellationToken).ConfigureAwait(false);
            await connection.RequestAsync("host:version").ConfigureAwait(false);
            await connection.ReadBlockAsync().ConfigureAwait(false);
            return true;
        }
        catch (AdbException)
        {
            return false;
        }
    }

    public async Task TrackDevicesAsync(
        Action<IReadOnlyList<AdbDevice>> onChanged, CancellationToken cancellationToken)
    {
        using var connection = await AdbConnection.OpenAsync(_port, cancellationToken).ConfigureAwait(false);
        await connection.RequestAsync("host:track-devices-l").ConfigureAwait(false);
        while (true)
        {
            onChanged(AdbDevice.ParseList(await connection.ReadBlockAsync().ConfigureAwait(false)));
        }
    }

    public async Task<ShellResult> ShellAsync(string serial, string command, CancellationToken cancellationToken)
    {
        var features = await QueryAsync($"host-serial:{serial}:features", cancellationToken).ConfigureAwait(false);
        var hasShellV2 = features.Split(',').Contains("shell_v2");

        using var connection = await AdbConnection.OpenAsync(_port, cancellationToken).ConfigureAwait(false);
        await connection.RequestAsync($"host:transport:{serial}").ConfigureAwait(false);
        await connection.RequestAsync((hasShellV2 ? "shell,v2,raw:" : "shell:") + command).ConfigureAwait(false);
        return hasShellV2
            ? await ReadPacketsAsync(connection).ConfigureAwait(false)
            : await ReadPlainAsync(connection).ConfigureAwait(false);
    }

    private async Task<string> QueryAsync(string service, CancellationToken cancellationToken)
    {
        using var connection = await AdbConnection.OpenAsync(_port, cancellationToken).ConfigureAwait(false);
        await connection.RequestAsync(service).ConfigureAwait(false);
        return await connection.ReadBlockAsync().ConfigureAwait(false);
    }

    private static async Task<ShellResult> ReadPacketsAsync(AdbConnection connection)
    {
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        while (true)
        {
            var header = await connection.ReadExactAsync(5).ConfigureAwait(false);
            var length = header[1] | header[2] << 8 | header[3] << 16 | header[4] << 24;
            if (length is < 0 or > MaxPacketLength)
            {
                throw new AdbException(AdbError.ConnectionLost, $"Invalid shell packet length {length}.");
            }

            var data = await connection.ReadExactAsync(length).ConfigureAwait(false);
            switch (header[0])
            {
                case StdoutPacket:
                    output.Write(data, 0, data.Length);
                    break;
                case StderrPacket:
                    error.Write(data, 0, data.Length);
                    break;
                case ExitPacket:
                    return new ShellResult(Decode(output), Decode(error), data.Length > 0 ? data[0] : null);
            }
        }
    }

    private static async Task<ShellResult> ReadPlainAsync(AdbConnection connection)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await connection.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
        {
            output.Write(buffer, 0, read);
        }

        return new ShellResult(Decode(output), string.Empty, null);
    }

    private static string Decode(MemoryStream stream) => Encoding.UTF8.GetString(stream.ToArray());
}

public sealed class ShellResult
{
    public ShellResult(string output, string error, int? exitCode)
    {
        Output = output;
        Error = error;
        ExitCode = exitCode;
    }

    public string Output { get; }

    public string Error { get; }

    /// <summary>Null when the device is too old to report it.</summary>
    public int? ExitCode { get; }
}
