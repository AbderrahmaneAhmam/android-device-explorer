using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Adb;

/// <summary>
/// One socket to the adb server. .NET Framework ignores cancellation tokens on socket reads,
/// so cancelling closes the socket, which ends any pending operation.
/// </summary>
internal sealed class AdbConnection : IDisposable
{
    private readonly TcpClient _client;
    private readonly CancellationToken _cancellationToken;
    private readonly CancellationTokenRegistration _registration;

    private AdbConnection(TcpClient client, CancellationToken cancellationToken)
    {
        _client = client;
        _cancellationToken = cancellationToken;
        _registration = cancellationToken.Register(client.Close);
    }

    public static async Task<AdbConnection> OpenAsync(int port, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var client = new TcpClient { NoDelay = true };
        var connection = new AdbConnection(client, cancellationToken);
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
            return connection;
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or NullReferenceException)
        {
            connection.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw new AdbException(AdbError.ServerUnavailable, $"No adb server on port {port}.", e);
        }
    }

    /// <summary>Sends a service request and checks the OKAY or FAIL reply.</summary>
    public async Task RequestAsync(string service)
    {
        var payload = Encoding.UTF8.GetBytes(service);
        var header = Encoding.ASCII.GetBytes(payload.Length.ToString("x4", CultureInfo.InvariantCulture));
        var message = new byte[header.Length + payload.Length];
        header.CopyTo(message, 0);
        payload.CopyTo(message, header.Length);

        await WriteAsync(message, message.Length).ConfigureAwait(false);

        var status = Encoding.ASCII.GetString(await ReadExactAsync(4).ConfigureAwait(false));
        if (status == "OKAY")
        {
            return;
        }

        var reason = status == "FAIL"
            ? await ReadBlockAsync().ConfigureAwait(false)
            : $"unexpected status '{status}'";
        throw new AdbException(AdbError.RequestRefused, reason);
    }

    public Task WriteAsync(byte[] buffer, int count) =>
        GuardAsync(async stream =>
        {
            await stream.WriteAsync(buffer, 0, count, _cancellationToken).ConfigureAwait(false);
            return true;
        });

    /// <summary>Reads text preceded by its length as four hexadecimal digits.</summary>
    public async Task<string> ReadBlockAsync()
    {
        var header = Encoding.ASCII.GetString(await ReadExactAsync(4).ConfigureAwait(false));
        if (!int.TryParse(header, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length))
        {
            throw new AdbException(AdbError.ConnectionLost, $"Invalid length '{header}'.");
        }

        return Encoding.UTF8.GetString(await ReadExactAsync(length).ConfigureAwait(false));
    }

    public async Task<byte[]> ReadExactAsync(int count)
    {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await ReadAsync(buffer, offset, count - offset).ConfigureAwait(false);
            if (read == 0)
            {
                throw new AdbException(AdbError.ConnectionLost, "The adb server closed the connection.");
            }

            offset += read;
        }

        return buffer;
    }

    /// <summary>Returns 0 at the end of the stream.</summary>
    public Task<int> ReadAsync(byte[] buffer, int offset, int count) =>
        GuardAsync(stream => stream.ReadAsync(buffer, offset, count, _cancellationToken));

    public void Dispose()
    {
        _registration.Dispose();
        _client.Close();
    }

    private async Task<T> GuardAsync<T>(Func<NetworkStream, Task<T>> action)
    {
        try
        {
            return await action(_client.GetStream()).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            throw new AdbException(AdbError.ConnectionLost, "The connection to the adb server was lost.", e);
        }
    }
}
