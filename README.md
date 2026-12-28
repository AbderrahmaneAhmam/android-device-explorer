# Android Device Explorer for Visual Studio

A Visual Studio 2022 (17.14 or later) and 2026 extension that shows Android phones and emulators in a tool window.
It is available only when the solution has a .NET for Android project, or a .NET MAUI project that targets Android.

Status: 0.1 in progress. The device list works. Browsing, copying and adding files come next.

- [Functional spec](https://claude.ai/artifact/2YDF32e5srLRbkcYJnfDw8)
- [Technical spec](https://claude.ai/artifact/KKNByeTP1YLyzNySUnyLVK)

## Projects

| Project | Contents |
| --- | --- |
| `src/AndroidDeviceExplorer.Core` | adb client, device service, view models and texts. No Visual Studio dependency. |
| `src/AndroidDeviceExplorer.Vsix` | Package, commands, options page and WPF window |
| `tests/AndroidDeviceExplorer.Core.Tests` | Unit tests, with a fake adb server |

## Build and test

The extension must be built with Visual Studio's MSBuild, not `dotnet build`. The "Visual Studio extension development"
workload is needed only for F5 debugging.

```powershell
dotnet test tests/AndroidDeviceExplorer.Core.Tests

# Produces src/AndroidDeviceExplorer.Vsix/bin/Release/AndroidDeviceExplorer.vsix
$msbuild = "C:\Program Files\Microsoft Visual Studio\18\Professional\MSBuild\Current\Bin\MSBuild.exe"
& $msbuild src/AndroidDeviceExplorer.Vsix -restore -p:Configuration=Release

# Installs into the experimental instance, separate from your normal Visual Studio
& $msbuild src/AndroidDeviceExplorer.Vsix -p:Configuration=Release -p:DeployExtension=true
& "C:\Program Files\Microsoft Visual Studio\18\Professional\Common7\IDE\devenv.exe" /rootsuffix Exp
```

The command is in View > Other Windows > Android Device Explorer. If it is missing from a new experimental instance,
close it and run `devenv /rootsuffix Exp /updateconfiguration` once.

## Add a language

For a language such as `de`:

1. Copy `Core/Localization/Strings.resx` to `Strings.de.resx` and translate it.
2. In the Vsix project, copy and translate `Commands.en.vsct`, `VSPackage.en.resx` and `fr/Extension.vsixlangpack`,
   and add them to the project file like the French ones.
3. Add the language to `LanguageConverter` and to `LocalizationTests.Languages`, which checks that nothing is missing.
