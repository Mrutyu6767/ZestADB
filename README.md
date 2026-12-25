<p align="center">
  <img src="assets/app_icon.png" alt="ADB File Transfer Icon" width="110" />
</p>

# ZestADB (ADB File Transfer)

A lightweight, native Windows GUI for fast Android file transfers over ADB—built as a faster, more reliable alternative to Windows MTP.

## Features

- **Dual-Pane Browser:** Browse your PC and Android device (`/sdcard` or any accessible path) side by side with checkboxes, Select All, and Quick Jump shortcuts.
- **Zero-Setup Bundled ADB:** Both the installer and portable `.exe` bundle `adb.exe` & USB DLLs—no manual Platform Tools or system PATH setup needed!
- **Material 3 Expressive UI:** Rounded cards, pill buttons, custom expressive progress bar, and Dark/Light Mode toggle.
- **Real-Time Progress & Write Speed:** Live `%`, transferred/total MB, and `MB/s` write speed during transfers.
- **Full-Speed ADB Push & Pull:** Transfer large files and folders without MTP freezes or disconnects.
- **Drag & Drop:** Drag files or folders from Windows Explorer directly onto the Phone pane to push.
- **Turbo Tar Mode:** Packs folders with thousands of small files into a `.tar` on-device before pulling for much faster transfers.
- **Wireless ADB:** Connect to devices over Wi-Fi (`IP:Port`) directly from the toolbar.
- **Lightweight:** Pure .NET Framework WinForms (~20 MB RAM, zero external dependencies besides `adb.exe`).

## Download & Install

- **Windows Installer (Recommended):** Download **`ADBFileTransfer_Setup.exe`** from [Releases](https://github.com/Mrutyu6767/ZestADB/releases) — includes bundled `adb.exe` & USB DLLs, Desktop/Start Menu shortcuts, and Windows Apps uninstaller.
- **Portable:** Download **`ADBFileTransfer.exe`** (requires `adb.exe` in `PATH` or `C:\platform-tools\adb.exe`).

## Requirements
- No need from v1.2.0
- Windows 10 / 11
- [Android Platform Tools (`adb.exe`)](https://developer.android.com/tools/releases/platform-tools) in `PATH`, at `C:\platform-tools\adb.exe`, or placed next to `ADBFileTransfer.exe`.
- USB Debugging enabled on your Android device.

## Build from Source

No Visual Studio or .NET SDK required—Windows includes the C# compiler (`csc.exe`):

```bat
build.bat
```

The compiled executable will be created at `dist\ADBFileTransfer.exe`.

## Project Structure

```text
ADBFileTransfer/
├── src/
│   ├── Program.cs      # Application entry point
│   ├── AdbClient.cs    # Async ADB CLI wrapper (devices, ls, push, pull, tar, wireless)
│   └── MainForm.cs     # Dual-pane WinForms GUI
├── build.bat           # One-click Windows build script
├── LICENSE             # MIT License
└── README.md
```

## Credits

Created by **Mrutyu**.

## License

MIT — see [LICENSE](LICENSE).
