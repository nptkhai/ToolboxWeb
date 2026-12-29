---
title: "Personal tools"
read_when: "changing the overview, notes, the to-do list, quick links, the focus timer or the activity page"
paths:
  - "src/ToolboxWeb.Web/Views/Dashboard/**"
  - "src/ToolboxWeb.Web/Views/Activity/**"
  - "src/ToolboxWeb.Web/Views/Notes/**"
  - "src/ToolboxWeb.Web/Views/Checklist/**"
  - "src/ToolboxWeb.Web/Views/QuickLinks/**"
  - "src/ToolboxWeb.Web/Views/FocusTimer/**"
  - "src/ToolboxWeb.Web/Services/DashboardService.cs"
  - "src/ToolboxWeb.Web/Services/Note*.cs"
  - "src/ToolboxWeb.Web/Services/ChecklistService.cs"
  - "src/ToolboxWeb.Web/Services/QuickLinkService.cs"
  - "src/ToolboxWeb.Web/Services/FocusSessionService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Bookmarks/**"
  - "src/ToolboxWeb.Web/Content/js/dashboard.js"
  - "src/ToolboxWeb.Web/Content/js/notes.js"
  - "src/ToolboxWeb.Web/Content/js/checklist.js"
  - "src/ToolboxWeb.Web/Content/js/quick-links.js"
  - "src/ToolboxWeb.Web/Content/js/focus-*.js"
  - "src/ToolboxWeb.Web/Content/css/dashboard.css"
---

# Personal tools

Also read: [ui](ui.md).

## Overview and activity

- Personal overview: `Views/Dashboard/Index.cshtml` (`DashboardService`, `Content/css/dashboard.css`, `Content/js/dashboard.js`).
- Quick forms on it post to `DashboardController` and return to the overview; panels carry `data-dash-panel` so the visitor can hide them; "See all" activity is `/activity.html` (`ActivityController`, `IActivityLogService.GetPageAsync`).

## To-do list

- Deleting a to-do is soft: `ChecklistItem.DeletedAt` is set so "Undo" can restore it, and `ChecklistService` purges it after a day.
- Every to-do query goes through `ChecklistService` and skips rows with `DeletedAt`.

## Quick links

- Quick links: addresses go through `QuickLinkUrl` (adds `https://` when missing, accepts http, https, ftp and file, compares without scheme, `www.` and a trailing slash).
- Browser bookmark files are read and written by `Infrastructure/Bookmarks/BookmarkHtml`.
- Opening a link from the page counts it (`MarkOpened`).

## Focus timer

- Focus timer: the countdown is `Content/js/focus-clock.js` (`window.ToolboxFocus`), loaded on every signed-in page, with its state in the browser (`toolbox.focus.v1`, settings `toolbox.focus.settings.v1`).
- It shows the header chip, saves a finished focus session itself (`FocusTimer/Complete` with the real start and end, `StartedAtMs`/`EndedAtMs`, deduplicated by start time) and moves to a short or long break.
- A session that cannot be saved waits in `toolbox.focus.unsaved.v1` and is sent again every 30 seconds and when the browser comes back online.
- The end chime plays for about seven seconds and stops on any click or key.
- The timer page (`focus-timer.js`) only drives it; do not add a second countdown.
