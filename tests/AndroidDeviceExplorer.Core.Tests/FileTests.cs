using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Files;
using AndroidDeviceExplorer.Core.Localization;
using AndroidDeviceExplorer.Core.ViewModels;

namespace AndroidDeviceExplorer.Core.Tests;

public sealed class FileTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _pc = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ade-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    private readonly FakeDevice _device = new();

    public void Dispose() => Directory.Delete(_pc, recursive: true);

    [Fact]
    public void Values_cannot_escape_their_quotes() =>
        Assert.Equal(
            "run-as 'com.app' sh -c 'cat \"$1\"' sh 'it'\\''s; rm -rf $(x)'",
            ShellCommand.Script("com.app", "cat \"$1\"", "it's; rm -rf $(x)"));

    [Fact]
    public async Task Listing_reads_types_sizes_and_any_name()
    {
        var adb = new FakeAdb
        {
            Shell = _ => new ShellResult(
                "41ed|4096|1700000000|drwxr-xr-x|./été d'ici\n81a4|12|1700000000|-rw-r--r--|./a|b.txt\ngarbage\n", "find: denied", 1),
        };

        var files = await new DeviceFileSystem(adb, "s", null).ListAsync("/sdcard", None);

        Assert.Equal(new[] { ("été d'ici", true, 4096L), ("a|b.txt", false, 12L) }, files.Select(f => (f.Name, f.IsFolder, f.Size)));
    }

    [Theory]
    [InlineData("sh: cd: /data: Permission denied", FileError.PermissionDenied)]
    [InlineData("run-as: package not debuggable: com.app", FileError.NotDebuggable)]
    [InlineData("cat: write error: No space left on device", FileError.DeviceFull)]
    [InlineData("sh: cd: /x: No such file or directory", FileError.NotFound)]
    [InlineData("mkdir: '/x': File exists", FileError.AlreadyExists)]
    [InlineData("strange", FileError.Other)]
    public async Task Failures_are_explained(string message, FileError expected)
    {
        var files = new DeviceFileSystem(new FakeAdb { Shell = _ => new ShellResult(string.Empty, message, 1) }, "s", null);

        Assert.Equal(expected, (await Assert.ThrowsAsync<DeviceFileException>(() => files.ListAsync("/x", None))).Error);
        Assert.Equal(expected, (await Assert.ThrowsAsync<DeviceFileException>(
            () => files.WriteAsync("/x", Stream.Null, 0, None))).Error);
    }

    [Theory]
    [InlineData("photo.jpg", "photo.jpg")]
    [InlineData("..\\..\\evil.exe", ".._.._evil.exe")]
    [InlineData("a:b?.txt", "a_b_.txt")]
    [InlineData("con.txt", "_con.txt")]
    [InlineData("end. ", "end")]
    [InlineData("..", "_")]
    public void Device_names_are_made_safe_for_windows(string name, string expected) =>
        Assert.Equal(expected, DevicePath.ToWindowsName(name));

    [Theory]
    [InlineData("/sdcard/a", "/sdcard")]
    [InlineData("/sdcard/a/", "/sdcard")]
    [InlineData("/sdcard", "/")]
    [InlineData("/", "/")]
    public void Parent_stops_at_the_root(string path, string expected) => Assert.Equal(expected, DevicePath.GetParent(path));

    [Fact]
    public async Task Folders_copy_both_ways()
    {
        _device.Entries["/sdcard/d"] = null;
        _device.Entries["/sdcard/d/x.txt"] = Bytes("x");
        _device.Entries["/sdcard/d/sub"] = null;
        _device.Entries["/sdcard/d/sub/y.bin"] = Bytes("yy");

        await Transfer().CopyToPcAsync("/sdcard", await _device.ListAsync("/sdcard", None), _pc, None);
        Assert.Equal("yy", File.ReadAllText(Path.Combine(_pc, "d", "sub", "y.bin")));

        _device.Entries.Clear();
        await Transfer().CopyToDeviceAsync(new[] { Path.Combine(_pc, "d") }, "/sdcard", None);
        Assert.Equal(new[] { "/sdcard/d", "/sdcard/d/sub", "/sdcard/d/sub/y.bin", "/sdcard/d/x.txt" }, _device.Entries.Keys);
        Assert.Equal(Bytes("x"), _device.Entries["/sdcard/d/x.txt"]);
    }

    [Theory]
    [InlineData(ConflictChoice.Replace, "new", null)]
    [InlineData(ConflictChoice.Skip, "old", null)]
    [InlineData(ConflictChoice.KeepBoth, "old", "new")]
    public async Task Taken_names_follow_the_answer(ConflictChoice choice, string original, string? second)
    {
        _device.Entries["/sdcard/a.txt"] = Bytes("new");
        var path = Path.Combine(_pc, "a.txt");
        File.WriteAllText(path, "old");
        await Transfer(choice).CopyToPcAsync("/sdcard", await _device.ListAsync("/sdcard", None), _pc, None);
        Assert.Equal(original, File.ReadAllText(path));
        var copy = Path.Combine(_pc, "a (2).txt");
        Assert.Equal(second, File.Exists(copy) ? File.ReadAllText(copy) : null);

        File.WriteAllText(path, "new");
        _device.Entries["/sdcard/a.txt"] = Bytes("old");
        await Transfer(choice).CopyToDeviceAsync(new[] { path }, "/sdcard", None);
        Assert.Equal(Bytes(original), _device.Entries["/sdcard/a.txt"]);
        Assert.Equal(second is not null, _device.Entries.ContainsKey("/sdcard/a (2).txt"));
    }

    [Fact]
    public async Task Interrupted_copy_keeps_the_old_file_and_leaves_nothing_behind()
    {
        _device.Entries["/sdcard/a.txt"] = Bytes("half");
        _device.FailReads = true;
        var path = Path.Combine(_pc, "a.txt");
        File.WriteAllText(path, "old");

        await Assert.ThrowsAsync<AdbException>(async () => await Transfer().CopyToPcAsync(
            "/sdcard", await _device.ListAsync("/sdcard", None), _pc, None));

        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_pc));
    }

    [Fact]
    public async Task Databases_bring_their_side_files()
    {
        foreach (var name in new[] { "app.db", "app.db-wal", "app.db-shm", "other.db-wal" })
        {
            _device.Entries["/sdcard/" + name] = Bytes("x");
        }

        var folder = await _device.ListAsync("/sdcard", None);

        Assert.Equal(
            new[] { "app.db", "app.db-shm", "app.db-wal" },
            FileTransfer.IncludeDatabaseFiles(folder.Where(f => f.Name == "app.db").ToList(), folder).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Explorer_browses_sorts_filters_and_opens()
    {
        var adb = new FakeAdb
        {
            Shell = command => new ShellResult(
                command.Contains("pm list") ? "-com.locked\n+com.a\n+com.startup\n"
                : command.Contains("find .") ? "81a4|2048|1700000000|-rw|./b.txt\n81a4|5|1700000001|-rw|./a.txt\n41ed|0|1700000000|drw|./zoo\n"
                : string.Empty,
                string.Empty, 0),
        };
        var user = new FakeUser { StartupApp = "com.startup", FolderName = "a/b" };
        var files = new FileExplorerViewModel(
            adb, new TextProvider(CultureInfo.GetCultureInfo("en-US")), user, action => action(), _ => { }, _pc);

        files.SetDevice("s1");
        await Until(() => files.Places.Count == 4 && files.Files.Count == 3);
        Assert.Equal(new[] { null, "com.startup", "com.a", "com.locked" }, files.Places.Select(p => p.Package));
        Assert.Equal(new[] { "zoo", "a.txt", "b.txt" }, files.Files.Select(f => f.Name));
        Assert.Equal("2.0 KB", files.Files[2].SizeText);

        files.SortBy(FileColumn.Size);
        files.SortBy(FileColumn.Size);
        Assert.Equal(new[] { "zoo", "b.txt", "a.txt" }, files.Files.Select(f => f.Name));
        files.Filter = "B";
        Assert.Equal("b.txt", Assert.Single(files.Files).Name);

        await files.OpenCommand.ExecuteAsync(files.Files[0]);
        var opened = Assert.Single(user.Opened);
        Assert.Equal("b.txt", Path.GetFileName(opened));
        File.SetAttributes(opened, FileAttributes.Normal);
        Assert.False(files.IsTransferring);

        await files.NewFolderCommand.ExecuteAsync();
        Assert.Contains("name", files.Message);
        Assert.DoesNotContain(adb.Requests, r => r.Contains("mkdir"));

        files.SelectedPlace = files.Places[3];
        Assert.Empty(files.Files);
        Assert.Contains("Debug build", files.Message);
        Assert.False(files.NewFolderCommand.CanExecute(null));

        files.SetDevice(null);
        Assert.Empty(files.Places);
        Assert.False(files.HasDevice);
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData("/system", true)]
    [InlineData("/sdcard", true)]
    [InlineData("/sdcard/../sdcard/.", true)]
    [InlineData("/sdcard/Android", true)]
    [InlineData("/sdcard//Android/data", true)]
    [InlineData("/storage/emulated/0", true)]
    [InlineData("/storage/emulated/0/Android/data", true)]
    [InlineData("/data/data/com.app", true)]
    [InlineData("/data/user/0/com.app", true)]
    [InlineData("/data/data/com.app/files", false)]
    [InlineData("/data/user/0/com.app/files", false)]
    [InlineData("/sdcard/Download", false)]
    [InlineData("/storage/emulated/0/Download", false)]
    [InlineData("/sdcard/Android/data/com.app", false)]
    public void Roots_and_system_folders_are_protected(string path, bool expected) =>
        Assert.Equal(expected, DevicePath.IsProtected(path));

    [Fact]
    public async Task Menu_renames_deletes_and_copies_paths()
    {
        var adb = new FakeAdb
        {
            Shell = command =>
                command.Contains("find .") ? new ShellResult(
                    "81a4|1|1700000000|-rw|./a.txt\n81a4|5|1700000001|-rw|./b.txt\n41ed|0|1700000000|drw|./Android\n", string.Empty, 0)
                : command.Contains("rm -rf") && command.EndsWith("a.txt'") ? new ShellResult(string.Empty, "Permission denied", 1)
                : new ShellResult(string.Empty, string.Empty, 0),
        };
        var user = new FakeUser { NewName = "a b.txt" };
        var files = new FileExplorerViewModel(
            adb, new TextProvider(CultureInfo.GetCultureInfo("en-US")), user, action => action(), _ => { }, _pc);
        files.SetDevice("s1");
        await Until(() => files.Files.Count == 3);
        var (android, a, b) = (files.Files[0], files.Files[1], files.Files[2]);

        files.CopyPathCommand.Execute(new[] { a, b });
        Assert.Equal("/sdcard/a.txt" + Environment.NewLine + "/sdcard/b.txt", user.Copied);

        Assert.False(files.RenameCommand.CanExecute(new[] { a, b }));
        Assert.False(files.RenameCommand.CanExecute(android));
        await files.RenameCommand.ExecuteAsync(new[] { a });
        Assert.Contains(adb.Requests, r => r.Contains("mv ") && r.EndsWith("'/sdcard/a.txt' '/sdcard/a b.txt'"));

        await files.DeleteCommand.ExecuteAsync(new[] { b, android });
        Assert.Empty(user.Questions);
        Assert.Contains("Android", files.Message);
        await files.DeleteCommand.ExecuteAsync(new[] { a });
        Assert.Contains("a.txt", Assert.Single(user.Questions));
        Assert.DoesNotContain(adb.Requests, r => r.Contains("rm -rf"));

        user.AllowDelete = true;
        await files.DeleteCommand.ExecuteAsync(new[] { a, b });
        Assert.Contains("2", user.Questions[1]);
        Assert.Equal(2, adb.Requests.Count(r => r.Contains("rm -rf")));
        Assert.Contains("a.txt", files.Message);
        Assert.DoesNotContain("b.txt", files.Message);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private FileTransfer Transfer(ConflictChoice choice = ConflictChoice.Replace) =>
        new(_device, _ => Task.FromResult(choice), _ => { });
}
