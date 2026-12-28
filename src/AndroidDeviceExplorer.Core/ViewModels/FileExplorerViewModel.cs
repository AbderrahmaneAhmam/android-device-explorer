using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Files;
using AndroidDeviceExplorer.Core.Localization;

namespace AndroidDeviceExplorer.Core.ViewModels;

public enum FileColumn
{
    Name,
    Size,
    Modified,
    Permissions,
}

/// <summary>The files of the selected device. All members are used on the UI thread.</summary>
public sealed class FileExplorerViewModel : ObservableObject
{
    private readonly IAdbClient _adb;
    private readonly TextProvider _texts;
    private readonly IUserInteraction _user;
    private readonly Action<Action> _runOnUiThread;
    private readonly Action<string> _log;
    private readonly string _openedFilesFolder;
    private IReadOnlyList<DeviceFile> _folder = Array.Empty<DeviceFile>();
    private CancellationTokenSource _browse = new();
    private CancellationTokenSource? _transfer;
    private string? _serial;
    private PlaceViewModel? _place;
    private string _path = string.Empty;
    private string _shownPath = string.Empty;
    private string _filter = string.Empty;
    private string? _message;
    private double _progress;
    private bool _hasDevice;
    private FileColumn _sortColumn;
    private bool _sortDescending;

    /// <param name="adb">The adb server.</param>
    /// <param name="texts">The language of the window.</param>
    /// <param name="user">Dialogs and editor.</param>
    /// <param name="runOnUiThread">Queues an action on the UI thread, in order.</param>
    /// <param name="log">English log.</param>
    /// <param name="openedFilesFolder">Where files opened in the editor are copied.</param>
    public FileExplorerViewModel(
        IAdbClient adb, TextProvider texts, IUserInteraction user,
        Action<Action> runOnUiThread, Action<string> log, string openedFilesFolder)
    {
        _adb = adb;
        _texts = texts;
        _user = user;
        _runOnUiThread = runOnUiThread;
        _log = log;
        _openedFilesFolder = openedFilesFolder;

        UiCommand Command(Func<object?, Task> execute, Func<object?, bool> canExecute) => new(execute, canExecute, ShowError);
        GoCommand = Command(_ => OpenFolderAsync(Path), _ => IsBrowsable);
        UpCommand = Command(_ => OpenFolderAsync(DevicePath.GetParent(_shownPath)), _ => IsBrowsable && _shownPath.Length > 1);
        RefreshCommand = Command(_ => OpenFolderAsync(_shownPath), _ => IsBrowsable);
        OpenCommand = Command(row => OpenAsync(Single(row)!), row => Single(row) is not null && IsBrowsable);
        CopyToPcCommand = Command(rows => CopyToPcAsync(ToFiles(rows)), rows => CanTransfer && ToFiles(rows).Count > 0);
        AddFilesCommand = Command(_ => AddAsync(_user.PickFiles(_texts["Files_Add"])), _ => CanTransfer);
        NewFolderCommand = Command(_ => CreateFolderAsync(), _ => CanTransfer);
        RenameCommand = Command(row => RenameAsync(Single(row)!), row => CanTransfer && Single(row) is { } r && !IsProtected(r.File));
        DeleteCommand = Command(rows => DeleteAsync(ToFiles(rows)), rows => CanTransfer && ToFiles(rows).Count > 0);
        CopyPathCommand = Command(
            rows =>
            {
                _user.CopyText(string.Join(Environment.NewLine, ToFiles(rows).Select(file => DevicePath.Combine(_shownPath, file.Name))));
                return Task.CompletedTask;
            },
            rows => ToFiles(rows).Count > 0);
        CancelCommand = Command(
            _ =>
            {
                _transfer?.Cancel();
                return Task.CompletedTask;
            },
            _ => IsTransferring);
    }

    public ObservableCollection<PlaceViewModel> Places { get; } = new();

    public ObservableCollection<FileRowViewModel> Files { get; } = new();

    public UiCommand GoCommand { get; }

    public UiCommand UpCommand { get; }

    public UiCommand RefreshCommand { get; }

    /// <summary>Parameter: the row to open, or a selection of one.</summary>
    public UiCommand OpenCommand { get; }

    /// <summary>Parameter: the selected rows.</summary>
    public UiCommand CopyToPcCommand { get; }

    /// <summary>Parameter: the row, or a selection of one.</summary>
    public UiCommand RenameCommand { get; }

