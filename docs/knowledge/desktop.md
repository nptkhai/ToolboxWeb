---
title: "Desktop: license, installer, window"
read_when: "changing the desktop license, activation, updates, the window or the tray icon"
paths:
  - "src/ToolboxWeb.Web/Services/Device*.cs"
  - "src/ToolboxWeb.Web/Services/License*.cs"
  - "src/ToolboxWeb.Web/Services/DesktopUpdateService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/LicenseRules.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/Desktop*.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/*Window*.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/TrayIcon.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/FileAssociation.cs"
  - "src/ToolboxWeb.Web/Controllers/ActivationController.cs"
  - "src/ToolboxWeb.Web/Controllers/DesktopController.cs"
  - "src/ToolboxWeb.Web/Views/Activation/**"
  - "src/ToolboxWeb.Web/Views/Desktop/**"
  - "tools/release/**"
---

# Desktop: license, installer, window

Also read: [run-modes](run-modes.md).

## License

- Desktop license (`docs/LICENSE_SERVER.md`, "Phía máy tính"): `DeviceIdentityService` (device id and key in `device.json`), `DeviceLicenseService` (offline check against `License:PublicKey`, talks to `License:ServerUrl`), `LicenseHeartbeatService`, `DesktopLicenseMiddleware`.
- Without a license every page goes to `/activate.html`; an expired or revoked license makes the desktop read-only, and every POST is refused unless the endpoint carries `[AllowWhenUnlicensed]` (`Infrastructure/Hosting/LicenseRules.cs`).
- Put that attribute only on actions that change no app data (a search, a comparison, a download) or that renew the license; a new read-only POST that should work on an ended license needs it.
- A development desktop without `License:PublicKey` checks nothing.
- `WireFormat.cs` is linked from `ToolkitLicense.Web`; do not copy it.

## Installer and updates

- Desktop installer and updates (`docs/RELEASE.md`): Velopack.
- `Velopack.VelopackApp.Build()…Run()` (with `.WithMarkdownOpenWith()` in between) stays the first statement of `Program.cs`.
- The release script (`tools/release/publish-desktop.ps1`, `.sh`) publishes win-x64 self-contained as a Windows application (`-p:OutputType=WinExe`: no console window; logs go to `%LOCALAPPDATA%\Toolkit\logs`; the .exe carries `docs/brand/toolkit.ico` through `<ApplicationIcon>`), writes `License:*` into the published `appsettings.Desktop.json` (never into the repository), adds `toolkit.desktop` (`DesktopHost.FlagFileName`, starts the copy as a desktop) and packs with packId `ToolkitApp`, so the app installs to `%LOCALAPPDATA%\ToolkitApp` and never shares a folder with the data in `%LOCALAPPDATA%\Toolkit`; keep those two apart.
- `DesktopUpdateService` downloads from `{License:ServerUrl}/updates` and restarts with `--no-window`; a required release (`updateRequired` in the heartbeat) keeps an installed copy on `/update.html`.

## Window and tray icon

- The window is Edge/Chrome `--app` (`AppWindow`, `Desktop:Window`); closing it leaves Toolkit running, shown by an icon next to the clock (`DesktopTray`, `TrayIcon`, `OpenAppWindows`: Win32 calls, no WinForms and no `net10.0-windows`; `Desktop:TrayIcon=false` turns it off, for example for a copy started by a script).
- "Quit" there and in the account menu closes the windows first (`DesktopTray.QuitAsync`), so unsaved changes still ask.
- The window of an installed copy carries the taskbar id of the shortcuts (`OpenAppWindows.JoinShortcutAsync`), so it shows under the pinned icon; starting Toolkit again brings the open window to the front, except for a file opened from Explorer.
- Never leave a window behind after quitting: the pinned icon would show it instead of starting Toolkit.

## Moving data by file

- Moving data between copies by file goes through `DataTransferService` (format `toolkit.export` v2, v1 is still read; Account > Personal data); saved secrets never go into that file.
