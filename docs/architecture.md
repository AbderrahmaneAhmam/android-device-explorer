# Architecture

| Project | Contents |
| --- | --- |
| `src/AndroidDeviceExplorer.Core` | `adb` client, devices, files, pairing, view models and texts. .NET Standard 2.0, with no reference to Visual Studio or WPF. |
| `src/AndroidDeviceExplorer.Vsix` | Package, commands, options page, WPF window and dialogs. .NET Framework 4.8. |
| `tests/AndroidDeviceExplorer.Core.Tests` | Unit tests, run on .NET 10 and on .NET Framework 4.8, which is what Visual Studio uses. |

```mermaid
flowchart LR
    UI[WPF window and dialogs] --> VM[View models]
    VM --> D[DeviceService]
    VM --> F[FileTransfer and DeviceFileSystem]
    VM --> P[PairingService]
    D --> C[AdbClient]
    F --> C
    P --> C
    C -->|local socket, port 5037| S[adb server]
    D --> E[EmulatorConsole]
    E -->|local socket, from port 5554| Phones
    S --> Phones[Phones and emulators]
```

## Main decisions

**In-process extension.** The window, its position on the Android toolbar and the exact project check need APIs that only
the classic Visual Studio SDK offers. One package supports Visual Studio 2022 and 2026.

**Talk to the `adb` server directly.** The extension uses the same server as Visual Studio, over its local socket. It starts
one only if none is running and never stops it, so debugging sessions aren't interrupted. Pairing codes also stay out of
the process list.

**Emulators: started as a program, stopped through their console.** `emulator.exe` runs on its own, and its output gives the
reason when it can't start. Its local console gives the emulator's name before Android answers, and closes it cleanly.

**Available only for Android projects.** A UI context rule lets Visual Studio show or hide the command without loading the
extension. `AndroidProjectWatcher` then checks exactly, because the rule also accepts a MAUI project without an Android target.

**Files through shell commands.** Shared storage and app files use the same commands. For an app, they run through `run-as`,
which Android allows only for Debug builds.

**Device names are untrusted.** Scripts are constants, and values are passed as quoted arguments by `ShellCommand`. Names are
cleaned by `DevicePath.ToWindowsName` before being used on the PC.

**No half-written files.** A copy goes to a temporary name and is renamed when complete. For uploads, the size is checked
first, because a dropped connection looks like a normal end of file.

**The command exists twice.** Visual Studio needs one command table per language, so `Commands.en.vsct` and
`Commands.fr.vsct` must change together.

## Toolbar position

The button is placed in a group that belongs to Visual Studio's Android tools
(`{1cfa0a04-4933-454a-a332-2348cb39cb40}`, groups `0x0001` and `0x0012`). These IDs aren't documented. They are the same in
2022 and 2026, but a future version could change them. The command would then remain in **View > Other Windows**.
