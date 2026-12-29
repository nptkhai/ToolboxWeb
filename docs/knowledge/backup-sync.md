---
title: "Backup and sync"
read_when: "changing backup, sync, the data file, or adding a kind of data that people keep"
paths:
  - "src/ToolboxWeb.Web/Services/Sync/**"
  - "src/ToolboxWeb.Web/Services/Backup/**"
  - "src/ToolboxWeb.Web/Infrastructure/Sync/**"
  - "src/ToolboxWeb.Web/Services/DataTransferService.cs"
  - "src/ToolboxWeb.Web/Domain/ISyncItem.cs"
  - "src/ToolboxWeb.Web/Domain/Sync*.cs"
  - "src/ToolboxWeb.Web/Controllers/BackupSyncController.cs"
  - "src/ToolboxWeb.Web/Controllers/SyncApiController.cs"
  - "src/ToolboxWeb.Web/Views/BackupSync/**"
  - "src/ToolboxWeb.Web/Content/js/backup-sync.js"
  - "src/ToolboxWeb.Web/Content/js/sync-notice.js"
  - "src/ToolboxWeb.Web/Content/css/backup-sync.css"
---

# Backup and sync

## Linking two copies

- Backup and sync (`/backup-sync.html`, `BackupSyncController`, `docs/BACKUP_SYNC.md`, owner decision 2026-12-25; Server and Desktop, never Web): a desktop links to an account of the IIS site with a code made there and keeps both in step, both ways.
- The desktop always calls the site (`/api/sync`, `SyncApiController`, token sign-in `SyncDeviceAuthentication`, https or the same computer only); "Send to this computer" on the site leaves a `SyncRequest` the desktop picks up within a minute.

## Records

- `Services/Sync/SyncRecordStore` is the one place that reads and writes each kind of user data for syncing, backups and the data file: a new kind of data that people keep is added there (steps at the end of `docs/BACKUP_SYNC.md`).
- Rows people make carry `ISyncItem`: `SyncId` names the item in every copy, `ChangedAtUtc` is stamped by `ApplicationDbContext` on save, so change such rows through tracked entities, not `ExecuteUpdate`.
- Changing what `SyncItem` holds, or how it is written, changes the hashes: raise `SyncProtocol.Version`.

## What travels, what is kept

- Note passwords travel only over a private connection and are encrypted again with the receiver's keys; API keys, folders and the AI switch never travel.
- Nothing is lost silently: a first sync, one after a restore and one that deletes many items are shown first, a losing version goes to `SyncConflicts`, and a backup is made before.
- An edit form of a synced item sends `FormVersion` back, so saving over a newer version keeps that one too (notes and prompts do).

## Backup of the whole site

- `SystemBackupService` (section `Backup`) zips the whole site's data next to the database; it holds everybody's data and the encryption keys, so never list or serve it on a page.

## Checks

- `Services/Sync`, `Services/Backup`, `Infrastructure/Sync`, `DataTransferService` or an entity with `ISyncItem` change: `dotnet test tests/ToolboxWeb.Tests/ToolboxWeb.Tests.csproj --filter "FullyQualifiedName~Sync|FullyQualifiedName~Backup"` passes; a change of the page or the API is also tried with a server and a desktop copy running side by side on temporary data folders.
