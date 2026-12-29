# User guide

## Requirements

| To | You need |
| --- | --- |
| Use the extension | Visual Studio 2022 (17.14 or later) or 2026, and Android SDK Platform Tools |
| See the button | A solution with a .NET for Android project, or a .NET MAUI project that targets Android |
| Copy files | Android 7 or later |
| Pair over Wi-Fi | Android 11 or later, with the phone and the PC on the same network |
| Open an app's private files | A Debug build of the app on the device |

## Open the window

Select the phone button on the Android toolbar, next to Device Log. The command is also in **Tools > Android** and in
**View > Other Windows > Device Explorer for Android**.

## Devices

The list follows what `adb` sees and updates by itself. Stopped emulators are listed too.

A device marked **Unauthorized** is waiting for you: unlock the phone and accept the debugging prompt.

### Start and stop an emulator

Select the green arrow next to a stopped emulator to start it, and the square next to a running one to stop it.
It stays marked **Starting** until Android is ready, then its files can be opened. You can stop it before that too.

Stopping works like closing the emulator's window. The emulator keeps running when Visual Studio closes.
To create an emulator, use **Tools > Android > Android Device Manager**.

## Pair a phone over Wi-Fi

On the phone, turn on **Settings > Developer options > Wireless debugging**. Then select **Pair device** in the window.

- **QR code:** on the phone, choose **Pair device with QR code** and scan the code. A code lasts 2 minutes.
- **PIN:** on the phone, choose **Pair device with pairing code**. Pick the phone in the list, or type the address and port it shows, then enter the 6-digit PIN.
- **On the network:** lists phones that are ready to connect. A phone paired with this PC before connects without a code.

## Files

Select an online device, then choose **Shared storage** or an app. Your startup project's app is listed first. Apps that
aren't Debug builds are listed but can't be opened, because Android protects their files.

| Action | How |
| --- | --- |
| Open a folder or file | Double-click, or Enter. Files open read-only: changes aren't sent back yet. |
| Go up one folder | The folder button, or Backspace |
| Go to a path | Type it in the path box and press Enter |
| Sort | Select a column header |
| Copy to the PC | Select items, then **Copy to PC** |
| Add files | **Add files**, or drag files and folders from Windows Explorer into the list |
| Rename | Right-click > **Rename**, or F2 |
| Delete | Right-click > **Delete**, or Del |

**Deleting is permanent.** Android has no recycle bin here.

When you copy a SQLite database, its `-wal` and `-shm` files are copied with it, because they can hold the latest data.
Close the app first to get a consistent copy.

Opened files go to a temporary folder that is deleted when Visual Studio closes.

## Settings

**Tools > Options > Device Explorer for Android** has two settings. Restart Visual Studio after changing them.

- **Language:** Visual Studio's language by default
- **Android SDK folder:** needed only if the SDK isn't found by itself
