using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;

namespace AndroidDeviceExplorer.Core.Files;

public interface IDeviceFileSystem
{
    string Root { get; }

    Task<IReadOnlyList<DeviceFile>> ListAsync(string folder, CancellationToken cancellationToken);

    Task ReadAsync(string path, Stream target, CancellationToken cancellationToken);

    /// <summary>Replaces or creates a file. It appears only once complete.</summary>
    Task WriteAsync(string path, Stream source, long length, CancellationToken cancellationToken);

    Task CreateFolderAsync(string path, CancellationToken cancellationToken);

    /// <summary>Fails when the new name is taken.</summary>
    Task RenameAsync(string path, string newPath, CancellationToken cancellationToken);

    /// <summary>Deletes a file, or a folder with its contents. There is no way back.</summary>
    Task DeleteAsync(string path, CancellationToken cancellationToken);
}

/// <summary>Shared storage, or one app's private files when a package is given.</summary>
public sealed class DeviceFileSystem : IDeviceFileSystem
{
    public const string SharedStorageRoot = "/sdcard";

    // Type and permissions, size, time, name. The name is last because it can contain the separator.
    private const string ListScript =
        "cd \"$1\" && find . -mindepth 1 -maxdepth 1 -exec stat -c \"%f|%s|%Y|%A|%n\" {} +";

    // The size check matters: if the connection drops, cat sees a normal end of input.
    private const string WriteScript =
        "cat > \"$2\" && [ \"$(stat -c %s \"$2\")\" = \"$3\" ] && mv -f \"$2\" \"$1\" || { rm -f \"$2\"; exit 1; }";

    private const string RenameScript =
        "if [ -e \"$2\" ] || [ -L \"$2\" ]; then echo \"File exists\" >&2; exit 1; fi; mv \"$1\" \"$2\"";

    // The check catches anything that rm -f leaves without an error.
    private const string DeleteScript =
        "rm -rf \"$1\"; if [ -e \"$1\" ] || [ -L \"$1\" ]; then exit 1; fi";

    private const string AppsScript =
        "for p in $(pm list packages -3 | cut -d: -f2); do "
        + "if run-as $p true 2>/dev/null; then echo \"+$p\"; else echo \"-$p\"; fi; done";

    private readonly IAdbClient _adb;
    private readonly string _serial;
    private readonly string? _package;

    public DeviceFileSystem(IAdbClient adb, string serial, string? package)
    {
        _adb = adb;
        _serial = serial;
        _package = package;
    }

    public string Root => _package is null ? SharedStorageRoot : "/data/data/" + _package;

    /// <summary>Installed apps by name, those that can be opened first.</summary>
    public static async Task<IReadOnlyList<DeviceApp>> ListAppsAsync(
        IAdbClient adb, string serial, CancellationToken cancellationToken)
    {
        var result = await adb.ShellAsync(serial, AppsScript, cancellationToken).ConfigureAwait(false);
        return result.Output.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 1 && line[0] is '+' or '-')
            .Select(line => new DeviceApp(line.Substring(1), line[0] == '+'))
            .OrderByDescending(app => app.CanOpen)
            .ThenBy(app => app.Package, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<DeviceFile>> ListAsync(string folder, CancellationToken cancellationToken)
    {
        var result = await RunAsync(ListScript, null, null, cancellationToken, folder).ConfigureAwait(false);
        var files = result.Output.Split('\n').Select(Parse).OfType<DeviceFile>().ToList();

        // Some system files can't be read inside a folder that can. Only an empty result is a failure.
        if (files.Count == 0 && result.Error.Trim().Length > 0)
        {
            throw DeviceFileException.From(result.Error);
        }

        return files;
    }

    public async Task ReadAsync(string path, Stream target, CancellationToken cancellationToken) =>
        Check(await RunAsync("cat \"$1\"", null, target, cancellationToken, path).ConfigureAwait(false));

    public async Task WriteAsync(string path, Stream source, long length, CancellationToken cancellationToken) =>
        Check(await RunAsync(
            WriteScript, source, null, cancellationToken,
            path, path + ".ade-partial", length.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false));

    public async Task CreateFolderAsync(string path, CancellationToken cancellationToken) =>
        Check(await RunAsync("mkdir \"$1\"", null, null, cancellationToken, path).ConfigureAwait(false));

    public async Task RenameAsync(string path, string newPath, CancellationToken cancellationToken) =>
        Check(await RunAsync(RenameScript, null, null, cancellationToken, path, newPath).ConfigureAwait(false));

    public async Task DeleteAsync(string path, CancellationToken cancellationToken) =>
        Check(await RunAsync(DeleteScript, null, null, cancellationToken, path).ConfigureAwait(false));

    internal static DeviceFile? Parse(string line)
    {
        var parts = line.TrimEnd('\r').Split(new[] { '|' }, 5);
        if (parts.Length != 5
            || !int.TryParse(parts[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var mode)
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            || !long.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }

        var name = parts[4].StartsWith("./", StringComparison.Ordinal) ? parts[4].Substring(2) : parts[4];
        var modified = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
        return new DeviceFile(name, (mode & 0xF000) == 0x4000, size, modified, parts[3]);
    }

    private static void Check(ShellResult result)
    {
        if (result.ExitCode is not (null or 0))
        {
            throw DeviceFileException.From(result.Error);
        }
    }

    private Task<ShellResult> RunAsync(
        string script, Stream? input, Stream? output, CancellationToken cancellationToken, params string[] arguments) =>
        _adb.ShellAsync(_serial, ShellCommand.Script(_package, script, arguments), input, output, cancellationToken);
}
