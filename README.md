# Device Explorer for Android

A Visual Studio extension.

[![CI](../../actions/workflows/ci.yml/badge.svg)](../../actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE.txt)

See your Android phones and emulators in Visual Studio, and manage their files without leaving it.
For .NET MAUI and .NET for Android developers, in Visual Studio 2022 (17.14 or later) and Visual Studio 2026.

![Pairing a phone with a QR code, browsing its files, the right-click menu, and pairing with a PIN](docs/images/demo.gif)

> **Early version.** Try rename, delete and add on files you can afford to lose.

## Features

| Feature | Status |
| --- | --- |
| Live list of phones and emulators | Available |
| Start and stop emulators | Available |
| Browse shared storage and the private files of Debug apps | Available |
| Copy to the PC, add, rename and delete files | Available |
| Wi-Fi pairing by QR code or PIN, and network search | Available |
| English and French | Available |
| Edit a device file and send it back | Planned |

The extension appears only when the solution has a .NET for Android project, or a .NET MAUI project that targets Android.

## Install

In Visual Studio, open **Extensions > Manage Extensions**, search for **Device Explorer for Android** and install it.
You can also get it from the [Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=AHMAM.AndroidDeviceExplorer),
or download the `.vsix` file from the [latest release](../../releases/latest).

Then open a MAUI or Android solution and select the phone button on the Android toolbar, next to Device Log.
The [user guide](docs/user-guide.md) explains the rest.

## Documentation

- [User guide](docs/user-guide.md): devices, files, pairing, settings
- [Troubleshooting](docs/troubleshooting.md): common problems and where the log is
- [Development guide](docs/development.md): build, test and debug
- [Architecture](docs/architecture.md): how the code is organized, and why
- [Adding a language](docs/adding-a-language.md)
- [Releasing](docs/releasing.md): versions, GitHub releases and the Marketplace
- [Changelog](CHANGELOG.md)

## Contribute

Bug reports, translations and code are welcome. Start with [CONTRIBUTING.md](CONTRIBUTING.md).
Report security problems privately, as described in [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE.txt). Third-party software is listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Android is a trademark of Google LLC. This project is not affiliated with or endorsed by Google.