    /// <summary>Parameter: the selected rows.</summary>
    public UiCommand DeleteCommand { get; }

    /// <summary>Parameter: the selected rows.</summary>
    public UiCommand CopyPathCommand { get; }

    public UiCommand AddFilesCommand { get; }

    public UiCommand NewFolderCommand { get; }

    public UiCommand CancelCommand { get; }

    public bool HasDevice { get => _hasDevice; private set => Set(ref _hasDevice, value); }

    public PlaceViewModel? SelectedPlace
    {
        get => _place;
        set
        {
            if (ReferenceEquals(_place, value))
            {
                return;
            }

            Set(ref _place, value);
            _shownPath = string.Empty;
            Show(Array.Empty<DeviceFile>());
            if (value is { CanOpen: false })
            {
                Path = string.Empty;
                Message = _texts["Error_NotDebuggable"];
            }
            else if (value is not null)
            {
                _ = Run(() => OpenFolderAsync(CreateFileSystem().Root));
            }

            RefreshCommands();
        }
    }

    /// <summary>The editable path. The list changes only with <see cref="GoCommand"/>.</summary>
    public string Path { get => _path; set => Set(ref _path, value); }

    public string Filter
    {
        get => _filter;
        set
        {
            Set(ref _filter, value ?? string.Empty);
            ShowRows();
        }
    }

    /// <summary>The last result, error or current transfer.</summary>
    public string? Message { get => _message; private set => Set(ref _message, value); }

    public bool IsTransferring => _transfer is not null;

    /// <summary>0 to 100, for the current file.</summary>
    public double Progress { get => _progress; private set => Set(ref _progress, value); }

    private bool IsBrowsable => _serial is not null && _place is { CanOpen: true };

    private bool CanTransfer => IsBrowsable && _shownPath.Length > 0 && !IsTransferring;

    /// <summary>Shows an online device's places, or nothing for null.</summary>
    public void SetDevice(string? serial)
    {
        if (_serial == serial)
        {
            return;
        }

        _browse.Cancel();
        _browse = new CancellationTokenSource();
        _transfer?.Cancel();
        _serial = serial;
        HasDevice = serial is not null;
        Places.Clear();
        SelectedPlace = null;
        Path = string.Empty;
        Message = null;
        if (serial is not null)
        {
            var shared = new PlaceViewModel(_texts["Files_SharedStorage"], null, true);
            Places.Add(shared);
            SelectedPlace = shared;
            _ = Run(() => LoadAppsAsync(serial, _browse.Token));
        }

        RefreshCommands();
    }

    public void SortBy(FileColumn column)
    {
        _sortDescending = _sortColumn == column && !_sortDescending;
        _sortColumn = column;
        ShowRows();
    }

    /// <summary>Copies PC files and folders into the current folder.</summary>
    public Task AddAsync(IReadOnlyList<string> pcPaths) =>
        pcPaths.Count == 0 || !CanTransfer
            ? Task.CompletedTask
            : Run(async () =>
            {
                var folder = _shownPath;
                await TransferAsync(
                    (transfer, token) => transfer.CopyToDeviceAsync(pcPaths, folder, token), _texts["Files_Added"]);
                if (_shownPath == folder)
                {
                    await LoadFolderAsync(folder);
                }
            });

