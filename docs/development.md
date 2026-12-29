# Development guide

## What you need

- Windows
- Visual Studio 2022 (17.14 or later) or 2026, with the **.NET desktop development** workload
- The .NET 10 SDK
- For F5 debugging: the **Visual Studio extension development** workload
- To try the extension: the **.NET MAUI** workload, and a phone or an emulator

## Build and test

The tests need no device: they use a fake `adb` server.

```powershell
dotnet test tests/AndroidDeviceExplorer.Core.Tests
```

Build the extension with Visual Studio's MSBuild. `dotnet build` can't package it.

```powershell
# Finds the MSBuild of your newest Visual Studio
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -find MSBuild\Current\Bin\MSBuild.exe

# Creates src/AndroidDeviceExplorer.Vsix/bin/Release/AndroidDeviceExplorer.vsix
& $msbuild src/AndroidDeviceExplorer.Vsix -restore -p:Configuration=Release
```

## Try it in Visual Studio

The experimental instance is a separate copy of Visual Studio's settings, so your normal one isn't affected.

```powershell
& $msbuild src/AndroidDeviceExplorer.Vsix -restore -p:Configuration=Release -p:DeployExtension=true
$devenv = & $vswhere -latest -property productPath
& $devenv /rootsuffix Exp
```

Open a MAUI or Android solution there. If the button is missing or does nothing, close the instance and run
`devenv /rootsuffix Exp /updateconfiguration`. The experimental instance doesn't always notice a new build by itself.

To debug, set `AndroidDeviceExplorer.Vsix` as the startup project and press F5.

## Before a pull request

Automated tests can't cover what needs Visual Studio or a real device. Try the parts you changed:

- **Availability:** a solution without mobile, .NET for Android, MAUI with Android, and iOS only
- **Files:** names with spaces, accents, quotes and Arabic letters, on shared storage and in an app
- **Copies:** cancel one, and disconnect the device during another
- **Emulators:** start one, stop it while it starts, stop it when it is online, and start it again
- **Appearance:** light and dark themes, French, and keyboard only

Use a phone or emulator whose files you can afford to lose.

## Dependencies

Versions are in `Directory.Packages.props`. Don't raise `Microsoft.VisualStudio.SDK` without a decision to drop older
Visual Studio versions: it sets the oldest one the extension can run in.
