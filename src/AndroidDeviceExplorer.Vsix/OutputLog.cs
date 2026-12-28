using System;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace AndroidDeviceExplorer.Vsix;

/// <summary>Writes to the extension's pane in the Output window, created on first use.</summary>
internal sealed class OutputLog
{
    private static readonly Guid PaneId = new("a95c1d37-08f2-4e6b-b1c4-93e07f5d2a68");

    private readonly AsyncPackage _package;
    private IVsOutputWindowPane? _pane;

    public OutputLog(AsyncPackage package) => _package = package;

    /// <summary>Can be called from any thread.</summary>
    public void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}";
        _package.JoinableTaskFactory.RunAsync(async () =>
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync(_package.DisposalToken);
            if (_pane is null && await _package.GetServiceAsync(typeof(SVsOutputWindow)) is IVsOutputWindow output)
            {
                var id = PaneId;
                output.CreatePane(ref id, "Device Explorer for Android", fInitVisible: 1, fClearWithSolution: 0);
                output.GetPane(ref id, out _pane);
            }

            _pane?.OutputStringThreadSafe(line);
        }).FileAndForget("androiddeviceexplorer/log");
    }
}
