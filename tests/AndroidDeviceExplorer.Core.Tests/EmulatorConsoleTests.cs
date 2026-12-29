using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;

namespace AndroidDeviceExplorer.Core.Tests;

public sealed class EmulatorConsoleTests : IDisposable
{
    private readonly string _tokenFile = Path.GetTempFileName();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public EmulatorConsoleTests() => _listener.Start();

    private string Serial => "emulator-" + ((IPEndPoint)_listener.LocalEndpoint).Port;

    public void Dispose()
    {
        _listener.Stop();
        File.Delete(_tokenFile);
    }

    [Theory]
    [InlineData("secret\n", new[] { "auth secret", "kill" })]
    [InlineData("", new[] { "kill" })]
    public async Task Signs_in_and_waits_until_the_emulator_has_closed(string token, string[] expected)
    {
        File.WriteAllText(_tokenFile, token);
        var closing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = ServeAsync("OK", closing.Task);

        var stopping = new EmulatorConsole(_tokenFile).StopAsync(Serial, CancellationToken.None);

        await Task.Delay(100);
        Assert.False(stopping.IsCompleted);
        closing.SetResult(true);
        await stopping;
        Assert.Equal(expected, await server);
    }

    [Fact]
    public async Task Reads_the_name()
    {
        var server = ServeAsync("Phone_35\r\nOK", Task.CompletedTask);

        Assert.Equal("Phone_35", await new EmulatorConsole(_tokenFile).GetNameAsync(Serial, CancellationToken.None));
        Assert.Equal(new[] { "avd name" }, await server);
    }

    [Fact]
    public async Task A_refused_password_is_an_error()
    {
        File.WriteAllText(_tokenFile, "old");
        var server = ServeAsync("KO: authentication token does not match", Task.CompletedTask);

        var error = await Assert.ThrowsAsync<AdbException>(
            () => new EmulatorConsole(_tokenFile).StopAsync(Serial, CancellationToken.None));

        Assert.Equal(AdbError.RequestRefused, error.Error);
        Assert.DoesNotContain("kill", await server);
    }

    [Fact]
    public async Task Phones_are_never_stopped() =>
        await Assert.ThrowsAsync<ArgumentException>(
            () => new EmulatorConsole(_tokenFile).StopAsync("10.0.0.5:5555", CancellationToken.None));

    private async Task<List<string>> ServeAsync(string authReply, Task closing)
    {
        var received = new List<string>();
        using var client = await _listener.AcceptTcpClientAsync();
        using var reader = new StreamReader(client.GetStream());
        using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
        await writer.WriteAsync("Android Console: Authentication required\r\nO");
        await Task.Delay(20); // the reply can arrive in pieces
        await writer.WriteLineAsync("K");
        while (await reader.ReadLineAsync() is { } line)
        {
            received.Add(line);
            if (line == "kill")
            {
                await writer.WriteLineAsync("OK: killing emulator, bye bye");
                await closing;
                break;
            }

            await writer.WriteLineAsync(authReply);
        }

        return received;
    }
}
