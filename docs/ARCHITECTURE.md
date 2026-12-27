# ToolboxWeb Architecture

## Overview

ToolboxWeb is an ASP.NET Core MVC app for personal productivity tools. It uses server-rendered Razor pages, SQLite persistence, Identity accounts, and small client-side JavaScript for UI preferences and timer behavior.

## Request Flow

```text
Browser
Controller
Service
ApplicationDbContext
SQLite
```

Controllers stay thin. Services own business rules, user isolation, and activity logging. Domain entities describe persisted concepts and do not know about UI details.

## Layers

- `Controllers/`: receive GET/POST requests, validate model state, call services, return views.
- `ViewModels/`: shape form input and page data for Razor views.
- `Services/`: execute module behavior, filter by current user, write activity history.
- `Domain/`: contains `ApplicationUser`, `Note`, `ChecklistItem`, `FocusSession`, `QuickLink`, `PromptTemplate`, `ActivityLog`.
- `Data/`: contains `ApplicationDbContext`, seed data, and design-time DbContext factory.
- `Migrations/`: contains EF Core migration history for SQLite schema changes.
- `Infrastructure/Excel/`: contains the shared Excel export abstraction. The current implementation emits CSV-compatible bytes. Despite the class name `AsposeExcelReportService`, it has no Aspose dependency; Aspose is commercial and must not be added (see the license policy in `AGENTS.md`). A real `.xlsx` writer, if needed, must use an allowed license.
- `Content/`: configured as web root in `Program.cs` with `WebRootPath = "Content"`.

## Storage Rules

- SQLite stores user accounts, notes, checklist items, focus sessions, quick links, prompt templates, and activity history.
- `localStorage` stores UI-only preferences, for example `toolbox.theme`, `toolbox.sidebar`, `toolbox.nav.closed` (folded menu groups), `toolbox.density` (roomy rows) and `toolbox.split.<screen>` (width of a list).
- Every user-owned entity has `UserId`. Services must always filter by `UserId`.
- A desktop can be kept in step with an account of the IIS site. Rows people make carry `SyncId` and `ChangedAtUtc` (`Domain/ISyncItem.cs`) for that; `Services/Sync/` does the work.
- Where the files live depends on `App:Mode` (`Infrastructure/Hosting/AppMode.cs`). Server: the `Storage:*` paths of the site (outside the published folder in Production). Desktop: `%LOCALAPPDATA%\Toolkit` (`app.db`, `uploads/`, `keys/`, `logs/`, `backups/`, `device.json`), so updating the app folder never touches the data.
- Before new migrations run, `Infrastructure/Storage/DatabaseBackup.cs` copies the database to `backups/` (the five newest are kept); a failed copy stops the start-up. The same folder holds each person's own backups (`users/<user id>/`) and, on the IIS site, daily zips of everything (`system/`): `docs/BACKUP_SYNC.md`.

## Adding A New Tool

1. Add a domain entity if the tool needs persistence.
2. Add a ViewModel for forms/pages.
3. Add a service interface and implementation.
4. Register the service in `Extensions/ServiceCollectionExtensions.cs`.
5. Add a controller and Razor views.
6. Add activity logging for important create/update/delete/use actions.
7. Add or update EF migration in `Migrations/`.
