using System.Collections.Generic;
using AndroidDeviceExplorer.Core.Files;

namespace AndroidDeviceExplorer.Core.ViewModels;

/// <summary>Dialogs and editor, implemented by Visual Studio. Used on the UI thread.</summary>
public interface IUserInteraction
{
    string? PickFolder(string title);

    IReadOnlyList<string> PickFiles(string title);

    /// <summary>Returns null when cancelled.</summary>
    string? AskFolderName();

    /// <summary>Returns null when cancelled.</summary>
    string? AskNewName(string currentName);

    bool ConfirmDelete(string question);

    void CopyText(string text);

    ConflictAnswer AskConflict(string fileName);

    void OpenInEditor(string path);

    /// <summary>The application ID of the startup project, or null.</summary>
    string? GetStartupApp();

    void ShowPairing();
}

public sealed class ConflictAnswer
{
    public ConflictAnswer(ConflictChoice choice, bool applyToAll)
    {
        Choice = choice;
        ApplyToAll = applyToAll;
    }

    public ConflictChoice Choice { get; }

    public bool ApplyToAll { get; }
}
