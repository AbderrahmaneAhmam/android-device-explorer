using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AndroidDeviceExplorer.Core.Adb;
using AndroidDeviceExplorer.Core.Devices;
using AndroidDeviceExplorer.Core.Localization;
using AndroidDeviceExplorer.Core.Pairing;
using AndroidDeviceExplorer.Core.ViewModels;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace AndroidDeviceExplorer.Vsix;

/// <summary>
/// Loaded only when the window is first opened. Until then, Visual Studio shows or hides the command by itself,
/// from the UI context rule below.
/// </summary>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[InstalledProductRegistration("#110", "#112", "0.2.0")]
[Guid(PackageIds.Package)]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideToolWindow(typeof(DeviceExplorerWindow), Style = VsDockStyle.Tabbed, Window = ToolWindowGuids.SolutionExplorer)]
[ProvideOptionPage(typeof(GeneralOptionsPage), "Device Explorer for Android", "General", 120, 121, supportsAutomation: true)]
[ProvideUIContextRule(
    PackageIds.AndroidSolutionContext,
    name: "Solution has an Android project",
    expression: "Android | Maui",
    termNames: new[] { "Android", "Maui" },
    // MAUI is listed because a MAUI project may not report "Android" while Windows is its active target.
    termValues: new[] { "SolutionHasProjectCapability:Android", "SolutionHasProjectCapability:Maui" })]
public sealed class AndroidDeviceExplorerPackage : AsyncPackage
{
    private AndroidProjectWatcher? _projects;
    private DeviceService? _devices;
    private DeviceListViewModel? _viewModel;
    private bool _reopenWindow;
    private string? _openedFilesFolder;

    public override IVsAsyncToolWindowFactory? GetAsyncToolWindowFactory(Guid toolWindowType) =>
        toolWindowType == new Guid(PackageIds.DeviceExplorerWindow) ? this : null;

    protected override string GetToolWindowTitle(Type toolWindowType, int id) => DeviceExplorerWindow.Title;

    protected override Task<object> InitializeToolWindowAsync(
        Type toolWindowType, int id, CancellationToken cancellationToken) => Task.FromResult<object>(_viewModel!);

    protected override async Task InitializeAsync(
        CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        var options = (GeneralOptionsPage)GetDialogPage(typeof(GeneralOptionsPage));
        var texts = new TextProvider(TextProvider.ResolveCulture(options.Language, VisualStudioCulture.Get()));
        var sdk = new AndroidSdk(() => new[] { options.SdkFolder }.Concat(AndroidSdk.GetDefaultFolders()));
        var port = AdbClient.GetConfiguredPort(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"));
        var log = new OutputLog(this);
        var adb = new AdbClient(port);
        _devices = new DeviceService(adb, sdk, new ProcessRunner(), new EmulatorConsole(), log.Write);
        _openedFilesFolder = Path.Combine(
            Path.GetTempPath(), "AndroidDeviceExplorer", Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture));
        var user = new VisualStudioInteraction(this, texts, () => new PairingViewModel(new PairingService(adb), texts, log.Write));
        var files = new FileExplorerViewModel(adb, texts, user, RunOnUiThread, log.Write, _openedFilesFolder);
        _viewModel = new DeviceListViewModel(_devices, files, user, texts, RunOnUiThread, log.Write);

        if (await GetServiceAsync(typeof(IMenuCommandService)) is OleMenuCommandService commands)
        {
            var command = new OleMenuCommand(
                (_, _) => ShowWindow(), new CommandID(new Guid(PackageIds.CommandSet), PackageIds.OpenWindowCommand));
            command.BeforeQueryStatus += (_, _) =>
            {
                command.Visible = _projects?.HasAndroidProject == true;
                command.Enabled = command.Visible; // or a keyboard shortcut could still run it
            };
            commands.AddCommand(command);
        }

        var solution = await GetServiceAsync(typeof(SVsSolution)) as IVsSolution
            ?? throw new InvalidOperationException("The solution service is unavailable.");
        _projects = new AndroidProjectWatcher(solution, UIContext.FromUIContextGuid(new Guid(PackageIds.AndroidSolutionContext)));
        _projects.Changed += OnProjectsChanged;
        _viewModel.SetActive(_projects.HasAndroidProject);
    }

    protected override void Dispose(bool disposing)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (disposing)
        {
            _projects?.Dispose();
            _devices?.Dispose();
            DeleteOpenedFiles();
        }

        base.Dispose(disposing);
    }

    // They can hold an app's private data.
    private void DeleteOpenedFiles()
    {
        if (_openedFilesFolder is null || !Directory.Exists(_openedFilesFolder))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.GetFiles(_openedFilesFolder, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_openedFilesFolder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another program still uses one.
        }
    }

    private void OnProjectsChanged()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var hasAndroid = _projects!.HasAndroidProject;
        _viewModel!.SetActive(hasAndroid);

        var frame = FindToolWindow(typeof(DeviceExplorerWindow), 0, create: false)?.Frame as IVsWindowFrame;
        if (!hasAndroid && frame?.IsVisible() == VSConstants.S_OK)
        {
            _reopenWindow = true;
            ErrorHandler.ThrowOnFailure(frame.Hide());
        }
        else if (hasAndroid && _reopenWindow)
        {
            _reopenWindow = false;
            if (frame is not null)
            {
                ErrorHandler.ThrowOnFailure(frame.ShowNoActivate());
            }
        }
    }

    private void ShowWindow() => JoinableTaskFactory.RunAsync(
        () => ShowToolWindowAsync(typeof(DeviceExplorerWindow), 0, create: true, DisposalToken))
        .FileAndForget("androiddeviceexplorer/show");

    private void RunOnUiThread(Action action) =>
#pragma warning disable VSTHRD001 // Dispatcher keeps the updates in order, which JoinableTaskFactory doesn't promise.
        ThreadHelper.Generic.BeginInvoke(action);
#pragma warning restore VSTHRD001
}