    private async Task LoadAppsAsync(string serial, CancellationToken cancellationToken)
    {
        var apps = await Task.Run(() => DeviceFileSystem.ListAppsAsync(_adb, serial, cancellationToken), cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var startup = _user.GetStartupApp();
        foreach (var app in apps.OrderByDescending(app => app.Package == startup))
        {
            Places.Add(new PlaceViewModel(
                app.CanOpen ? app.Package : _texts.Format("Files_LockedApp", app.Package), app.Package, app.CanOpen));
        }
    }

    private async Task OpenFolderAsync(string path)
    {
        Message = null;
        await LoadFolderAsync(path.Trim() is { Length: > 0 } wanted ? wanted : CreateFileSystem().Root);
    }

    private async Task LoadFolderAsync(string path)
    {
        var place = _place;
        var token = _browse.Token;
        var fileSystem = CreateFileSystem();
        var files = await Task.Run(() => fileSystem.ListAsync(path, token), token);
        if (token.IsCancellationRequested || !ReferenceEquals(place, _place))
        {
            return;
        }

        _shownPath = path;
        Path = path;
        if (_filter.Length > 0)
        {
            Set(ref _filter, string.Empty, nameof(Filter));
        }

        Show(files);
        RefreshCommands();
    }

    private async Task OpenAsync(FileRowViewModel row)
    {
        var path = DevicePath.Combine(_shownPath, row.Name);
        if (row.IsFolder)
        {
            await OpenFolderAsync(path);
            return;
        }

        if (!CanTransfer)
        {
            return;
        }

        // A folder per opening, so that two files with the same name never collide.
        var folder = System.IO.Path.Combine(_openedFilesFolder, Guid.NewGuid().ToString("N").Substring(0, 8));
        var target = System.IO.Path.Combine(folder, DevicePath.ToWindowsName(row.Name));
        if (await TransferAsync(
            async (transfer, token) =>
            {
                Directory.CreateDirectory(folder);
                await transfer.CopyFileToPcAsync(path, target, row.File.Size, token).ConfigureAwait(false);
                File.SetAttributes(target, FileAttributes.ReadOnly); // changes aren't sent back yet
            },
            null))
        {
            _user.OpenInEditor(target);
        }
    }

    private async Task CopyToPcAsync(IReadOnlyList<DeviceFile> selection)
    {
        if (_user.PickFolder(_texts["Files_CopyToPc"]) is not { } target)
        {
            return;
        }

        var folder = _shownPath;
        var files = FileTransfer.IncludeDatabaseFiles(selection, _folder);
        await TransferAsync(
            (transfer, token) => transfer.CopyToPcAsync(folder, files, target, token), _texts["Files_Copied"]);
    }

    private async Task CreateFolderAsync()
    {
        if (_user.AskFolderName() is not { } name)
        {
            return;
        }

        if (!DevicePath.IsValidName(name))
        {
            Message = _texts["Error_InvalidName"];
            return;
        }

        var folder = _shownPath;
        var fileSystem = CreateFileSystem();
        await Task.Run(() => fileSystem.CreateFolderAsync(DevicePath.Combine(folder, name.Trim()), CancellationToken.None));
        await OpenFolderAsync(folder);
    }

    private async Task RenameAsync(FileRowViewModel row)
    {
        var name = _user.AskNewName(row.Name)?.Trim();
        if (name is null || name == row.Name)
        {
            return;
        }

        if (!DevicePath.IsValidName(name))
        {
            Message = _texts["Error_InvalidName"];
            return;
        }

        var folder = _shownPath;
        var fileSystem = CreateFileSystem();
        await Task.Run(() => fileSystem.RenameAsync(
            DevicePath.Combine(folder, row.Name), DevicePath.Combine(folder, name), CancellationToken.None));
        await OpenFolderAsync(folder);
    }

    private async Task DeleteAsync(IReadOnlyList<DeviceFile> files)
    {
        var folder = _shownPath;
        if (files.FirstOrDefault(IsProtected) is { } blocked)
        {
            Message = _texts.Format("Error_Protected", blocked.Name);
            return;
        }

        if (!_user.ConfirmDelete(files.Count == 1
            ? _texts.Format(files[0].IsFolder ? "Delete_Folder" : "Delete_File", files[0].Name)
            : _texts.Format("Delete_Many", files.Count)))
        {
            return;
        }

        var fileSystem = CreateFileSystem();
        var failed = new List<string>();
        Message = _texts["Files_Deleting"];
        var completed = await TransferAsync(
            async (_, token) =>
            {
                foreach (var file in files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        await fileSystem.DeleteAsync(DevicePath.Combine(folder, file.Name), token).ConfigureAwait(false);
                    }
                    catch (DeviceFileException e)
                    {
                        _log($"Delete failed: {e.Message}");
                        failed.Add(file.Name);
                    }
                }
            },
            _texts["Files_Deleted"],
            _texts["Files_DeleteCancelled"]);
        if (completed && failed.Count > 0)
        {
            Message = _texts.Format("Error_NotDeleted", string.Join(", ", failed));
        }

        if (_shownPath == folder)
        {
            await LoadFolderAsync(folder);
        }
    }

    private bool IsProtected(DeviceFile file) => DevicePath.IsProtected(DevicePath.Combine(_shownPath, file.Name));

