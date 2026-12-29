See your Android phones and emulators in Visual Studio, and manage their files without leaving it.

![Pairing a phone with a QR code, browsing its files, the right-click menu, and pairing with a PIN](https://raw.githubusercontent.com/AbderrahmaneAhmam/android-device-explorer/main/docs/images/demo.gif)

## Features

- **Devices:** a live list of phones and emulators, with their Android version, connection and status.
- **Emulators:** start and stop them from the list.
- **Files:** browse shared storage and the private files of your Debug apps. Copy files and folders to the PC, add, rename and delete.
- **Wi-Fi pairing:** pair a phone with a QR code or a PIN, or connect to a paired phone found on the network.
- **Languages:** English and French. The window follows Visual Studio's language.

The extension appears only when your solution has a .NET for Android project, or a .NET MAUI project that targets Android.

## Get started

1. Open a .NET MAUI or .NET for Android solution.
2. Select the phone button on the Android toolbar, next to Device Log. It is also in **View > Other Windows**.
3. Select a device to see its files, or select **Pair device** to add a phone over Wi-Fi.

## Requirements

- Visual Studio 2022 version 17.14 or later, or Visual Studio 2026
- Android SDK Platform Tools, which the .NET MAUI workload installs
- Android 7 or later to copy files, and Android 11 or later to pair over Wi-Fi
- A Debug build of an app to open its private files

## Privacy

No usage data is collected. Pairing codes are never saved or logged.

Android is a trademark of Google LLC. This extension is not affiliated with or endorsed by Google.
