using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Tests;

/// <summary>Speaks just enough of the adb protocol, on a free port.</summary>
internal sealed class FakeAdbServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentBag<TcpClient> _clients = new();

    public FakeAdbServer()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string Features { get; set; } = "shell_v2,cmd";

    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>Device lists to send, in order, to a tracking client.</summary>
    public IReadOnlyList<string> DeviceLists { get; set; } = Array.Empty<string>();

    /// <summary>When set, shell commands read their input to the end before replying.</summary>
    public MemoryStream? ShellInput { get; set; }

    public byte[] ShellReply { get; set; } = Array.Empty<byte>();

    public static byte[] Packet(byte id, byte[] data)
    {
        var packet = new byte[5 + data.Length];
        packet[0] = id;
        BitConverter.GetBytes(data.Length).CopyTo(packet, 1);
        data.CopyTo(packet, 5);
        return packet;
    }

    public void Dispose()
    {
        _listener.Stop();
        foreach (var client in _clients)
        {
            client.Close();
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                _clients.Add(client);
                _ = ServeAsync(client);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Stopped.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            var stream = client.GetStream();
            while (true)
            {
                var length = Convert.ToInt32(Encoding.ASCII.GetString(await ReadAsync(stream, 4)), 16);
                var request = Encoding.UTF8.GetString(await ReadAsync(stream, length));
                Requests.Enqueue(request);
                if (request == "host:version")
                {
                    await WriteAsync(stream, "OKAY" + Block("0029"));
                }
                else if (request.EndsWith(":features", StringComparison.Ordinal))
                {
                    await WriteAsync(stream, "OKAY" + Block(Features));
                }
                else if (request == "host:track-devices-l")
                {
                    await WriteAsync(stream, "OKAY");
                    foreach (var list in DeviceLists)
                    {
                        await WriteAsync(stream, Block(list));
                    }
                }
                else if (request == "host:transport:missing")
                {
                    await WriteAsync(stream, "FAIL" + Block("device 'missing' not found"));
                }
                else if (request.StartsWith("host:transport:", StringComparison.Ordinal))
                {
                    await WriteAsync(stream, "OKAY");
                }
                else if (request.StartsWith("shell", StringComparison.Ordinal))
                {
                    await WriteAsync(stream, "OKAY");
                    while (ShellInput is not null)
                    {
                        var header = await ReadAsync(stream, 5);
                        var data = await ReadAsync(stream, BitConverter.ToInt32(header, 1));
                        if (header[0] == 4)
                        {
                            break; // end of input
                        }

                        ShellInput.Write(data, 0, data.Length);
                    }

                    await stream.WriteAsync(ShellReply, 0, ShellReply.Length);
                    client.Close();
                    return;
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The client left.
        }
    }

    private static string Block(string text) => Encoding.UTF8.GetByteCount(text).ToString("x4") + text;

    private static Task WriteAsync(Stream stream, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return stream.WriteAsync(bytes, 0, bytes.Length);
    }

    private static async Task<byte[]> ReadAsync(Stream stream, int count)
    {
        var buffer = new byte[count];
        for (var offset = 0; offset < count;)
        {
            var read = await stream.ReadAsync(buffer, offset, count - offset);
            offset += read > 0 ? read : throw new IOException("closed");
        }

        return buffer;
    }
}