    /// <summary>Runs one transfer at a time and returns whether it completed.</summary>
    private async Task<bool> TransferAsync(
        Func<FileTransfer, CancellationToken, Task> action, string? doneMessage, string? cancelledMessage = null)
    {
        using var cancellation = new CancellationTokenSource();
        SetTransfer(cancellation);
        ConflictChoice? forAll = null;
        var transfer = new FileTransfer(
            CreateFileSystem(),
            name =>
            {
                if (forAll is { } known)
                {
                    return Task.FromResult(known);
                }

                var answer = new TaskCompletionSource<ConflictChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
                _runOnUiThread(() =>
                {
                    try
                    {
                        var choice = _user.AskConflict(name);
                        forAll = choice.ApplyToAll ? choice.Choice : null;
                        answer.TrySetResult(choice.Choice);
                    }
                    catch (Exception e)
                    {
                        answer.TrySetException(e);
                    }
                });
                return answer.Task;
            },
            progress => _runOnUiThread(() =>
            {
                if (ReferenceEquals(_transfer, cancellation))
                {
                    Message = _texts.Format("Files_Copying", progress.Name);
                    Progress = progress.Total > 0 ? Math.Min(100, 100.0 * progress.Done / progress.Total) : 0;
                }
            }));
        try
        {
            await Task.Run(() => action(transfer, cancellation.Token), cancellation.Token);
            SetTransfer(null);
            Message = doneMessage;
            return true;
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            SetTransfer(null);
            Message = cancelledMessage ?? _texts["Files_Cancelled"];
            return false;
        }
        finally
        {
            SetTransfer(null);
        }
    }

    private void SetTransfer(CancellationTokenSource? transfer)
    {
        Set(ref _transfer, transfer, nameof(IsTransferring));
        Progress = 0;
        RefreshCommands();
    }

    private Task Run(Func<Task> action) => new UiCommand(_ => action(), _ => true, ShowError).ExecuteAsync();

    private void ShowError(Exception error)
    {
        _log($"File operation failed: {error.Message}");
        Message = error switch
        {
            DeviceFileException { Error: not FileError.Other } e => _texts["Error_" + e.Error],
            AdbException { Error: AdbError.DeviceTooOld } => _texts["Error_DeviceTooOld"],
            AdbException => _texts["Error_Disconnected"],
            IOException or UnauthorizedAccessException => _texts.Format("Error_Pc", error.Message),
            _ => _texts["Error_Other"],
        };
    }

    private void Show(IReadOnlyList<DeviceFile> files)
    {
        _folder = files;
        ShowRows();
    }

    private void ShowRows()
    {
        var compare = StringComparer.Create(_texts.Culture, ignoreCase: true);
        var visible = _folder
            .Where(file => _texts.Culture.CompareInfo.IndexOf(file.Name, _filter, System.Globalization.CompareOptions.IgnoreCase) >= 0)
            .OrderByDescending(file => file.IsFolder);
        IOrderedEnumerable<DeviceFile> Then<T>(Func<DeviceFile, T> key, IComparer<T>? comparer = null) =>
            _sortDescending ? visible.ThenByDescending(key, comparer) : visible.ThenBy(key, comparer);
        var sorted = _sortColumn switch
        {
            FileColumn.Size => Then(file => file.Size),
            FileColumn.Modified => Then(file => file.Modified),
            FileColumn.Permissions => Then(file => file.Permissions, StringComparer.Ordinal),
            _ => Then(file => file.Name, compare),
        };
        Files.Clear();
        foreach (var file in sorted)
        {
            Files.Add(new FileRowViewModel(file, _texts.Culture));
        }
    }

    private void RefreshCommands()
    {
        foreach (var command in new[]
        {
            GoCommand, UpCommand, RefreshCommand, OpenCommand, CopyToPcCommand, AddFilesCommand, NewFolderCommand, CancelCommand,
            RenameCommand, DeleteCommand, CopyPathCommand,
        })
        {
            command.Refresh();
        }
    }

    private DeviceFileSystem CreateFileSystem() => new(_adb, _serial!, _place!.Package);

    private static FileRowViewModel? Single(object? value) =>
        value as FileRowViewModel ?? (value is IList { Count: 1 } rows ? rows[0] as FileRowViewModel : null);

    private static IReadOnlyList<DeviceFile> ToFiles(object? rows) =>
        rows is IEnumerable list ? list.OfType<FileRowViewModel>().Select(row => row.File).ToList() : Array.Empty<DeviceFile>();
}
