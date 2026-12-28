using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;

namespace AndroidDeviceExplorer.Core.Tests;

public class AdbTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public void Parses_every_kind_of_serial_and_state()
    {
        var devices = AdbDevice.ParseList(
            "192.168.1.40:38921   device product:p model:M2103K19G device:d transport_id:3\n"
            + "emulator-5554          offline transport_id:1\n"
            + "R58N123                unauthorized usb:1-1 transport_id:2\n"
            + "adb-XYZ-a1 (2)._adb-tls-connect._tcp device model:Pixel_7 transport_id:4\n"
            + "ABC no permissions (user in plugdev group); see [http://x] usb:1\n\n");

        Assert.Equal(
            new[] { "192.168.1.40:38921", "emulator-5554", "R58N123", "adb-XYZ-a1 (2)._adb-tls-connect._tcp", "ABC" },
            devices.Select(d => d.Serial));
        Assert.Equal(new[] { "device", "offline", "unauthorized", "device", "no permissions" }, devices.Select(d => d.State));
        Assert.Equal(new[] { true, false, false, true, false }, devices.Select(d => d.IsNetwork));
        Assert.Equal("Pixel 7", devices[3].ModelName);
    }

    [Theory]
    [InlineData(null, 5037)]
    [InlineData("5038", 5038)]
    [InlineData("abc", 5037)]
    [InlineData("70000", 5037)]
    public void Port_follows_the_environment(string? value, int expected) =>
        Assert.Equal(expected, AdbClient.GetConfiguredPort(value));

    [Fact]
    public async Task Shell_separates_output_error_and_exit_code()
    {
        using var server = new FakeAdbServer
        {
            ShellReply = FakeAdbServer.Packet(1, Encoding.UTF8.GetBytes("ملف é"))
                .Concat(FakeAdbServer.Packet(2, Encoding.UTF8.GetBytes("oops")))
                .Concat(FakeAdbServer.Packet(3, new byte[] { 7 })).ToArray(),
        };

        var result = await new AdbClient(server.Port).ShellAsync("s1", "ls 'é'", None);

        Assert.Equal(("ملف é", "oops", 7), (result.Output, result.Error, result.ExitCode));
        Assert.Contains("shell,v2,raw:ls 'é'", server.Requests);
    }

    [Fact]
    public async Task Shell_streams_input_and_output()
    {
        var sent = Enumerable.Range(0, 200_000).Select(i => (byte)i).ToArray();
        using var server = new FakeAdbServer
        {
            ShellInput = new MemoryStream(),
            ShellReply = FakeAdbServer.Packet(1, new byte[] { 0, 255 }).Concat(FakeAdbServer.Packet(3, new byte[] { 0 })).ToArray(),
        };
        using var output = new MemoryStream();

        var result = await new AdbClient(server.Port).ShellAsync("s1", "cat", new MemoryStream(sent), output, None);

        Assert.Equal(sent, server.ShellInput.ToArray());
        Assert.Equal(new byte[] { 0, 255 }, output.ToArray());
        Assert.Equal((string.Empty, 0), (result.Output, result.ExitCode));
    }

    [Fact]
    public async Task Unreadable_input_ends_the_command()
    {
        using var server = new FakeAdbServer { ShellInput = new MemoryStream() };

        var shell = new AdbClient(server.Port).ShellAsync("s1", "cat", new BrokenStream(), null, None);

        Assert.Same(shell, await Task.WhenAny(shell, Task.Delay(TimeSpan.FromSeconds(10))));
        await Assert.ThrowsAsync<IOException>(() => shell);
    }

    [Fact]
    public async Task Shell_falls_back_on_old_devices()
    {
        using var server = new FakeAdbServer { Features = "cmd", ShellReply = Encoding.UTF8.GetBytes("plain") };

        var result = await new AdbClient(server.Port).ShellAsync("s1", "ls", None);

        Assert.Equal("plain", result.Output);
        Assert.Null(result.ExitCode);
    }

    [Fact]
    public async Task Refusal_keeps_the_server_reason()
    {
        using var server = new FakeAdbServer();

        var error = await Assert.ThrowsAsync<AdbException>(
            () => new AdbClient(server.Port).ShellAsync("missing", "ls", None));

        Assert.Equal(AdbError.RequestRefused, error.Error);
        Assert.Equal("device 'missing' not found", error.Message);
    }

    [Fact]
    public async Task Tracking_reports_each_change_and_can_be_cancelled()
    {
        using var server = new FakeAdbServer { DeviceLists = new[] { string.Empty, "s1 device\n" } };
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var counts = new List<int>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AdbClient(server.Port).TrackDevicesAsync(
            devices =>
            {
                counts.Add(devices.Count);
                if (counts.Count == 2)
                {
                    cancel.CancelAfter(50); // while the next read is waiting
                }
            },
            cancel.Token));

        Assert.Equal(new[] { 0, 1 }, counts);
    }

    [Fact]
    public async Task Missing_server_is_reported()
    {
        int port;
        using (var server = new FakeAdbServer())
        {
            port = server.Port;
            Assert.True(await new AdbClient(port).IsServerRunningAsync(None));
        }

        Assert.False(await new AdbClient(port).IsServerRunningAsync(None));
    }

    [Fact]
    public void Sdk_uses_the_first_folder_that_has_the_tool()
    {
        var sdk = new AndroidSdk(
            () => new[] { null, " ", "relative", @"C:\empty", @"C:\sdk", @"C:\other" },
            path => path is @"C:\sdk\platform-tools\adb.exe" or @"C:\other\platform-tools\adb.exe");

        Assert.Equal(@"C:\sdk\platform-tools\adb.exe", sdk.FindAdb());
        Assert.Null(sdk.FindEmulator());
    }

    private sealed class BrokenStream : MemoryStream
    {
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException<int>(new IOException("unplugged"));
    }
}
