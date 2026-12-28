using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Adb;

public interface IAdbClient
{
    Task<bool> IsServerRunningAsync(CancellationToken cancellationToken);

    /// <summary>Calls back with the full device list now and after every change, until cancelled or disconnected.</summary>
    Task TrackDevicesAsync(Action<IReadOnlyList<AdbDevice>> onChanged, CancellationToken cancellationToken);

    /// <param name="serial">The device.</param>
    /// <param name="command">A shell command line. Quote every value with <see cref="ShellCommand"/>.</param>
    /// <param name="input">Sent to the command's standard input, or null.</param>
    /// <param name="output">Receives the standard output instead of <see cref="ShellResult.Output"/>, or null.</param>
    /// <param name="cancellationToken">Closes the connection, which ends the command.</param>
    Task<ShellResult> ShellAsync(
        string serial, string command, Stream? input, Stream? output, CancellationToken cancellationToken);

    /// <summary>Sends a request to the server itself and returns its text reply.</summary>
    Task<string> QueryAsync(string service, CancellationToken cancellationToken);
}

public static class AdbClientExtensions
{
    public static Task<ShellResult> ShellAsync(
        this IAdbClient adb, string serial, string command, CancellationToken cancellationToken) =>
        adb.ShellAsync(serial, command, null, null, cancellationToken);
}

/// <summary>Speaks the adb server protocol. It never starts or stops the server.</summary>
public sealed class AdbClient : IAdbClient
{
    public const int DefaultPort = 5037;

    private const byte StdinPacket = 0;
    private const byte StdoutPacket = 1;
    private const byte StderrPacket = 2;
    private const byte ExitPacket = 3;
    private const byte CloseStdinPacket = 4;
    private const int InputChunk = 64 * 1024;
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

    public async Task<ShellResult> ShellAsync(
        string serial, string command, Stream? input, Stream? output, CancellationToken cancellationToken)
    {
        var features = await QueryAsync($"host-serial:{serial}:features", cancellationToken).ConfigureAwait(false);
        var hasShellV2 = features.Split(',').Contains("shell_v2");
        if (!hasShellV2 && (input is not null || output is not null))
        {
            throw new AdbException(AdbError.DeviceTooOld, "File transfers need Android 7 or later.");
        }

        using var connection = await AdbConnection.OpenAsync(_port, cancellationToken).ConfigureAwait(false);
        await connection.RequestAsync($"host:transport:{serial}").ConfigureAwait(false);
        await connection.RequestAsync((hasShellV2 ? "shell,v2,raw:" : "shell:") + command).ConfigureAwait(false);
        if (!hasShellV2)
        {
            return await ReadPlainAsync(connection).ConfigureAwait(false);
        }

        // Read while writing: a command that fails early answers before taking all its input.
        var writing = input is null ? Task.CompletedTask : WriteInputAsync(connection, input);
        var reading = ReadPacketsAsync(connection, output);
        if (await Task.WhenAny(reading, writing).ConfigureAwait(false) == writing
            && writing.Exception?.InnerException is { } inputError and not AdbException)
        {
            // The input can't be read any more, and the command would wait for it forever.
            connection.Dispose();
            try
            {
                await reading.ConfigureAwait(false);
            }
            catch (AdbException)
            {
                // Expected: the connection was just closed.
            }

            ExceptionDispatchInfo.Capture(inputError).Throw();
        }

        var result = await reading.ConfigureAwait(false);
        connection.Dispose();
        try
        {
            await writing.ConfigureAwait(false);
        }
        catch (AdbException)
        {
            // The command ended first. Its exit code tells whether that is a problem.
        }

        return result;
    }

    public async Task<string> QueryAsync(string service, CancellationToken cancellationToken)
    {
        using var connection = await AdbConnection.OpenAsync(_port, cancellationToken).ConfigureAwait(false);
        await connection.RequestAsync(service).ConfigureAwait(false);
        return await connection.ReadBlockAsync().ConfigureAwait(false);
    }

    private static async Task WriteInputAsync(AdbConnection connection, Stream input)
    {
        var packet = new byte[5 + InputChunk];
        int read;
        while ((read = await input.ReadAsync(packet, 5, InputChunk).ConfigureAwait(false)) > 0)
        {
            WriteHeader(packet, StdinPacket, read);
            await connection.WriteAsync(packet, 5 + read).ConfigureAwait(false);
        }

        WriteHeader(packet, CloseStdinPacket, 0);
        await connection.WriteAsync(packet, 5).ConfigureAwait(false);
    }

    private static void WriteHeader(byte[] packet, byte id, int length)
    {
        packet[0] = id;
        packet[1] = (byte)length;
        packet[2] = (byte)(length >> 8);
        packet[3] = (byte)(length >> 16);
        packet[4] = (byte)(length >> 24);
    }

    private static async Task<ShellResult> ReadPacketsAsync(AdbConnection connection, Stream? output)
    {
        using var text = new MemoryStream();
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
                    await (output ?? text).WriteAsync(data, 0, data.Length).ConfigureAwait(false);
                    break;
                case StderrPacket:
                    error.Write(data, 0, data.Length);
                    break;
                case ExitPacket:
                    return new ShellResult(Decode(text), Decode(error), data.Length > 0 ? data[0] : null);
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
