# Toolkit

Toolkit (source repository: ToolboxWeb) is a personal productivity web app built with ASP.NET Core MVC, SQLite, ASP.NET Identity, and a compact dashboard-first interface. The code keeps the ToolboxWeb names; the brand assets are in `docs/brand/`, and the planned web/desktop/license-server model is in `docs/DEPLOYMENT_MODEL.md`.

## Current Stack

- ASP.NET Core MVC on .NET 10 (LTS). Building needs .NET SDK 10 or later.
- SQLite with Entity Framework Core migrations.
- ASP.NET Core Identity for user accounts.
- Razor Views with static assets served from `Content/` instead of the default `wwwroot/`.

## Run

```powershell
dotnet restore
dotnet build
dotnet run --project src\ToolboxWeb.Web\ToolboxWeb.Web.csproj
```

Open the URL printed by `dotnet run`. Register a user, then the app opens the dashboard.

Desktop mode (one person's computer, data in `%LOCALAPPDATA%\Toolkit`, no sign-in, http://localhost:5180; see `docs/DEPLOYMENT_MODEL.md`):

```powershell
dotnet run --project src\ToolboxWeb.Web\ToolboxWeb.Web.csproj -- --desktop
```

A desktop with `License:PublicKey` set in `appsettings.Desktop.json` asks for a license from the license server first (see `docs/LICENSE_SERVER.md`); in Development without a key it checks nothing.

Files & folders (`/files.html`) while debugging:

- Visual Studio profile **Desktop (debug)** (`--desktop`, http://localhost:5199): the screen is always on for the device owner, with the Windows folder dialog, Recycle Bin and Explorer. Data lives in `artifacts\desktop-debug` (ignored by git), apart from the installed Toolkit and the `app.db` of the other profiles, so both can run at once. The AI work screen exists only here, not in the Server profiles below.
- Profiles `http`, `https`, `IIS Express` (Server mode): the screen shows only for local accounts listed in `Files:AllowedUsers` and Jira accounts listed in `Files:AllowedJiraUsers` (the Jira address typed on the sign-in page plus the Jira user name; both must match), on folders under `Files:AllowedFolders` (all empty in `appsettings.Development.json`, so the page answers 404). Put your values in User Secrets (right-click the project > Manage User Secrets) rather than in the repository:

```json
{
  "Files": {
    "AllowedUsers": [ "you@example.com" ],
    "AllowedJiraUsers": [ { "BaseUrl": "https://jira.example.com", "Username": "your.jira.name" } ],
    "AllowedFolders": [ "D:\\Docs" ]
  }
}
```

Web mode (the browser and phone site: Jira sign-in only, no database; see `docs/DEPLOYMENT_MODEL.md`):

```powershell
$env:App__Mode = "Web"
dotnet run --project src\ToolboxWeb.Web\ToolboxWeb.Web.csproj
```

License server (the owner's admin app on the main server: activation requests, licenses, devices, releases; see `docs/LICENSE_SERVER.md`). Runs on http://localhost:5190; on first start it writes a one-time setup code to `src/ToolkitLicense.Web/App_Data/setup-code.txt`:

```powershell
dotnet run --project src\ToolkitLicense.Web\ToolkitLicense.Web.csproj
```

Running everything on one Windows machine for a LAN (license server, web site, desktop installs, phones), step by step: `docs/LAN_SETUP.md`.

Backups, and syncing a desktop with an account of the IIS site: `docs/BACKUP_SYNC.md`. Putting the whole site back from a backup: `tools/backup/restore-server.ps1`.

Desktop installer and updates (Velopack): `tools/release/publish-desktop.ps1` builds `ToolkitApp-win-Setup.exe` and the update packages, which are uploaded to the license server. Steps, signing and free HTTPS are in `docs/RELEASE.md`.

## Source Layout

The solution has two web apps: `src/ToolboxWeb.Web` (Toolkit itself, described below) and `src/ToolkitLicense.Web` (the license server, which links the design files and a few source files of `ToolboxWeb.Web` instead of copying them).


- `Controllers/`: request handling and redirects.
- `Domain/`: database entities.
- `Data/`: EF Core DbContext, migrations, seed data.
- `Services/`: business logic and user-scoped operations.
- `Infrastructure/`: technical integrations such as Excel export.
- `Enums/`, `Constants/`, `Extensions/`, `Helpers/`, `Shared/`: common code by responsibility.
- `ViewModels/`: form and page models.
- `Views/`: Razor UI.
- `Content/`: CSS, JavaScript, images, and frontend libraries.
- `docs/`: architecture and prompt guidance for maintainers. `docs/UI_UX_REVIEW.md` holds the UI/UX review and the agreed roadmap.
- `tests/ui/`: Playwright UI check (console errors, overflow, labels, small text, screenshots). See `tests/ui/README.md`.
- `tests/ToolboxWeb.Tests/`: C# tests (xUnit) of the AI parts, statistics, backups and syncing, run with `dotnet test tests/ToolboxWeb.Tests/ToolboxWeb.Tests.csproj`.
- `tests/js/`: tests of the pure JavaScript rules, run with `node --test tests/js/<name>.test.js` (Node only, no packages).

## Third-party licenses

See `THIRD-PARTY-NOTICES.md`, and the license policy in `AGENTS.md`. Commercial or trial-licensed packages, such as `@progress/kendo-drawing` or Aspose, are not allowed.
