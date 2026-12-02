# Display Brightness for Windows

[简体中文](README_CHS.md) · [macOS edition](https://github.com/yi-ge/display-brightness)

A Windows tray app for adjusting the brightness of the display under the pointer. It uses the panel's system brightness controls or DDC/CI when available, with per-display software dimming for other displays.

## Run

Download the x64 or Arm64 portable ZIP from the [latest release](https://github.com/yi-ge/display-brightness-windows/releases/latest). Extract it to a folder you intend to keep and run `DisplayBrightness.exe`. Both builds include the .NET Desktop Runtime. The app runs under your Windows account. Find the yellow sun in the notification area, including the hidden icons menu. To launch at sign-in, enable **Start with Windows** in its menu. Use **Exit** to close the app. To remove it, disable startup, exit, and delete the extracted folder.

Windows 11 x64 was exercised on the target machine. See [win-test results](WIN_TEST.md) for verified paths and coverage gaps. Windows 11 Arm64 and Windows 10 LTSC desktop installations are build targets. Supported Windows releases are listed in the [.NET 10 requirements](https://learn.microsoft.com/dotnet/core/install/windows#supported-versions).

## Controls

| Control | Behavior |
| --- | --- |
| Keyboard brightness keys | Enabled by default. The app recognizes standard HID Consumer brightness keys delivered by Windows. Windows may handle firmware-specific laptop keys directly. |
| **Ctrl + Alt + ↓** / **Ctrl + Alt + ↑** | Decrease or increase brightness globally. Press again for another step. |
| **Ctrl + Alt + Shift + ↑** | Clear blackout and software dimming from every display. |
| **Controlled display** | Follow the pointer, or choose a specific display. When that display is unavailable, automatic selection applies until it returns. |
| Double-click the tray icon | Show the current percentage and progress bar. |

A press below the lowest visible level produces a black desktop overlay. Brighten once to restore the screen. DDC/CI blackout preserves the backlight level for immediate recovery. The cursor and some protected or exclusive surfaces can remain visible. Mirrored displays share one desktop surface and dim together.

External hardware control depends on DDC/CI support in the monitor, cable, dock, and Windows display driver. Software percentages are relative to the light the display emits at its current hardware setting. Windows still receives native HID keys, so it can change a built-in panel while the app adjusts a selected external monitor. Use the global shortcut when only the selected external display should change. A tray menu item lists shortcut conflicts if another app owns a combination.

## Build

With the .NET 10 SDK installed, run these commands from the repository root. Use `win-arm64` in place of `win-x64` to build for Arm64.

```powershell
dotnet run --project tests/CoreChecks.csproj -c Release
dotnet publish src/DisplayBrightness.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o artifacts/win-x64
```

MIT licensed. See [LICENSE](LICENSE).
