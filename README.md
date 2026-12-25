<p align="center">
  <img src="assets/app_icon.png" alt="ADB File Transfer Icon" width="110" />
</p>

# ZestADB (ADB File Transfer)

A lightweight, native Windows GUI for fast Android file transfers over ADB—built as a faster, more reliable alternative to Windows MTP.

## Screenshots

<p align="center">
  <img src="assets/screenshots/zestadb_dark.png" alt="ZestADB v3.3.0 Main Window" width="820" />
</p>
<p align="center">
  <img src="assets/screenshots/zestadb_setup.png" alt="ZestADB v3.3.0 Setup Installer" width="460" />
</p>

## Features

- **Dual-Pane Browser with Icons:** Browse your PC and Android device (`/sdcard` or any accessible path) side by side with folder/APK/archive/file icons, checkboxes, Select All, and Quick Jump shortcuts.
- **Zero-Setup Bundled ADB & Scrcpy:** Both `adb.exe` (Platform Tools) and `scrcpy` are bundled inside the app—no manual PATH or external downloads needed!
- **Tools Menu (v3.3.0):**
  - **Scrcpy Control Center:** Screen mirroring presets (`120 FPS`, `Low-Latency`, `Audio Only`, `Wireless`), `Stay Awake`, `Turn Screen Off`, and `Always on Top`.
  - **Recovery Mode & Full TWRP Control Panel:** Push/pull files, pull partitions rootlessly, manage Magisk/KernelSU modules, run `twrp` commands (Mount, Flash ZIP, Wipe, Format Data, Backup/Restore, Reboot), and **ADB Sideload (`.zip`)**.
  - **ADB Logcat & Crash Catcher:** Live `logcat` viewer, error/fatal filters, `dmesg`/`pstore`, and **Save Bootloop Zip**.
  - **ADB App & Debloat Manager:** Filter User/System/Disabled apps, Disable/Enable/Uninstall (`--user 0`), and Pull APKs.
  - **Screenshot & Screen Recorder:** PNG screenshots to PC/clipboard and **MP4 recording with system audio** (via bundled `scrcpy`).
  - **Device Info, Props & Reboot:** Active slot, SELinux, battery summary, searchable `getprop`, and 1-click reboot (System/Recovery/Bootloader/Fastbootd/EDL).
  - **Root Partition & `.img` Puller:** Scan & pull dynamic (`/dev/block/mapper`) and physical (`/dev/block/by-name`) partitions (`super`, `my_*`, `boot`, `dtbo`, etc.) straight to PC.
  - **Smart Media Backup:** Sync `DCIM`, `Download`, `Documents`, `Pictures`, and `Music` (skips existing files).
  - **Split APK / `.apks` / `.xapk` Installer:** Install split bundles and `.obb` files via `adb install-multiple`.
  - **Magisk / KernelSU Module Manager:** Enable, disable, remove, and flash module `.zip` files.
  - **Battery & Charging Monitor:** Live level, temperature, voltage, current (`mA`), health, and cycle count.
  - **Open URL / Send Text to Phone** & **Windows Right-Click "Send to Phone"**.
- **Material 3 Expressive UI:** Rounded cards, centered pill buttons, custom expressive progress bar, and Dark/Light Mode toggle.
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
│   ├── Program.cs      # Application entry point & --send CLI handler
│   ├── AdbClient.cs    # Async ADB CLI wrapper (devices, ls, push, pull, tar, wireless)
│   ├── ToolsDialogs.cs # Logcat, Scrcpy, App Manager, QuickSend & Explorer menu
│   └── MainForm.cs     # Dual-pane WinForms GUI
├── build.bat           # One-click Windows build script
├── LICENSE             # MIT License
└── README.md
```

## Credits

Created by **Mrutyu**.

## License

MIT — see [LICENSE](LICENSE).
