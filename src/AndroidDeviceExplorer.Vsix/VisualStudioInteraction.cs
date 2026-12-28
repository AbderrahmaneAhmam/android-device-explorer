using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using AndroidDeviceExplorer.Core.Files;
using AndroidDeviceExplorer.Core.Localization;
using AndroidDeviceExplorer.Core.ViewModels;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.Win32;

namespace AndroidDeviceExplorer.Vsix;

internal sealed class VisualStudioInteraction : IUserInteraction
{
    private readonly IServiceProvider _services;
    private readonly TextProvider _texts;
    private readonly Func<PairingViewModel> _createPairing;

    public VisualStudioInteraction(IServiceProvider services, TextProvider texts, Func<PairingViewModel> createPairing)
    {
        _services = services;
        _texts = texts;
        _createPairing = createPairing;
    }

    public string? PickFolder(string title)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        const int MaxPath = 4096;
        var shell = _services.GetService(typeof(SVsUIShell)) as IVsUIShell
            ?? throw new InvalidOperationException("The shell service is unavailable.");
        ErrorHandler.ThrowOnFailure(shell.GetDialogOwnerHwnd(out var owner));
        var path = Marshal.AllocCoTaskMem((MaxPath + 1) * sizeof(char));
        try
        {
            Marshal.WriteInt16(path, 0);
            var info = new[]
            {
                new VSBROWSEINFOW
                {
                    lStructSize = (uint)Marshal.SizeOf(typeof(VSBROWSEINFOW)),
                    pwzDlgTitle = title,
                    pwzDirName = path,
                    nMaxDirName = MaxPath,
                    hwndOwner = owner,
                },
            };
            return shell.GetDirectoryViaBrowseDlg(info) == VSConstants.S_OK ? Marshal.PtrToStringUni(path) : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    public IReadOnlyList<string> PickFiles(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FileNames : Array.Empty<string>();
    }

    public string? AskFolderName() => AskName("Files_NewFolder", "Dialog_FolderName", new TextBox());

    public string? AskNewName(string currentName)
    {
        // Selects the name without its extension, as Windows Explorer does.
        var name = new TextBox { Text = currentName };
        var dot = currentName.LastIndexOf('.');
        name.Select(0, dot > 0 ? dot : currentName.Length);
        return AskName("Files_Rename", "Dialog_NewName", name);
    }

    // Cancel is first: Enter must not delete.
    public bool ConfirmDelete(string question) => PromptDialog.Show(
        _texts, _texts["Files_Delete"], question, null,
        new[] { _texts["Files_Cancel"], _texts["Files_Delete"] }, cancel: 0) == 1;

    public void CopyText(string text) => Clipboard.SetDataObject(text);

    private string? AskName(string titleKey, string messageKey, TextBox name)
    {
        var answer = PromptDialog.Show(
            _texts, _texts[titleKey], _texts[messageKey], name,
            new[] { _texts["Dialog_Ok"], _texts["Files_Cancel"] }, cancel: 1);
        return answer == 0 ? name.Text : null;
    }

    public ConflictAnswer AskConflict(string fileName)
    {
        var all = new CheckBox { Content = _texts["Conflict_ApplyToAll"] };

        // Skip is first: Enter must not replace a file.
        var answer = PromptDialog.Show(
            _texts, _texts["Conflict_Title"], _texts.Format("Conflict_Question", fileName), all,
            new[] { _texts["Conflict_Skip"], _texts["Conflict_KeepBoth"], _texts["Conflict_Replace"] }, cancel: 0);
        var choice = answer switch
        {
            1 => ConflictChoice.KeepBoth,
            2 => ConflictChoice.Replace,
            _ => ConflictChoice.Skip,
        };
        return new ConflictAnswer(choice, all.IsChecked == true);
    }

    public void OpenInEditor(string path)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        VsShellUtilities.OpenDocument(_services, path);
    }

    public string? GetStartupApp()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return _services.GetService(typeof(SVsSolutionBuildManager)) is IVsSolutionBuildManager builds
            && ErrorHandler.Succeeded(builds.get_StartupProject(out var project))
            && project is IVsBuildPropertyStorage storage
            && ErrorHandler.Succeeded(storage.GetPropertyValue(
                "ApplicationId", string.Empty, (uint)_PersistStorageType.PST_PROJECT_FILE, out var id))
                ? id
                : null;
    }

    public void ShowPairing()
    {
        using var pairing = _createPairing();
        new PairingDialog(pairing).ShowModal();
    }
}
