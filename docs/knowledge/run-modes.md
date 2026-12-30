---
title: "Run modes"
read_when: "adding a page or an action, or changing start-up, hosting, the web copy, the installed app or migrations at start"
paths:
  - "src/ToolboxWeb.Web/Program.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/AppMode.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/AppVersion.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/WebModeRules.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/DesktopDownloadLink.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/DesktopOwnerSignInMiddleware.cs"
  - "src/ToolboxWeb.Web/Services/DeviceOwnerService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Storage/**"
  - "src/ToolboxWeb.Web/Controllers/AppController.cs"
  - "src/ToolboxWeb.Web/Content/sw.js"
  - "src/ToolboxWeb.Web/Content/manifest.webmanifest"
  - "src/ToolboxWeb.Web/appsettings*.json"
  - "src/ToolboxWeb.Web/Properties/launchSettings.json"
---

# Run modes

Also read: [desktop](desktop.md), [jira-common](jira-common.md).

## Target model

- The agreed target model (web without a database, Windows desktop with a database per device, a main server for licenses and releases) is in `docs/DEPLOYMENT_MODEL.md`.
- Work on it starts only when the owner picks a stage.

## Server and Desktop

- Run modes (`App:Mode`, `Infrastructure/Hosting/AppMode.cs`, injected into views as `AppMode`): `Server` is the shared IIS site and the default; `Desktop` (`--desktop`, `appsettings.Desktop.json`) keeps its data in `%LOCALAPPDATA%\Toolkit`, signs the device owner in automatically (`DeviceOwnerService`, `DesktopOwnerSignInMiddleware`), listens on 127.0.0.1 only and has no sign-in, sign-out, email, password or 2FA pages (`Infrastructure/Hosting/DesktopHost.cs`).
- The debug profile "Desktop (debug)" (`Properties/launchSettings.json`) keeps its own port (5199) and data folder (`artifacts/desktop-debug`) (2026-12-29). A second copy on the same data folder hands over to the one that runs and exits with code 0, so on the default folder F5 would only show the installed Toolkit.
- Every change must work in both modes; do not add sign-in or sign-out UI to the desktop.
- Relative `Storage:*` paths resolve against `AppModeInfo.DataRoot`.
- Migrations are preceded by an automatic backup (`DatabaseBackup`); keep migrations safe to apply on a desktop database nobody watches.

## Web

- Web mode (`App:Mode=Web`, the browser and phone site): Jira sign-in only, no database on disk (Identity runs on an in-memory SQLite that only holds Jira shadow users), `NoOpActivityLogService`.
- A controller or action that reads or writes app data carries `[NotInWebMode]` (`Infrastructure/Hosting/WebModeRules.cs`) and is not found there; Identity pages other than the Jira sign-in are blocked by path in `WebModeRules.UseWeb`.
- `AppNavigation` lists only the Jira screens, the focus timer, Compare text and the Code playground for Web.
- The focus timer only counts there (`FocusTimerPageViewModel.StoresSessions = false`, no `data-complete-url` on the header chip).
- `App:DesktopDownloadUrl` (with `{host}` replaced by the visitor's host, `DesktopDownloadLink`) adds "Download Toolkit for your computer" to the sign-in page and the account menu of the web and server copies; it is hidden on phones and on a desktop.
- Schema compare and SQL capture are desktop-only.

## Installed app (PWA)

- Installed app (all modes): `Content/manifest.webmanifest`, `Content/sw.js` (registered by `site.js` as `/sw.js?build=…`).
- The service worker caches only versioned static files, `/vendor`, `/lib`, `/brand` and `/offline.html`; never cache pages, Jira data or API answers.
- `/app/version` (`AppController`, `Infrastructure/Hosting/AppVersion.cs`) lets open pages offer a reload after a deployment; raise `<Version>` in the csproj for every release.
