using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Files;
using AndroidDeviceExplorer.Core.ViewModels;

namespace AndroidDeviceExplorer.Core.Tests;

internal sealed class FakeAdb : IAdbClient
{
    public Func<string, ShellResult> Shell { get; set; } = _ => new ShellResult(string.Empty, string.Empty, 0);

    public Func<string, string> Query { get; set; } = _ => string.Empty;

    public List<string> Requests { get; } = new();

    public Task<bool> IsServerRunningAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task TrackDevicesAsync(Action<IReadOnlyList<AdbDevice>> onChange, CancellationToken cancellationToken) =>
        Task.Delay(Timeout.Infinite, cancellationToken);

    public Task<ShellResult> ShellAsync(
        string serial, string command, Stream? input, Stream? output, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(command);
        }

        return Task.FromResult(Shell(command));
    }

    public Task<string> QueryAsync(string service, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (Requests)
        {
            Requests.Add(service);
        }

        return Task.FromResult(Query(service));
    }
}

internal sealed class FakeUser : IUserInteraction
{
    public string? Folder { get; set; }

    public string? FolderName { get; set; }

    public string? StartupApp { get; set; }

    public List<string> Opened { get; } = new();

    public string? PickFolder(string title) => Folder;

    public IReadOnlyList<string> PickFiles(string title) => Array.Empty<string>();

    public string? AskFolderName() => FolderName;

    public string? NewName { get; set; }

    public bool AllowDelete { get; set; }

    public List<string> Questions { get; } = new();

    public string? Copied { get; private set; }

    public string? AskNewName(string currentName) => NewName;

    public bool ConfirmDelete(string question)
    {
        Questions.Add(question);
        return AllowDelete;
    }

    public void CopyText(string text) => Copied = text;

    public ConflictAnswer AskConflict(string fileName) => new(ConflictChoice.Skip, false);

    public void OpenInEditor(string path) => Opened.Add(path);

    public string? GetStartupApp() => StartupApp;

    public void ShowPairing()
    {
    }
}

/// <summary>A device in memory. Folders have null content.</summary>
internal sealed class FakeDevice : IDeviceFileSystem
{
    public SortedDictionary<string, byte[]?> Entries { get; } = new(StringComparer.Ordinal);

    public string Root => "/sdcard";

    public bool FailReads { get; set; }

    public Task<IReadOnlyList<DeviceFile>> ListAsync(string folder, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeviceFile>>(Entries
            .Where(e => DevicePath.GetParent(e.Key) == folder)
            .Select(e => new DeviceFile(
                e.Key.Substring(folder.Length + 1), e.Value is null, e.Value?.Length ?? 0, DateTime.Now, string.Empty))
            .ToList());

    public async Task ReadAsync(string path, Stream target, CancellationToken cancellationToken)
    {
        await target.WriteAsync(Entries[path]!, 0, Entries[path]!.Length, cancellationToken);
        if (FailReads)
        {
            throw new AdbException(AdbError.ConnectionLost, "gone");
        }
    }

    public async Task WriteAsync(string path, Stream source, long length, CancellationToken cancellationToken)
    {
        var data = new MemoryStream();
        await source.CopyToAsync(data, 81920, cancellationToken);
        Entries[path] = data.ToArray();
    }

    public Task CreateFolderAsync(string path, CancellationToken cancellationToken)
    {
        Entries.Add(path, null);
        return Task.CompletedTask;
    }

    public Task RenameAsync(string path, string newPath, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task DeleteAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();
}
