# Troubleshooting

The log is in **View > Output**: choose **Device Explorer for Android** in the list. Remove private data before sharing it.

## The button is missing

- The solution must have a .NET for Android project, or a .NET MAUI project with an Android target. An iOS-only project doesn't count.
- Wait until Visual Studio has finished loading the projects.
- Right-click the toolbar area and check that the **Android** toolbar is shown.
- If you just installed the extension, close Visual Studio and run `devenv /updateconfiguration` once.

## Android platform tools weren't found

Install **Android SDK Platform Tools** from **Tools > Android > Android SDK Manager**, or set the SDK folder in
**Tools > Options > Device Explorer for Android**.

## A phone isn't in the list

- **USB:** turn on USB debugging, use a cable that carries data, and accept the prompt on the phone.
- **Wi-Fi:** turn on Wireless debugging. Android turns it off when the phone changes network.
- In a terminal, `adb devices` should list the phone. If it doesn't, the problem is between `adb` and the phone.

## An emulator doesn't start

The message above the list shows the reason given by the emulator, in English. The most common ones are:

- **Not enough space:** the emulator needs several gigabytes free on the drive that holds it.
- **Running multiple emulators with the same AVD:** it is already running, or still closing. Wait a moment and try again.

If there is no reason, start it from **Tools > Android > Android Device Manager** to compare.

## Pairing finds no phone

- The phone and the PC must be on the same network. Guest and company networks often block discovery between devices.
- A VPN on either side can block it too.
- In the **PIN** tab, you can type the address and port shown on the phone.
- The port for pairing differs from the port for connecting, and both change each time.

## An app's files can't be opened

Android allows it only for debuggable apps. Deploy your app in the Debug configuration.

## Permission denied

Android restricts some shared folders, such as other apps' folders in `Android/data`. The extension can't get around this.
