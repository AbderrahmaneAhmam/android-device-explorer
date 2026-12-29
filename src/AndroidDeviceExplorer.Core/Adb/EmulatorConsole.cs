using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Adb;

public interface IEmulatorConsole
{
    /// <summary>The name of the running emulator. Available long before Android has started.</summary>
    Task<string> GetNameAsync(string serial, CancellationToken cancellationToken);

    /// <summary>Closes the emulator as its own close button does. Returns when it has closed the connection.</summary>
    /// <param name="serial">Its adb serial, which contains the console port: "emulator-5554".</param>
    /// <param name="cancellationToken">Stops waiting. The emulator may still close.</param>
    Task StopAsync(string serial, CancellationToken cancellationToken);
}

/// <summary>Speaks the text protocol of the emulator's local console.</summary>
public sealed class EmulatorConsole : IEmulatorConsole
{
    private const string SerialPrefix = "emulator-";

    private readonly string _tokenFile;

    /// <param name="tokenFile">The password file that the emulator creates, or null for its usual place.</param>
    public EmulatorConsole(string? tokenFile = null) =>
        _tokenFile = tokenFile ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".emulator_console_auth_token");

    public async Task<string> GetNameAsync(string serial, CancellationToken cancellationToken)
    {
        using var connection = await SignInAsync(serial, cancellationToken).ConfigureAwait(false);
        await SendAsync(connection, "avd name").ConfigureAwait(false);
        return (await ReadReplyAsync(connection).ConfigureAwait(false)).First();
    }

    public async Task StopAsync(string serial, CancellationToken cancellationToken)
    {
        using var connection = await SignInAsync(serial, cancellationToken).ConfigureAwait(false);
        await SendAsync(connection, "kill").ConfigureAwait(false);
        try
        {
            var buffer = new byte[1024];
            while (await connection.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false) > 0)
            {
                // Only the end matters.
            }
        }
        catch (AdbException)
        {
            // The emulator can end without closing the connection properly.
        }
    }

    private async Task<AdbConnection> SignInAsync(string serial, CancellationToken cancellationToken)
    {
        if (!serial.StartsWith(SerialPrefix, StringComparison.Ordinal)
            || !ushort.TryParse(
                serial.Substring(SerialPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var port))
        {
            throw new ArgumentException($"'{serial}' isn't an emulator.", nameof(serial));
        }

        var connection = await AdbConnection.OpenAsync(port, cancellationToken).ConfigureAwait(false);
        try
        {
            await ReadReplyAsync(connection).ConfigureAwait(false);

            // An empty file means that the user turned the password off.
            var token = File.Exists(_tokenFile) ? File.ReadAllText(_tokenFile).Trim() : string.Empty;
            if (token.Length > 0)
            {
                await SendAsync(connection, "auth " + token).ConfigureAwait(false);
                await ReadReplyAsync(connection).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static Task SendAsync(AdbConnection connection, string line)
    {
        var data = Encoding.ASCII.GetBytes(line + "\r\n");
        return connection.WriteAsync(data, data.Length);
    }

    /// <summary>A reply is any number of lines, then "OK", or "KO" with a reason. Returns all lines.</summary>
    private static async Task<IReadOnlyList<string>> ReadReplyAsync(AdbConnection connection)
    {
        var reply = new StringBuilder();
        var buffer = new byte[1024];
        while (true)
        {
            var read = await connection.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
            if (read == 0)
            {
                throw new AdbException(AdbError.ConnectionLost, "The emulator closed the connection.");
            }

            reply.Append(Encoding.ASCII.GetString(buffer, 0, read));
            var text = reply.ToString();
            if (!text.EndsWith("\n", StringComparison.Ordinal))
            {
                continue;
            }

            var lines = text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
            var last = lines.LastOrDefault() ?? string.Empty;
            if (last == "OK")
            {
                return lines;
            }

            if (last.StartsWith("KO", StringComparison.Ordinal))
            {
                throw new AdbException(AdbError.RequestRefused, $"The emulator refused: {last}");
            }
        }
    }
}
