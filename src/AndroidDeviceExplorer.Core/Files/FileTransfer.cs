using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Files;

public enum ConflictChoice
{
    Replace,
    KeepBoth,
    Skip,
}

public sealed class TransferProgress
{
    public TransferProgress(string name, long done, long total)
    {
        Name = name;
        Done = done;
        Total = total;
    }

    public string Name { get; }

    public long Done { get; }

    public long Total { get; }
}

/// <summary>Copies files and folders between the PC and one place on a device.</summary>
public sealed class FileTransfer
{
    private readonly IDeviceFileSystem _device;
    private readonly Func<string, Task<ConflictChoice>> _resolveConflict;
    private readonly Action<TransferProgress> _report;

    /// <param name="device">The device side.</param>
    /// <param name="resolveConflict">Asks what to do when a name is taken.</param>
    /// <param name="report">Called on any thread, at most ten times a second per file.</param>
    public FileTransfer(
        IDeviceFileSystem device, Func<string, Task<ConflictChoice>> resolveConflict, Action<TransferProgress> report)
    {
        _device = device;
        _resolveConflict = resolveConflict;
        _report = report;
    }

    /// <summary>A SQLite database is only complete with its -wal and -shm files, so they are added to the selection.</summary>
    public static IReadOnlyList<DeviceFile> IncludeDatabaseFiles(
        IReadOnlyList<DeviceFile> selection, IReadOnlyList<DeviceFile> folder) =>
        selection
            .Concat(folder.Where(file => selection.Any(s => !s.IsFolder && (file.Name == s.Name + "-wal" || file.Name == s.Name + "-shm"))))
            .Distinct()
            .ToList();

    public async Task CopyToPcAsync(
        string deviceFolder, IReadOnlyList<DeviceFile> files, string pcFolder, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(pcFolder);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = DevicePath.Combine(deviceFolder, file.Name);
            var name = DevicePath.ToWindowsName(file.Name);
            var target = Path.Combine(pcFolder, name);
            if (file.IsFolder)
            {
                var children = await _device.ListAsync(source, cancellationToken).ConfigureAwait(false);
                await CopyToPcAsync(source, children, target, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (File.Exists(target) || Directory.Exists(target))
            {
                switch (await _resolveConflict(name).ConfigureAwait(false))
                {
                    case ConflictChoice.Skip:
                        continue;
                    case ConflictChoice.KeepBoth:
                        target = Path.Combine(pcFolder, DevicePath.MakeUnique(
                            name, n => File.Exists(Path.Combine(pcFolder, n)) || Directory.Exists(Path.Combine(pcFolder, n))));
                        break;
                }
            }

            await CopyFileToPcAsync(source, target, file.Size, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The target appears only once complete.</summary>
    public async Task CopyFileToPcAsync(string source, string target, long size, CancellationToken cancellationToken)
    {
        var partial = target + ".partial";
        try
        {
            using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write))
            using (var counted = new CountingStream(stream, done => Report(source, done, size)))
            {
                await _device.ReadAsync(source, counted, cancellationToken).ConfigureAwait(false);
            }

            if (File.Exists(target))
            {
                File.Delete(target);
            }

            File.Move(partial, target);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    public async Task CopyToDeviceAsync(
        IReadOnlyList<string> pcPaths, string deviceFolder, CancellationToken cancellationToken)
    {
        var existing = (await _device.ListAsync(deviceFolder, cancellationToken).ConfigureAwait(false))
            .ToDictionary(file => file.Name, file => file.IsFolder);
        foreach (var path in pcPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path.TrimEnd('\\', '/'));
            if (Directory.Exists(path))
            {
                var folder = DevicePath.Combine(deviceFolder, name);
                if (!existing.ContainsKey(name))
                {
                    await _device.CreateFolderAsync(folder, cancellationToken).ConfigureAwait(false);
                }

                var children = Directory.EnumerateFileSystemEntries(path)
                    .Where(child => (File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) // could loop
                    .ToList();
                await CopyToDeviceAsync(children, folder, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (existing.TryGetValue(name, out var isFolder))
            {
                var choice = await _resolveConflict(name).ConfigureAwait(false);
                if (choice == ConflictChoice.Skip)
                {
                    continue;
                }

                // A file never replaces a folder.
                if (choice == ConflictChoice.KeepBoth || isFolder)
                {
                    name = DevicePath.MakeUnique(name, existing.ContainsKey);
                }
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var size = stream.Length;
            using var counted = new CountingStream(stream, done => Report(name, done, size));
            await _device.WriteAsync(DevicePath.Combine(deviceFolder, name), counted, size, cancellationToken)
                .ConfigureAwait(false);
            existing[name] = false;
        }
    }

    private void Report(string path, long done, long total) =>
        _report(new TransferProgress(path.Substring(path.LastIndexOf('/') + 1), done, total));
}
