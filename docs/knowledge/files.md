---
title: "Files & folders"
read_when: "changing the Files & folders screen or how files are read, written or watched"
paths:
  - "src/ToolboxWeb.Web/Views/Files/**"
  - "src/ToolboxWeb.Web/Controllers/FilesController.cs"
  - "src/ToolboxWeb.Web/Services/Files/**"
  - "src/ToolboxWeb.Web/Infrastructure/Files/**"
  - "src/ToolboxWeb.Web/Infrastructure/Hosting/FileAssociation.cs"
  - "src/ToolboxWeb.Web/Content/js/files/**"
  - "src/ToolboxWeb.Web/Content/css/files.css"
  - "src/ToolboxWeb.Web/Content/css/codemirror-toolkit.css"
---

# Files & folders

Also read: [ui](ui.md).

## The page

- Files & folders (`/files.html`, `FilesController`, `Views/Files/Index.cshtml`, group CÔNG CỤ, G then E): roots (`FileRoot`, per user, in the database, not part of `toolkit.export` because the paths belong to one machine) and their tree, files in tabs (Ctrl+P finds folders and files by name, folders listed first; a folder opens in the tree, a file in a tab; a middle click closes a tab; the press is cancelled so Windows browsers do not start auto-scrolling).
- Every copy button on the page goes through `NS.copyPlain` (`files.js`), which falls back to a hidden text box on plain http where `navigator.clipboard` is missing.

## Who may use it

- Who may use it is `Infrastructure/Files/FilesAccess.cs` with `[FilesAccessRequired]` (404 otherwise): the desktop owner always; on the IIS site only local accounts in `Files:AllowedUsers` and Jira accounts in `Files:AllowedJiraUsers` (`{ BaseUrl, Username }`; both the Jira address and the user name must match, because people type the address on the sign-in page), and only folders under `Files:AllowedFolders` (all empty by default, so nobody); never the web copy (`[NotInWebMode]`).

## Paths, reading and safety

- Pages send a root id and a relative path only; `FilePathGuard.Resolve` refuses `..`, absolute paths, `:` streams, device names and links that leave the root, and `FilesAccess.IsFolderAllowed` follows links (`FilePathGuard.RealPath`).
- Text is read and written by `TextFileCodec` (BOM, UTF-8/UTF-16/ANSI code page, line ending kept).
- `/Files/Raw` shows only images and PDF inline (with `nosniff` and a sandbox CSP); everything else is a download, so a stored HTML or SVG file never runs as a Toolkit page.
- Markdown is rendered with markdown-it and always cleaned with DOMPurify (`Content/js/files/files-markdown.js`); do not insert file content as HTML without it.

## Windows parts and copied paths

- Windows-only parts (folder and "Save as" dialogs through COM on an STA thread, Recycle Bin, Explorer, default program) are in `Infrastructure/Files/WindowsShell.cs`, behind `OperatingSystem.IsWindows()`; the dialogs and the Recycle Bin are desktop only, and elsewhere the page draws its own folder picker.
- "Open with the default program" (named after the usual program for Office files, "Open in Excel") and "Open the containing folder" work wherever `FilesAccess.CanOpenOnThisMachine` holds: the desktop, or the IIS / Visual Studio copy reached from a loopback address while it runs in a signed-in Windows session (never an application pool, never a visitor on another computer); a file type with no program in Windows answers `noProgram`, shown as a warning.
- Office and other unviewable files show an info card with those buttons, or a download plus a note saying why.
- Copied paths are always the full path on the machine that runs Toolkit (owner decision 2026-11-23; on the IIS site the program buttons stay hidden because the application pool has no screen, so people paste the path into Explorer); the "…" menu of a file also shows it in the tree and copies its path or its folder's path.

## Limits and remembered state

- Limits: 5 MB editable, 20 MB shown as text, 2,000 entries listed per folder.
- Open tabs, expanded folders, the tree width and whether the tree is hidden (wide screens; a drawer on phones) stay in `localStorage` (`toolbox.files.state.v1:<hash of the user id>`).
- A new kind of file view goes into `Content/js/files/files-viewers.js`.

## Editing

- Editing (`Content/js/files/files-editor.js`): one CodeMirror 5 editor (theme in `Content/css/codemirror-toolkit.css`, shared with the Code playground) with one `CodeMirror.Doc` per tab; `POST /Files/Save` sends the hash the file was read with and answers `conflict` (the page asks Reload / Overwrite / Compare), `deleted` or `encoding` (a legacy code page that cannot hold the text: the page offers UTF-8); the server writes to a temporary file next to the original and swaps it in (`File.Replace` on Windows).
- Unsaved text is kept as a draft in IndexedDB (`toolbox-files`) and offered back when the file is opened again; open files are checked every 5 s through `GET /Files/Info`.
- The autosave and side-preview choices and the editor's share of the split (the bar between editor and preview is dragged, moved with the arrow keys, or double-clicked for half and half) are in `toolbox.files.prefs.v1`.
- Saving is a data change, so an ended desktop license refuses it.

## Managing files

- Managing files (`Content/js/files/files-manage.js`): new file / folder, a menu per node (right click, Shift+F10 or "…"), F2 rename, Delete, duplicate as "name (copy)", copy path, drag and drop inside the tree (Ctrl/Alt copies; every move asks first) and from Explorer (`POST /Files/Upload`, asks before replacing).
- The root folder itself is never renamed, moved or deleted from Toolkit.
- Delete goes to the Windows Recycle Bin on a Windows desktop and to Toolkit's trash elsewhere (`Services/Files/FileTrashService.cs`: `Storage:FilesTrashPath`, default `files-trash` next to the database, then `<hash of the user id>/`, restore or delete for good, purged after `Files:TrashDays` by `FileTrashCleanupService`).

## Changes from outside

- Outside changes reach the tree through `GET /Files/Changes?since=<cursor>` every 3 s (`FileChangeFeed` over one `FileSystemWatcher` per root, `FileWatchService`); do not replace it with a held-open connection (it breaks `networkidle` checks and some IIS proxies).
- A change reloads only the folder it touched, quietly (`reloadFolder` in `files.js`): rows that stay keep their element, so the tree never blanks to "Loading" or loses folders open under it, focus or scroll, and an identical listing changes nothing; a root the watcher lost track of reloads its open folders the same way.
- The watcher ignores Windows' "folder changed" event (sent for every write inside a folder), which would otherwise reload the parent — the whole root for a top-level folder.
- Every create, rename, move, copy, delete and restore writes one activity entry.

## Extras

- Extras (`Content/js/files/files-extras.js`): search in content (Ctrl+Shift+F, `GET /Files/Search`, text files up to 2 MB, 300 lines or 6 s), recent and pinned files (`toolbox.files.lists.v1:<hash>`), table of contents, show hidden files and filter by kind, paste an image into Markdown (saved as `assets/image-<time>.png` next to the file), checks (JSON, YAML with js-yaml, Markdown links through `POST /Files/Missing`), export Markdown as standalone HTML (light tokens and the `.fx-md` rules copied in, like the Compare text report), and page commands in Ctrl+K through `Toolbox.palette.add({ id, label, icon, keywords, run })` (Ctrl+Shift+P opens the palette there).

## Opening .md files from Explorer

- On a Windows desktop the installer hooks (`FileAssociation`, `Velopack.VelopackApp.Build().WithMarkdownOpenWith().Run()`) add Toolkit to "Open with" for .md files in HKCU, never as the default; `--open-file <path>` reaches the running copy as `/files.html?open=<path>` (`Desktop:StartPath`), which asks before adding the file's folder as a root (`POST /Files/OpenPath`, desktop only).
