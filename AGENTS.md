# ToolboxWeb Agent Guide

## ToolboxWeb Overview

- ToolboxWeb is an ASP.NET Core MVC app on .NET 9 with SQLite, EF Core migrations, ASP.NET Identity, Razor views, and static assets served from `Content/`.
- Read these files first when they are relevant:
  - `README.md` for run/build and source layout.
  - `docs/ARCHITECTURE.md` for layering, storage rules, and module flow.
  - `src/ToolboxWeb.Web/Program.cs` for runtime conventions such as `Content/` as web root and localization setup.
  - `src/ToolboxWeb.Web/Constants/ToolboxRouteSlugs.cs` for canonical page and tab slugs.
- This repo is server-rendered MVC, not a SPA. Prefer thin controllers, service-driven behavior, and Razor-first changes.
- Product name: users see **Toolkit** (owner decision 2026-11-14). Code keeps the ToolboxWeb names: repo, solution, project `src/ToolboxWeb.Web`, namespace `ToolboxWeb.Web`, CSS prefix `tbx-`, `window.Toolbox`, `localStorage` keys `toolbox.*`, cookies and `app.db`. Write "Toolkit" in user-facing text and new product names; do not rename code identifiers. Renaming the project folder first needs `.SetApplicationName("ToolboxWeb")` on Data Protection, or saved secrets stop decrypting.
- Logo: `docs/brand/README.md`. In the app use `Content/brand/toolkit-mark.svg` (sidebar, sign-in header, SVG favicon) and `Content/favicon.ico`; do not draw the mark in CSS or change its colors.
- The agreed target model (web without a database, Windows desktop with a database per device, a main server for licenses and releases) is in `docs/DEPLOYMENT_MODEL.md`. Work on it starts only when the owner picks a stage.
- Run modes (`App:Mode`, `Infrastructure/Hosting/AppMode.cs`, injected into views as `AppMode`): `Server` is the shared IIS site and the default; `Desktop` (`--desktop`, `appsettings.Desktop.json`) keeps its data in `%LOCALAPPDATA%\Toolkit`, signs the device owner in automatically (`DeviceOwnerService`, `DesktopOwnerSignInMiddleware`), listens on 127.0.0.1 only and has no sign-in, sign-out, email, password or 2FA pages (`Infrastructure/Hosting/DesktopHost.cs`). Every change must work in both modes; do not add sign-in or sign-out UI to the desktop. Relative `Storage:*` paths resolve against `AppModeInfo.DataRoot`. Migrations are preceded by an automatic backup (`DatabaseBackup`); keep migrations safe to apply on a desktop database nobody watches.
- Jira on a desktop: the connection is saved once on the Settings page (`/settings.html`, `SettingsController`) in `device.json` (`DeviceFileStore`), with the password or personal access token encrypted by Data Protection and never sent back to a page. `IDesktopJiraService` keeps one session and reopens it from the saved connection; `IJiraAuthService.GetCurrentSessionAsync` returns it on a desktop, so Jira screens and services keep calling the same method in both modes. Use `IJiraAuthService.IsAvailableAsync` to decide whether Jira UI shows. Without a connection, Jira screens redirect to Settings with `TempDataKeys.InfoMessage`; never add a Jira sign-in form to the desktop.
- Jira sign-in on the IIS site and the web copy has no time limit (owner decision 2026-12-11; `Services/JiraSessionStore.cs`, `AddSession` in `Program.cs`): it is kept in memory per browser session and ends only when the browser session ends (browser closed, cookies cleared), the same Jira account signs in elsewhere (one active sign-in per Jira address and user), the person signs out, or the app restarts (an IIS application pool's idle time-out, recycle, deployment). Do not add a fixed or idle expiry back. `Jira:SessionTimeoutHours` is only how often a desktop reopens its saved connection.
- Web mode (`App:Mode=Web`, the browser and phone site): Jira sign-in only, no database on disk (Identity runs on an in-memory SQLite that only holds Jira shadow users), `NoOpActivityLogService`. A controller or action that reads or writes app data carries `[NotInWebMode]` (`Infrastructure/Hosting/WebModeRules.cs`) and is not found there; Identity pages other than the Jira sign-in are blocked by path in `WebModeRules.UseWeb`. `AppNavigation` lists only the Jira screens, the focus timer, Compare text and the Code playground for Web. The focus timer only counts there (`FocusTimerPageViewModel.StoresSessions = false`, no `data-complete-url` on the header chip). `App:DesktopDownloadUrl` (with `{host}` replaced by the visitor's host, `DesktopDownloadLink`) adds "Download Toolkit for your computer" to the sign-in page and the account menu of the web and server copies; it is hidden on phones and on a desktop. Schema compare and SQL capture are desktop-only.
- Installed app (all modes): `Content/manifest.webmanifest`, `Content/sw.js` (registered by `site.js` as `/sw.js?build=…`). The service worker caches only versioned static files, `/vendor`, `/lib`, `/brand` and `/offline.html`; never cache pages, Jira data or API answers. `/app/version` (`AppController`, `Infrastructure/Hosting/AppVersion.cs`) lets open pages offer a reload after a deployment; raise `<Version>` in the csproj for every release.
- Kept screens (owner decision 2026-11-27; `Infrastructure/Web/ScreenFrames.cs`, `Views/Shared/ScreenShell.cshtml`, `Content/js/screens.js`, `Content/js/screen-frame.js`, `Content/css/screens.css`): on a wide window every screen runs in its own frame inside a shell (sidebar, header, a strip of open screens), so switching screens does not reload them. A page opened as the browser's own document (`Sec-Fetch-Dest: document`) is answered with the shell by the global `ScreenShellFilter` (the action runs, its view is not drawn) unless `App:KeepScreens` is false, the browser turned it off (cookie `toolbox.keepAlive=off`: account page > Display, or the Ctrl+K command), the window is phone-narrow (cookie `toolbox.narrow`, set by the layout) or the action carries `[NoScreenShell]` (activation, update, desktop exit, offline, code playground run, error). A page asked for by a shell frame (`Sec-Fetch-Dest: iframe`, same origin) is drawn by `_Layout` without sidebar, header, background, palette dialog or focus timer (`html[data-embedded]`, `--header-height: 0`). The service worker uses navigation preload so those headers reach the server. Browsers send `Sec-Fetch-*` headers only to https and localhost addresses, so a site opened over plain http by IP or computer name keeps plain pages. In a screen, `screen-frame.js` sends links to other `.html` pages and `/Identity/Account/Manage` through the shell, opens the shell's Ctrl+K (page commands added with `Toolbox.palette.add` show only while their screen shows) and shares the shell's `window.ToolboxFocus`; sign-in, activation and update pages take the whole window. Pages move with `Toolbox.go(href)` (never `location.href` for app pages), let polling wait while `Toolbox.isScreenVisible()` is false (a hidden screen is paused and gets a `resize` when shown again) and report unsaved work with `Toolbox.pendingChanges.add(fn)` (Files, the Jira due dates, a running SQL capture and Compare text with text not yet compared do; `screen-frame.js` also counts any POST form, or form marked `data-unsaved` that a script sends, someone typed in until it is sent, reset or its dialog closes — mark a form `data-no-unsaved` to leave it out), which the shell asks about before closing a screen. A page that must take the whole window (sign-in after a session ended) goes there with `Toolbox.goTop(href)`. Hidden `returnUrl` fields of the shell (the language switch) follow the shown screen, and remembered tabs of app pages take their name from `AppNavigation` in the current language. A dialog opened in a screen dims and locks the shell around it (`Toolbox.screens.setDialog`, `.tbx-screen-backdrop`); a click on the dimmed part closes it unless the dialog is `data-bs-backdrop="static"`. Screen keys, in the shell and in every screen: Alt+PageDown / Alt+PageUp next and previous, Alt+1…9 (9 is the last), Alt+Shift+W closes the shown screen; `?` in the shell shows the shown screen's help (`Toolbox.helpFor`). The strip: × or a middle click closes, right click (or Shift+F10) offers reload, close others and close all; the address bar and Back follow the shown screen; the list is remembered in `localStorage` (`toolbox.screens.v1:<hash of the user id>`) and a remembered screen loads only when shown. A maximum (`toolbox.screens.max`, account page, empty = none) never closes a screen by itself: opening one more asks which to close. The theme and background setting are copied into every screen. `tests/ui` checks pages with kept screens off (cookie) plus a `screens` entry for the shell.
- Desktop license (`docs/LICENSE_SERVER.md`, "Phía máy tính"): `DeviceIdentityService` (device id and key in `device.json`), `DeviceLicenseService` (offline check against `License:PublicKey`, talks to `License:ServerUrl`), `LicenseHeartbeatService`, `DesktopLicenseMiddleware`. Without a license every page goes to `/activate.html`; an expired or revoked license makes the desktop read-only, and every POST is refused unless the endpoint carries `[AllowWhenUnlicensed]` (`Infrastructure/Hosting/LicenseRules.cs`). Put that attribute only on actions that change no app data (a search, a comparison, a download) or that renew the license; a new read-only POST that should work on an ended license needs it. A development desktop without `License:PublicKey` checks nothing. `WireFormat.cs` is linked from `ToolkitLicense.Web`; do not copy it.
- Desktop installer and updates (`docs/RELEASE.md`): Velopack. `Velopack.VelopackApp.Build()…Run()` (with `.WithMarkdownOpenWith()` in between) stays the first statement of `Program.cs`. The release script (`tools/release/publish-desktop.ps1`, `.sh`) publishes win-x64 self-contained as a Windows application (`-p:OutputType=WinExe`: no console window; logs go to `%LOCALAPPDATA%\Toolkit\logs`; the .exe carries `docs/brand/toolkit.ico` through `<ApplicationIcon>`), writes `License:*` into the published `appsettings.Desktop.json` (never into the repository), adds `toolkit.desktop` (`DesktopHost.FlagFileName`, starts the copy as a desktop) and packs with packId `ToolkitApp`, so the app installs to `%LOCALAPPDATA%\ToolkitApp` and never shares a folder with the data in `%LOCALAPPDATA%\Toolkit`; keep those two apart. `DesktopUpdateService` downloads from `{License:ServerUrl}/updates` and restarts with `--no-window`; a required release (`updateRequired` in the heartbeat) keeps an installed copy on `/update.html`. The window is Edge/Chrome `--app` (`AppWindow`, `Desktop:Window`). Moving data between copies goes through `DataTransferService` (format `toolkit.export` v1, Account > Personal data); a new kind of user data that people keep belongs in that file too, and saved secrets never go into it.
- License server (`src/ToolkitLicense.Web`, `docs/LICENSE_SERVER.md`): a separate MVC app for the owner only, with its own SQLite database, Identity with **required** authenticator two-factor sign-in (`RequireTwoFactorMiddleware`), and a one-time setup code for the first admin. It links `tokens.css`, `components.css`, `vendor-sync.css`, Bootstrap, Inter, the Lucide sprite, the logo, the JSON localizer and `IconTagHelper` from `ToolboxWeb.Web` through the csproj; do not copy them, and remember that a change to those shared files shows in both apps. It never stores work, Jira or note data. Licenses, activation tokens and heartbeats use the `PREFIX.payload.signature` format in `Infrastructure/WireFormat.cs` (ECDSA P-256, IEEE P1363); keep it in step with the desktop side (M4) and the doc. Licenses are never deleted (revoke or replace), every admin change writes an `AuditEntry` in the same save, and every delete, reject, revoke, approve and re-issue asks in the confirm modal (`form[data-confirm]`, `Content/js/license.js`).

## CodeGraph Rules

- Repo-local rule: there is no `.codegraph` directory in the `ToolboxWeb` git root, so do not assume repo-local CodeGraph is available.
- Workspace note (machine-specific): on the maintainer's Windows workstation, a shared CodeGraph directory may exist at the parent workspace level, currently `D:\Source_Toolbox\.codegraph`. Other machines, CI, and cloud sessions will not have it.
- If CodeGraph tooling is available and usable, prefer it before broad manual searching.
- If CodeGraph CLI or tools fail, for example with `unable to open database file`, fall back immediately to normal shell search and file reads.
- Never block work on CodeGraph availability.

## Architecture Rules

- Controllers should stay thin: receive the request, validate `ModelState`, call services, and return a view, redirect, or JSON result.
- Business logic belongs in `src/ToolboxWeb.Web/Services/`.
- Domain entities in `src/ToolboxWeb.Web/Domain/` describe persisted concepts and should not absorb UI logic.
- View models in `src/ToolboxWeb.Web/ViewModels/` shape form input and page state for Razor views.
- Technical integrations belong under `src/ToolboxWeb.Web/Infrastructure/`.

## Data And Persistence Rules

- Every user-owned entity must be filtered by `UserId` in services and queries.
- When adding a new module, follow this order:
  - add or update `Domain` entities when persistence is needed,
  - add `ViewModels`,
  - add service interface and implementation,
  - register the service in `Extensions/ServiceCollectionExtensions.cs`,
  - add controller actions,
  - add or update Razor views,
  - add activity logging for important create, update, delete, complete, or use actions,
  - add a migration if schema changed.
- When changing schema, update both the entity model and `ApplicationDbContext`, and explicitly consider migration compatibility risk.
- If a schema change touches `ApplicationUser` or any table read by built-in ASP.NET Identity pages, verify the actual runtime database file is updated before considering the task done.
- For identity-facing schema additions, do not validate only the custom page you edited. Also test the built-in tabs that still query the same user record, especially `Manage/Index`, `Manage/Email`, `Manage/ChangePassword`, `Manage/TwoFactorAuthentication`, and `Manage/PersonalData`.
- Do not bypass service-layer user isolation by querying DbContext directly from views or controllers.
- Treat the configured `Storage` paths as runtime-owned data. In Production, keep the SQLite database, uploaded files, and Data Protection keys outside the published website directory.
- Serve `/uploads` from the configured external uploads directory; do not add user-uploaded files back into `Content/` or the publish package.
- Keep `app.db` and `Content/uploads/**` excluded from publish so deployments cannot overwrite or delete user data.

## Routing, Localization, Encoding

- Public pages should follow the `.html` route convention used by the current source.
- Use `ToolboxRouteSlugs` for canonical page and tab routes instead of scattering hardcoded URLs.
- Screens in the Jira group are named without the word "Jira" (owner decision 2026-11-19): **Statistics** (`/statistics.html`, `JiraController.DashboardPage`, `Views/Jira/Dashboard.cshtml`) and **Task management** (`/tasks.html`, `WorklistPage`, `Views/Jira/Worklist.cshtml`). The group also has **Catalogs** (`/catalogs.html`). Code identifiers keep their Jira names. The old `/jira-dashboard(.html)` and `/jira-worklist(.html)` redirect permanently (`ToolboxRouteSlugs.LegacyPages`); keep those redirects.
- `ViewModels/AppNavigation.cs` is the one list of the app's pages: the sidebar, the breadcrumb, the Ctrl+K command palette and the "G then letter" shortcuts all read it. A new page gets one entry there (key, route, Lucide icon, label key, a free G letter or none, the group); do not add sidebar links or palette entries by hand.
- `Content/` is the real web root. Do not assume `wwwroot/`.
- User-facing text should prefer localization keys in:
  - `src/ToolboxWeb.Web/Localization/vi-VN.json`
  - `src/ToolboxWeb.Web/Localization/en-US.json`
- Avoid pasting long inline Vietnamese literals directly into `cshtml` when a localization key is appropriate.
- If text appears mojibake or broken, fix it with clean UTF-8 content or localization keys instead of copying the broken text forward.
- Preserve the file's existing line-ending style when editing. For repo text files that are already Windows-style, keep `CRLF` and do not leave mixed `CRLF/LF` endings after partial edits.
- After touching localization or other text-heavy files such as `.json`, `.cshtml`, `.css`, and `.js`, normalize line endings before finishing if the editor/tool introduced mixed endings.

## Identity UI Rules

- `Areas/Identity/Pages/Account/Manage/` is a shared surface that mixes local pages and package-provided pages. Do not customize only one page and assume the rest of the folder will visually match.
- Before changing any page inside `Account/Manage`, inspect the folder-level `_Layout.cshtml`, `_ViewStart.cshtml`, nav behavior, and whether package pages in the same folder will inherit the same wrapper.
- If you introduce a custom manage page layout, make it folder-wide so tab switches do not jump between different wrappers or duplicate navigation blocks.
- When you add profile or account UI that reads user data, make sure it degrades safely if the current runtime database has not yet picked up the newest schema.
- Every Identity page the app shows is a local page under `Areas/Identity/Pages/Account/` (sign-in, register, two-factor sign-in, recovery code, lockout, and all `Manage/` pages), written in localization keys. Do not fall back to the package's English pages. Manage pages derive from `Manage/ManagePageModel` and render inside `Manage/_Layout.cshtml`.
- Jira accounts have no ToolboxWeb password: the password and two-factor tabs are hidden for them.
- No email sender is configured, so there is no "forgot password" and the email cannot be changed. Do not add flows that depend on sending email until a sender exists.
- Deleting a to-do is soft: `ChecklistItem.DeletedAt` is set so "Undo" can restore it, and `ChecklistService` purges it after a day. Every to-do query goes through `ChecklistService` and skips rows with `DeletedAt`.
- Quick links: addresses go through `QuickLinkUrl` (adds `https://` when missing, accepts http, https, ftp and file, compares without scheme, `www.` and a trailing slash). Browser bookmark files are read and written by `Infrastructure/Bookmarks/BookmarkHtml`. Opening a link from the page counts it (`MarkOpened`).
- Focus timer: the countdown is `Content/js/focus-clock.js` (`window.ToolboxFocus`), loaded on every signed-in page, with its state in the browser (`toolbox.focus.v1`, settings `toolbox.focus.settings.v1`). It shows the header chip, saves a finished focus session itself (`FocusTimer/Complete` with the real start and end, `StartedAtMs`/`EndedAtMs`, deduplicated by start time) and moves to a short or long break. A session that cannot be saved waits in `toolbox.focus.unsaved.v1` and is sent again every 30 seconds and when the browser comes back online. The end chime plays for about seven seconds and stops on any click or key. The timer page (`focus-timer.js`) only drives it; do not add a second countdown.
- Compare text (`/text-compare.html`, `TextCompareController`, `Views/TextCompare/Index.cshtml`, group CÔNG CỤ, G then X, all three run modes): the comparison runs in the browser only (`Content/js/text-compare.js`: jsdiff for lines and changed words, highlight.js for code colours; `Content/js/text-compare-report.js` builds the exported standalone HTML report from the light `:root` tokens). Nothing is posted, so it needs no `[NotInWebMode]` or `[AllowWhenUnlicensed]`. The last 10 comparisons stay in `localStorage` (`toolbox.textCompare.recent.v1:<hash of the user id>`; sides over 300,000 characters are not kept) and are not part of `toolkit.export`. Code colours use the `--syntax-*` tokens; do not load a highlight.js theme stylesheet. The language box is a Kendo ComboBox (a plain select when Kendo is missing); "Copy" copies one side's text (buttons in each input box and each result column head), never the +/- result; every line shows by default and "Collapse unchanged lines" (off by default, remembered in `toolbox.textCompare.prefs.v1`) folds long equal runs, in the page and in the exported report.
- Code playground (`/code-playground.html`, `CodePlaygroundController`, `Views/CodePlayground/Index.cshtml`, group CÔNG CỤ, G then H, all three run modes): HTML/CSS/JS with a live result. The user's code runs only in an `iframe` with `srcdoc` and `sandbox="allow-scripts allow-modals allow-forms allow-popups"`; never add `allow-same-origin`, and never show the code through a blob URL or `document.write` in a Toolkit window (both run it with Toolkit's origin). `Content/js/code-playground-sandbox.js` builds the page (also for Download and for `/code-playground/run.html`, the "Open in a new tab" page that receives it by `postMessage` from the same origin) and its bridge sends console output back by `postMessage` with a per-run token, which `code-playground.js` checks together with the frame. The editor is CodeMirror 5 with the theme `cm-s-toolkit` from the `--syntax-*` tokens (no CodeMirror theme files); Format loads js-beautify on demand; the frame background is `--preview-canvas`. The draft and up to 20 named pieces of work stay in `localStorage` (`toolbox.playground.v1:<hash of the user id>`, `Infrastructure/Web/BrowserStorageKey`), view choices in `toolbox.playground.prefs.v1`; they are not part of `toolkit.export`. Share puts the work, compressed, in the `#code=` fragment. The app sets no Content-Security-Policy today; one added later must still allow inline scripts in that frame.
- Files & folders (`/files.html`, `FilesController`, `Views/Files/Index.cshtml`, group CÔNG CỤ, G then E): roots (`FileRoot`, per user, in the database, not part of `toolkit.export` because the paths belong to one machine) and their tree, files in tabs (Ctrl+P finds folders and files by name, folders listed first; a folder opens in the tree, a file in a tab; a middle click closes a tab; the press is cancelled so Windows browsers do not start auto-scrolling). Every copy button on the page goes through `NS.copyPlain` (`files.js`), which falls back to a hidden text box on plain http where `navigator.clipboard` is missing. Who may use it is `Infrastructure/Files/FilesAccess.cs` with `[FilesAccessRequired]` (404 otherwise): the desktop owner always; on the IIS site only local accounts in `Files:AllowedUsers` and Jira accounts in `Files:AllowedJiraUsers` (`{ BaseUrl, Username }`; both the Jira address and the user name must match, because people type the address on the sign-in page), and only folders under `Files:AllowedFolders` (all empty by default, so nobody); never the web copy (`[NotInWebMode]`). Pages send a root id and a relative path only; `FilePathGuard.Resolve` refuses `..`, absolute paths, `:` streams, device names and links that leave the root, and `FilesAccess.IsFolderAllowed` follows links (`FilePathGuard.RealPath`). Text is read and written by `TextFileCodec` (BOM, UTF-8/UTF-16/ANSI code page, line ending kept). `/Files/Raw` shows only images and PDF inline (with `nosniff` and a sandbox CSP); everything else is a download, so a stored HTML or SVG file never runs as a Toolkit page. Markdown is rendered with markdown-it and always cleaned with DOMPurify (`Content/js/files/files-markdown.js`); do not insert file content as HTML without it. Windows-only parts (folder and "Save as" dialogs through COM on an STA thread, Recycle Bin, Explorer, default program) are in `Infrastructure/Files/WindowsShell.cs`, behind `OperatingSystem.IsWindows()`; the dialogs and the Recycle Bin are desktop only, and elsewhere the page draws its own folder picker. "Open with the default program" (named after the usual program for Office files, "Open in Excel") and "Open the containing folder" work wherever `FilesAccess.CanOpenOnThisMachine` holds: the desktop, or the IIS / Visual Studio copy reached from a loopback address while it runs in a signed-in Windows session (never an application pool, never a visitor on another computer); a file type with no program in Windows answers `noProgram`, shown as a warning. Office and other unviewable files show an info card with those buttons, or a download plus a note saying why. Copied paths are always the full path on the machine that runs Toolkit (owner decision 2026-11-23; on the IIS site the program buttons stay hidden because the application pool has no screen, so people paste the path into Explorer); the "…" menu of a file also shows it in the tree and copies its path or its folder's path. Limits: 5 MB editable, 20 MB shown as text, 2,000 entries listed per folder. Open tabs, expanded folders, the tree width and whether the tree is hidden (wide screens; a drawer on phones) stay in `localStorage` (`toolbox.files.state.v1:<hash of the user id>`). A new kind of file view goes into `Content/js/files/files-viewers.js`. Editing (`Content/js/files/files-editor.js`): one CodeMirror 5 editor (theme in `Content/css/codemirror-toolkit.css`, shared with the Code playground) with one `CodeMirror.Doc` per tab; `POST /Files/Save` sends the hash the file was read with and answers `conflict` (the page asks Reload / Overwrite / Compare), `deleted` or `encoding` (a legacy code page that cannot hold the text: the page offers UTF-8); the server writes to a temporary file next to the original and swaps it in (`File.Replace` on Windows). Unsaved text is kept as a draft in IndexedDB (`toolbox-files`) and offered back when the file is opened again; open files are checked every 5 s through `GET /Files/Info`. The autosave and side-preview choices and the editor's share of the split (the bar between editor and preview is dragged, moved with the arrow keys, or double-clicked for half and half) are in `toolbox.files.prefs.v1`. Saving is a data change, so an ended desktop license refuses it. Managing files (`Content/js/files/files-manage.js`): new file / folder, a menu per node (right click, Shift+F10 or "…"), F2 rename, Delete, duplicate as "name (copy)", copy path, drag and drop inside the tree (Ctrl/Alt copies; every move asks first) and from Explorer (`POST /Files/Upload`, asks before replacing). The root folder itself is never renamed, moved or deleted from Toolkit. Delete goes to the Windows Recycle Bin on a Windows desktop and to Toolkit's trash elsewhere (`Services/Files/FileTrashService.cs`: `Storage:FilesTrashPath`, default `files-trash` next to the database, then `<hash of the user id>/`, restore or delete for good, purged after `Files:TrashDays` by `FileTrashCleanupService`). Outside changes reach the tree through `GET /Files/Changes?since=<cursor>` every 3 s (`FileChangeFeed` over one `FileSystemWatcher` per root, `FileWatchService`); do not replace it with a held-open connection (it breaks `networkidle` checks and some IIS proxies). A change reloads only the folder it touched, quietly (`reloadFolder` in `files.js`): rows that stay keep their element, so the tree never blanks to "Loading" or loses folders open under it, focus or scroll, and an identical listing changes nothing; a root the watcher lost track of reloads its open folders the same way. The watcher ignores Windows' "folder changed" event (sent for every write inside a folder), which would otherwise reload the parent — the whole root for a top-level folder. Every create, rename, move, copy, delete and restore writes one activity entry. Extras (`Content/js/files/files-extras.js`): search in content (Ctrl+Shift+F, `GET /Files/Search`, text files up to 2 MB, 300 lines or 6 s), recent and pinned files (`toolbox.files.lists.v1:<hash>`), table of contents, show hidden files and filter by kind, paste an image into Markdown (saved as `assets/image-<time>.png` next to the file), checks (JSON, YAML with js-yaml, Markdown links through `POST /Files/Missing`), export Markdown as standalone HTML (light tokens and the `.fx-md` rules copied in, like the Compare text report), and page commands in Ctrl+K through `Toolbox.palette.add({ id, label, icon, keywords, run })` (Ctrl+Shift+P opens the palette there). On a Windows desktop the installer hooks (`FileAssociation`, `Velopack.VelopackApp.Build().WithMarkdownOpenWith().Run()`) add Toolkit to "Open with" for .md files in HKCU, never as the default; `--open-file <path>` reaches the running copy as `/files.html?open=<path>` (`Desktop:StartPath`), which asks before adding the file's folder as a root (`POST /Files/OpenPath`, desktop only).
- Deleting an account goes through `IAccountService.DeleteAccountAsync`, which also deletes every user-owned row and the profile images. A new user-owned table must be added there.

## Third-Party License Policy

- ToolboxWeb must not depend on commercial, trial, or paid-license code. This applies to everything that ships with the app: NuGet packages, files under `Content/lib/` and `Content/vendor/`, fonts, icons, and images.
- License tiers:
  - **Allowed:** MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, SIL OFL 1.1 (fonts only).
  - **Owner approval required** (record the decision in `THIRD-PARTY-NOTICES.md` before merging): MPL-2.0, LGPL, any "free but proprietary" vendor license such as Microsoft Software License Terms, and any package whose license is a file instead of an SPDX expression.
  - **Forbidden:** commercial or trial licenses (for example `@progress/kendo-drawing`, Kendo UI for jQuery commercial widgets, Telerik, DevExpress, Syncfusion, Aspose), GPL/AGPL for shipped code, and pre-release or preview license terms used outside development.
- Before adding or upgrading any dependency:
  - read the actual `LICENSE` file of the package, not only the registry summary;
  - check its dependencies too. An Apache-2.0 package can still require a commercial package at runtime, as Kendo UI Core does with `@progress/kendo-drawing`;
  - add or update the entry in `THIRD-PARTY-NOTICES.md` (name, version, license, location) in the same change.
- Keep the copyright and license headers inside vendored `.min.js` and `.css` files.
- Kendo UI Core needs the global `window._progress_kendo_drawing` to exist before `kendo.ui.core.min.js` loads. Provide an empty placeholder object written in this repo. Never load `@progress/kendo-drawing` itself. Kendo features that need it (ColorPicker, PDF export, drawing) are not available; use a native `<input type="color">` for color input.
- Copying design ideas is fine. Copying another product's logo, name, icon set, illustrations, brand colors, or CSS and asset files is not. This applies to the Linear-inspired direction in the UI Standard below.
- Dev-only tooling (for example Playwright under `tests/ui/`) does not ship with the app, but should still use allowed licenses. Ask before adding tooling that needs owner approval.

## Frontend Library Rules

- Bootstrap is the default base UI layer.
- Kendo UI Core is the widget layer used when richer client behavior is needed.
- Tabulator is the editable grid solution currently in use.
- Asset-present libraries such as `FullCalendar` and `Quill` should be treated as available assets, not automatically as wired, supported live integrations. SheetJS is used for Excel export (Jira Search) and is loaded only when the user exports.
- Charts use Apache ECharts through `Content/js/charts.js` (`ToolboxCharts.create(el, build)`): `build(tokens)` returns the ECharts option with colors read from `tokens.css`, and the chart redraws itself on a theme change and resizes with its box. `ToolboxCharts.toPng(chart)` paints a chart onto a canvas for a PNG download (the font family is written with single quotes, so the SVG stays valid). Do not call `echarts.init` directly or put color literals in a chart option.
- For Kendo UI Core, only live-use widgets that are confirmed usable in the current local bundle.
- If a Kendo widget is missing from the current bundle, use a catalog note or fallback pattern instead of initializing it blindly.
- Shared frontend controls must be instance-scoped. Do not rely on global IDs or one-off selectors when the same control can appear multiple times on one screen.
- For reusable upload-like controls, keep JavaScript queries relative to the control root and require unique `InputName` and removed-state field names per instance so add, update, and delete flows do not leak across controls.
- SQL Server connection forms use `Views/Shared/_SqlConnectionForm.cshtml` with `SqlConnectionFormViewModel` and `Content/js/sql-connection.js` (`ToolboxSqlConnection.init(panel, options)`; `read`, `set`, `test`, `setStatus`, `status`, `remember`, `databases`, `setDatabases`). Pages add their own rules through `onTested`, `onChange`, and `beforeTest` instead of copying the form. `recent: true` turns on the shared "Recent" menu (`toolbox.sqlConnection.recent.v1`, never the password). "Trust the server certificate" is off by default and shows a warning when ticked; keep it that way. Schema compare locks Compare until both sides passed a test; a page that writes to SQL Server confirms in a modal that names the statements.
- Jira screens share `Content/js/jira-common.js` (`window.ToolboxJira`): ISO period dates, status pills (`statusPill`; server side `JiraStatus.PillClass`), Tabulator defaults and formatters (`grid.options`, `grid.formatters`), the period picker (`Views/Jira/_JiraPeriodPicker.cshtml` + `periodPicker`), the filter chip bar (`chipBar`, `statusFilters`, `statusCounts`), grouping by parent issue (`grid.parentGroupHeader`), "late by N days" and "not estimated" cells (`grid.formatters.dueWithLate`, `grid.formatters.estimate`), the phone "+" column (`grid.isNarrow`, `grid.collapseColumn`) and the JQL block (`Views/Jira/_JiraJqlBlock.cshtml` + `jql.update`, `jql.format`). New Jira screens use these instead of copying date, status, or picker code. Load it after `format.js` and before the page script.
- Jira catalogs (**Catalogs**, `/catalogs.html`, `JiraCatalogController`, `Views/JiraCatalog/Index.cshtml`, G then M, all three run modes): projects, statuses with their status category, issue types, Sub-task Type, priorities, resolutions, favourite filters, users, versions (only the projects chosen in its settings), workflows and Jira's config. Workflows (`JiraWorkflowReader`, GET only) ask every project for its scheme through Jira's project administration API (`/rest/projectconfig/1/workflowscheme/{key}`, shown only for projects the account administers; projects a read scheme lists as sharing it are not asked again), then read each workflow once (`/rest/projectconfig/1/workflow`); the page polls `GET /JiraCatalog/Progress` meanwhile, and they are never part of the first sync. The view dialog opens each workflow as a From × To matrix (owner decision 2026-12-11: real workflows have too many steps for a readable drawing; a row is the status a step leaves, a column the status it reaches, the step names sit in the cell, the row heads stay in view while it scrolls sideways). A Matrix / Diagram / Table switch holds while the page stays open. The diagram goes through `ToolboxCharts` (ECharts graph, loaded only when a diagram is shown; top to bottom by distance from the first status, since Jira's diagram positions are not readable without Jira admin rights) with zoom buttons and Save as PNG (`ToolboxCharts.toPng`). A picked status (status list, matrix row head or diagram node) marks its steps out and in, in every view. Features that handle issues by workflow use the shared lookups instead of reading the catalog themselves: `IJiraCatalogService.GetWorkflowsAsync` → `JiraWorkflowLookup` (`WorkflowFor(project, issueType)` with source mapped/default/unknown, `StatusesOf`, `StepsFrom`) on the server, `ToolboxJiraCatalog.workflowFor / statusesOf / stepsFrom / projectOf` in the browser (issue types and statuses by id or name). The catalog has no step ids: to move an issue, read `/rest/api/2/issue/{key}/transitions` at that moment and match the step name. `IJiraCatalogService` reads them from Jira only when the user presses Sync, plus one automatic first sync while there is none (`ToolboxJiraCatalog.ensure()`, once per browser session, never Versions); never sync on sign-in or page load. Storage: the `JiraCatalogs` table per user and Jira address (kind `settings` holds the user's choices) on the IIS site and the desktop; on the web copy the catalogs stay in `localStorage` (`toolbox.jiraCatalog.v1:<hash of the user id>`, not part of `toolkit.export`) and the waiting statuses and hours per day in the cookies `toolbox.jira.waiting` and `toolbox.jira.hoursPerDay`. Jira screens load `Views/Shared/_JiraCatalogScript.cshtml` (model: the Jira base URL) after `jira-common.js` and read `window.ToolboxJiraCatalog` (`items(state, kind)`, the `toolbox:jira-catalog` event) for their pickers. How issues are counted is `JiraRules` (from `IJiraCatalogService.GetRulesAsync`): the tone comes from Jira's status category (Cancelled and Rejected are done), a waiting status is never late (`isWaiting`, pause mark in the status cell), hours come from seconds and "1d" uses Jira's hours per day; Jira dates are converted to `App:TimeZone`. Use them instead of guessing from status names.
- Workflow screen (**Workflow** / "Quy trình", `/workflow.html`, `JiraWorkflowController`, `Views/JiraWorkflow/Index.cshtml`, `Content/js/jira-workflow.js`, `Content/css/jira-workflow.css`, G then R, all three run modes; plan and owner decisions 2026-12-11: confirm every write to Jira, default scope "my open issues", no status history tab): one tab per workflow of the Workflow catalog plus "All" and "Other" (projects with no known scheme). Each tab has its own JQL built in the browser from the catalog (the scheme's projects AND the issue types mapped to that workflow, or every type not mapped elsewhere for the scheme's default workflow) AND the chosen scope; **only the open tab reads its issues** (`POST /JiraWorkflow/Search`, the query in the body and `validateQuery: "warn"`, at most `JiraWorkService.MaxIssuesPerTab`), the other tabs are only counted (`POST /JiraWorkflow/Count`, `maxResults=0`), and a tab read once stays in memory until Refresh or a change of scope. An issue's description and comments come from `GET /JiraWorkflow/Issue` (`renderedFields`) and are always cleaned with DOMPurify, with Jira-relative links pointed at Jira. Scope and the pinned tab stay in `localStorage` (`toolbox.jiraWorkflow.prefs.v1:<hash of the user id>`, not part of `toolkit.export`). The searches are POSTs that change nothing, so they carry `[AllowWhenUnlicensed]`. `FakeJiraClient.Work.cs` has sample issues for the six sample workflows and a small JQL reader for these queries. Status changes (`JiraTransitionService`): the page offers the workflow's direct steps and, through a shortest path in the catalog, statuses up to 4 steps away (issues of an unknown workflow get only the steps Jira offers now, `GET /JiraWorkflow/Transitions`), from the detail, a right-click menu (Shift+F10 / ContextMenu key) or several ticked issues of one status and workflow. Every change asks first in `#wf-move-modal` (issues old → new, each status of a longer path), which runs `POST /JiraWorkflow/Check` (still in the status the page saw, first step offered now, Resolution needed; writes nothing, `[AllowWhenUnlicensed]`) before `POST /JiraWorkflow/Transition` (no `[AllowWhenUnlicensed]`: an ended desktop license refuses it). The server matches each step, when it is taken, against `/rest/api/2/issue/{key}/transitions?expand=transitions.fields` by target status (and name), sends the Resolution only to steps whose screen has it, stops an issue at the first step that fails (Jira's own message is shown), writes one activity entry per moved issue (`ActivityLog.JiraTransition`) and answers with the rows as Jira has them now.
- Due-date changes on the Jira Worklist tabs stay in the browser until the user writes them to Jira. A tab reports its count with `window.ToolboxJiraUnsaved.set(source, n)` and registers `{ changes, applyResults, discard }` with `register(source, …)`; the floating bar in `Content/js/jira-worklist-tabs.js` then offers "Write to Jira", shows the confirmation dialog listing every issue (old → new due date), posts to `POST /Jira/UpdateDueDates`, and reports the result per issue. The server side is `IJiraDueDateService` (validation, one activity log entry per issue written). Reuse this flow for any new screen that writes due dates; `ToolboxJiraUnsaved.save()` opens the same dialog from a page button. Day loads count `ToolboxJira.loadHours(row)` (logged hours when done, remaining estimate when open) on every Jira screen.

- Keyboard shortcuts: `Content/js/shortcuts.js` (`Toolbox.keys`) is the only shortcut listener. Page scripts register with `Toolbox.keys.add({ keys, label, run, when, button, inInputs, inModal })` and use `Toolbox.keys.label(name)` for the shared words; do not add a `document` keydown listener for shortcuts. Registered shortcuts show in the `?` help dialog and in the page line (`<p class="tbx-shortcuts" data-shortcuts-line>`), and `button:` puts the key hint on that button. Reserved app-wide: Ctrl/⌘+K (palette), `?` (help), G then a letter (go to a page); list pages use `/` (search) and `N` (new) from `list-page.js`.
- Command palette (`Views/Shared/_CommandPalette.cshtml`, `Content/js/command-palette.js`): pages come from `AppNavigation`, commands are listed in the partial. A page adds its own commands while it is open with `Toolbox.palette.add({ id, label, icon, keywords, run })` (not kept among the recent picks); `Toolbox.palette.open()` opens it. A list page opens its create form on `?new=1`; the to-do list highlights `?focus=<id>` and the prompt page opens `?open=<id>`. Searching the user's own data goes through `IQuickSearchService` (`GET /Search/Mine`, filtered by `UserId`); a new kind of user data that people look for is added there.
- Static files: link every local script and stylesheet with `asp-append-version="true"`; versioned URLs are cached for a year, unversioned files under `/vendor` and `/lib` for seven days (`Infrastructure/Web/StaticAssetDelivery.cs`). Only CSS, JS and SVG are compressed; do not add HTML or JSON responses to the compressed types. `Content/lib` keeps only the files the pages load plus their LICENSE files.

## Preferred Controls

- This is the current preferred control set for ToolboxWeb. Extend this list later if the control strategy changes.
- `Native Bootstrap Text Input` - `Bootstrap + HTML`
- `Native Textarea` - `Bootstrap + HTML`
- `Kendo AutoComplete` - `Kendo UI Core`
- `Native Checkbox` - `Bootstrap + HTML`
- `Kendo ComboBox` - `Kendo UI Core`
- `Kendo MultiSelect` - `Kendo UI Core`
- `Kendo DatePicker` - `Kendo UI Core`
- `Kendo NumericTextBox` - `Kendo UI Core`
- `Tabulator Grid Demo` - `Tabulator`
- `Chart` - `Apache ECharts` through `Content/js/charts.js`
- `Popup` - `Bootstrap Modal`
- `Bootstrap Tabs` - `Bootstrap`
- `Bootstrap Alerts` - `Bootstrap`
- `Accent color` - `Native color input` with `Bootstrap + HTML` wrapper
- Treat this as the main control set for new work. Do not assume bundle-missing widgets are part of the preferred set.

## Grid Convention Rules

- Center all header labels.
- Left-align text columns in the body.
- Right-align decimal or money columns in the body.
- Center-align the remaining body columns.
- Preserve these conventions in Tabulator demos and in any new table or grid-like UI unless the screen has an explicit exception.

## UI Standard

- Review findings and the agreed roadmap live in `docs/UI_UX_REVIEW.md` (section 10 is the official order of work). Follow that order unless the owner says otherwise.
- Design direction: inspired by Linear's principles, not a copy of it.
  - Neutral surfaces with one accent color; color is reserved for status, priority, and feedback.
  - Dense lists, roomy forms.
  - Calm empty states and subtle motion.
  - Keyboard-friendly.
  - Concrete values were approved on 2026-10-21 and are listed under "Design Tokens" below. The reasons are in `docs/DESIGN_DECISIONS.md`.
- Personal overview: `Views/Dashboard/Index.cshtml` (`DashboardService`, `Content/css/dashboard.css`, `Content/js/dashboard.js`). Quick forms on it post to `DashboardController` and return to the overview; panels carry `data-dash-panel` so the visitor can hide them; "See all" activity is `/activity.html` (`ActivityController`, `IActivityLogService.GetPageAsync`).
- Reference screen: `Views/Notes/Index.cshtml` (toolbar + search + primary action + empty state + modal confirm). New or reworked list screens follow its structure. The reusable form of that structure is the list page template in `docs/LIST_PAGE_TEMPLATE.md` (`_ListToolbar`, `_FilterChips`, `.tbx-list` rows, `_EmptyState`, a `data-list-modal` form, `Content/js/list-page.js`); the to-do list is its first user.
- Rules that apply now:
  - **Colors:** do not add new hex, rgb, or hsl color literals in CSS or inline styles. Reuse the CSS variables in `:root`. If a needed color does not exist, add one variable to `:root` (light and dark) instead of a literal.
  - **One primary button style** across the app. Destructive actions use the danger style.
  - **One page title per screen,** rendered by the layout topbar. Do not repeat it as an `<h1>` inside the content.
  - **Forms:** every input, select, and textarea has a visible `<label>`. Placeholders are examples only, never the label. Reserve space for validation messages so the layout does not jump.
  - **Confirmation:** every delete, and every write to an external system (Jira, SQL Server), asks for confirmation in a Bootstrap modal that names the item. Buttons must not say "Save" when nothing is persisted; say "Apply" and show an unsaved-changes state instead.
  - **States:** every list or data area has an empty state (icon + one sentence + primary action when relevant), a loading state, and an error state.
  - **Readability:** text never sits directly on the decorative background; it sits on a surface. Minimum font size is 12px. Body text contrast is at least 4.5:1 in light and dark themes.
  - **Navigation:** the current page is marked in the sidebar with an active class and `aria-current="page"`.
  - **Language:** user-facing text comes from localization keys in both `vi-VN.json` and `en-US.json`. Do not mix Vietnamese and English inside one label. Keep developer jargon (source, bundle, input file, grid) out of user-facing text.
  - **Numbers and dates** follow the current UI culture (`17,5` in `vi-VN`). Use one date format per culture across the app: `DisplayFormatExtensions` (`ToDisplayDate`, `ToDisplayAppDateTime`, `ToDisplayNumber`, `ToDisplayHours`) on the server and `Toolbox.format` (`Content/js/format.js`) in the browser. "Today" and stored UTC times go through `AppClock` (`App:TimeZone`), never `DateTime.Today`/`DateTime.Now` for anything the user sees.
  - **Terms:** Jira and DB vocabulary follows `docs/GLOSSARY.md` (which Jira words stay as they are, which are translated).
  - **Third-party widgets:** Kendo and Tabulator widgets must look like native app controls. Style them through `Content/css/vendor-sync.css` using the shared variables, not per page.
  - **Responsive:** every changed screen works at 1440px and 390px wide, with no horizontal page scroll, in light and dark themes.

## Design Tokens

Approved by the owner on 2026-10-21 (`docs/DESIGN_DECISIONS.md`). They live in `Content/css/tokens.css`, the only stylesheet that declares raw color values for the app. How to use them:

- Read the variables (`var(--accent)`, `var(--space-3)`, …). Older page variables (`--ui-*`, `--jira-*`, `--nv-*`, `--sc-*`) are aliases onto them; do not add new aliases.
- Note format colours are tokens too: `--format-text`, `--format-js`, `--format-css`, `--format-json`, `--format-xml`, `--format-link`, `--format-server`, `--format-checklist`, `--format-mixed`, plus `--state-review` and `--state-high` for checklist rows (light and dark values in `tokens.css`).
- `--preview-canvas` (white in both themes): the code playground's result frame, like a real browser page.
- Code colours for highlighted code (text compare, code playground editor): `--syntax-keyword`, `--syntax-string`, `--syntax-comment`, `--syntax-number`, `--syntax-type`, `--syntax-attr`, `--syntax-title` (light and dark).
- Derived tokens in the same file: `--accent-tint`, `--success-tint`, `--warning-tint`, `--danger-tint`, `--line-strong`, `--hover`, `--focus-ring`, `--shadow`, `--shadow-popup`, `--on-danger`.
- Shared building blocks are in `Content/css/components.css` (`.tbx-panel`, `.tbx-toolbar`, `.tbx-list`/`.tbx-row`, `.tbx-pill`, `.tbx-chip`, `.tbx-field`, `.tbx-steps`/`.tbx-step` for 1-2-3 flows, `.tbx-sidepanel`, `.tbx-empty`, `.tbx-error-state`, `.tbx-skeleton`). Empty states use `Views/Shared/_EmptyState.cshtml` with `EmptyStateViewModel`.
- Icons: `<tbx-icon name="search" />` (add `label="…"` when the icon stands alone). Markup built in the browser uses `Toolbox.icon(name, size)` from `site.js`. The sprite only holds the names in `tools/lucide/icons.txt`; to add one, add the name and rebuild with `tools/lucide/build-sprite.py`.

- **Accent** (owner's choice). Use each token only for its listed purpose; the brand shades are too light for text in light mode.

  | Token | Light | Dark | Use |
  |---|---|---|---|
  | `--accent-brand` | `#4B87BB` | `#8ED3F2` | decoration only: charts, progress bars, logo, accent borders |
  | `--accent` | `#417BAD` | `#8ED3F2` | primary buttons, links, focus outline |
  | `--accent-strong` | `#3A6E9B` | `#9FDAF4` | text on accent tints (status pills, active nav, selected chips); primary button hover |
  | `--on-accent` | `#FFFFFF` | `#0E1014` | text on accent-filled buttons |

- **Neutrals and status:**

  | Token | Light | Dark |
  |---|---|---|
  | `--bg` | `#F7F8FA` | `#0E1014` |
  | `--surface` | `#FFFFFF` | `#15181E` |
  | `--surface-2` | `#F2F4F7` | `#1C2028` |
  | `--line` | `#E3E6EB` | `#2A2F39` |
  | `--text` | `#16181D` | `#E8EAEE` |
  | `--muted` | `#5B6270` | `#A2A9B6` |
  | `--success` | `#15803D` | `#4ADE80` |
  | `--warning` | `#B45309` | `#FBBF24` |
  | `--danger` | `#C62828` | `#F87171` |

  Status tints are the status color mixed 12–14% into the surface with `color-mix()`, never a new literal.
- **Type:** Inter, self-hosted from `@fontsource/inter` (SIL OFL 1.1), weights 400/500/600 (700 for the logo only).
  - Sizes in rem: `--text-xs` 12px, `--text-sm` 13px, `--text-md` 14px, `--text-lg` 16px, `--text-xl` 20px, `--text-2xl` 24px.
  - Nothing smaller than 12px.
- **Spacing:** `--space-1…6` = 4/8/12/16/24/32px.
- **Radius:** 4px (pills), 6px (buttons, inputs), 8px (panels), 999px (chips).
- **Sizes:** list row 36px by default (44px in comfortable density), form input 38px, button 34px, header 48px, sidebar 232px.
- **Breakpoints:** 600 / 900 / 1200px.
- **Icons:** Lucide (ISC), only the icons actually used, as an SVG sprite under `Content/vendor/lucide/`. Kendo font icons only inside Kendo widgets.
- **Controls:** Bootstrap, Tabulator, and Kendo UI Core limited to DatePicker, ComboBox, MultiSelect, AutoComplete, NumericTextBox, Notification. Charts use ECharts (first used on the Jira Dashboard). Excel export uses SheetJS, loaded on demand. FullCalendar and Quill are wired only when a screen needs them.
- **App shell:**
  - Sidebar groups JIRA / CÁ NHÂN / CÔNG CỤ / DEV (CÔNG CỤ, "Tools", was "CÔNG CỤ DB" until 2026-11-19). DEV shows only in Development or for an authorized role.
  - 48px header with breadcrumb and page actions. Theme, language and sign-out live in the avatar menu.
  - Pages before sign-in (sign-in, register): no sidebar; the header shows the brand, clock, weather, language and theme; the animated weather background is always on (owner decision 2026-10-21, `DESIGN_DECISIONS.md` 2.H).
  - Inside the app: the header also shows the clock and weather (`_EnvironmentSummary`); the animated background is an opt-in setting on the account page, off by default. The browser asks for location once, for the weather.
  - The avatar menu trigger shows the profile photo plus the user's initials; without a photo, the initials sit in the circle.
  - First visit follows the OS light/dark preference; after that the user's choice is remembered.
- **Time and formats:** one `App:TimeZone` setting (default `Asia/Ho_Chi_Minh`), used by the server and the client clock. Formats follow the UI culture (`vi-VN`: `dd/MM/yyyy`, `HH:mm`, `17,5`).

## Prompt And Documentation Sync

- Built-in prompt templates exist in three places that must stay in sync:
  - `docs/FEATURE_PROMPTS.md` and `docs/MAINTENANCE_PROMPTS.md` (source of truth, English);
  - `SeedPrompt.*` keys in `Localization/en-US.json`;
  - `SeedPrompt.*` keys in `Localization/vi-VN.json`.
- When changing one, update the others in the same change.
- Prompt variables use the `{{variable_name}}` form, in English snake_case in every language. List the same names in `InputVariables`.
- A seeded prompt's `Content` must be self-contained: include the stack context and the expected output format. The copy button copies only `Content`.
- On the prompt page, copying counts one use (`MarkUsed`, called in the background), and "Fill in and copy" asks for each `{{variable}}` in `Content`, using the `{{name}}: description` lines of `InputVariables` as hints. The page flags a prompt whose two lists differ. Export/import uses the JSON format `toolboxweb.prompts`.
- The seeded prompts are listed in `SeedData.PromptSeeds`. Every prompt starts with the shared context block in `docs/FEATURE_PROMPTS.md`; when a convention in this file changes (design tokens, shared helpers, navigation, shortcuts, verification), update that block and the checks inside the prompts in the same change, so a new or reworked screen built from a prompt still matches the agreed design. The `NewScreen` prompt is the checklist for a new screen.
- `Data/SeedData.cs` only inserts a seeded prompt when the user has no prompt in that category. Changing seed text therefore does not update existing users. They get it with "Restore built-in prompts" on the prompt page (`IPromptTemplateService.RestoreSeedsAsync`: adds the missing ones; replaces changed ones only when ticked, matched by name, keeping the pin and use count). Mention this in the change summary.

## Components Hub Appendix

- Files: `src/ToolboxWeb.Web/Views/Components/Index.cshtml`, `_Foundations.cshtml`, `_Catalog.cshtml`; styles in `Content/css/component-hub.css`, catalog filter in `Content/js/component-hub.js`.
- The hub is the style guide for developers. It, `DemoKendo` and `TabulatorDemo` carry `[DevToolsOnly]`: open in Development or to the `Developer` role, 404 elsewhere. The sidebar DEV group uses the same check (`Infrastructure/Security/DevToolsAccess.cs`).
- `ViewModels/ComponentCatalog.cs` is the single source for component status and license. The catalog tab and every demo card pill (`<tbx-component-status key="…" />`) read it. When you add a demo or change a component's status, update the catalog, not the markup. Statuses: Usable (preferred control set), Available (shipped but not adopted), CommercialDependency, NotInKendoCore.
- The `Component` page is grouped by component family, not by library.
- The Kendo Demo and Tabulator Demo pages reuse the hub layout (`component-hub.css` plus `Content/css/dev-demo.css`); their scripts are `Content/js/kendo-demo.js` and `Content/js/tabulator-demo.js`. Every demo card starts with `Views/Shared/_DemoCardHead.cshtml` (`(key, title, description)`), which reads the status pill and note from `ComponentCatalog`.
- Add live demos only to the matching family tab. Do not place a demo in a nearby tab just because it reuses the same library.
- Family mapping:
  - `Foundations` (default tab): tokens, type, buttons, form field, pills, chips, list rows, empty/error/loading states, confirm, side panel, icons.
  - `Text Input`: text input, textarea, textbox-like inputs, autocomplete, combo box.
  - `Selection`: checkbox, select, dropdown list, multiselect, listbox, pick-list selection.
  - `Date, Time, Numeric`: date/time pickers, numeric input, slider, masked numeric/date-like input.
  - `Grid & Data List`: Tabulator grid, Kendo DataSource/ListView/Pager, list-data demos.
  - `Feedback & Popup`: alert, notification, validator, modal/window, tooltip, popup CRUD flows.
  - `Navigation & Layout`: menu, panelbar, splitter, layout and navigation demos.
  - `Catalog`: inventory, license and status only, not live demos.
- The Bootstrap CRUD popup demo belongs under `Feedback & Popup`.
- Its data target is the Tabulator demo inside `Grid & Data List`.
- Keep visible trigger IDs unique so JavaScript does not bind to hidden or duplicate nodes.

## Verification Checklist

- Backend change: run `dotnet build`.
- Schema change: run `dotnet build` and review the migration impact.
- Build verification artifacts must go to a temp path outside the repo, or the repo must ignore them first. Do not leave ad hoc verification output directories inside the working tree.
- Route or UI change: check canonical route behavior, localization impact, and asset loading.
- Kendo, Tabulator, or Components changes:
  - verify the widget really exists in the local bundle before marking it usable. A widget that is in the bundle but missing at runtime usually means the bundle stopped loading early; check the browser console first,
  - keep runtime behavior aligned with any "usable now" or bundle status labels,
  - confirm the demo sits in the correct component family tab,
  - confirm JavaScript bindings are not targeting duplicate IDs.
- Identity or profile changes:
  - confirm only one manage navigation shell renders,
  - confirm tab switches inside `Account/Manage` do not fall back to a different embedded layout,
  - confirm schema-backed fields used by account pages exist in the actual runtime SQLite file.
- UI change: run the UI check in `tests/ui/` (see `tests/ui/README.md`) against a locally running app, and compare the screenshots with the previous baseline.
- New page: it is in `AppNavigation` (sidebar, palette, G letter), in `tests/ui/pages.spec.js`, and its shortcuts appear in the `?` help.
- Jira screens cannot be checked without a Jira account. In Development, start the app with `Jira__UseFakeData=true` and sign in on the Jira tab with any URL, username, and password to get sample data. The owner still does the final check against the real Jira.
- License-affecting change: `THIRD-PARTY-NOTICES.md` is updated in the same change.

## Definition Of Done

A change is done only when all of these hold:

- `dotnet build` succeeds with no new warnings.
- For UI changes, the `tests/ui/` check reports no browser console errors and no horizontal overflow on the pages touched. New screenshots were reviewed against the baseline at 1440px and 390px, light and dark.
- The UI Standard rules above hold for every screen touched.
- Both `vi-VN.json` and `en-US.json` contain any new keys.
- `THIRD-PARTY-NOTICES.md` is current if a dependency changed.
- The change summary lists anything not verified. For example: "Jira screens checked with fake data only", or "existing users keep old seeded prompts".
