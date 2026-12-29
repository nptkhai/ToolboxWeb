---
title: "Jira: what every screen shares"
read_when: "any Jira screen or service, the Jira connection or sign-in, the log dialog, the status dialog"
paths:
  - "src/ToolboxWeb.Web/Services/Jira*.cs"
  - "src/ToolboxWeb.Web/Services/DesktopJiraService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/**"
  - "src/ToolboxWeb.Web/Infrastructure/Web/JiraDialogTexts.cs"
  - "src/ToolboxWeb.Web/Controllers/Jira*.cs"
  - "src/ToolboxWeb.Web/Controllers/SettingsController.cs"
  - "src/ToolboxWeb.Web/Views/Jira*/**"
  - "src/ToolboxWeb.Web/Views/Settings/**"
  - "src/ToolboxWeb.Web/Views/Shared/_JiraMoveDialog.cshtml"
  - "src/ToolboxWeb.Web/Content/js/jira-*.js"
  - "src/ToolboxWeb.Web/Content/css/jira-*.css"
---

# Jira: what every screen shares

Also read: [JIRA_API](../JIRA_API.md), [ui](ui.md).

## Screens, names and addresses

- Screens in the Jira group are named without the word "Jira" (owner decision 2026-11-19): **Statistics** (`/statistics.html`, `JiraController.DashboardPage`, `Views/Jira/Dashboard.cshtml`) and **Task management** (`/tasks.html`, `JiraTodayController`, `Views/JiraToday/Index.cshtml`: the dashboard of today, owner decision 2026-12-25; the first screen of a Jira account, `RouteNames.JiraHomeHtml`, used after signing in, by `/` and by the logo; it reads Jira only when the person presses Sync and keeps the answer in the browser).
- **Search** (`/search.html`, `JiraSearchController`, `Views/JiraSearch/Index.cshtml`) is a page of its own that is not in the sidebar: the palette, `G O` and the dashboard open it, and it asks Jira nothing until there is something to search.
- The group also has **Requests** (`/requests.html`), **Project tree** (`/project-tree.html`), **Schedule** (`/schedule.html`), **Workflow** (`/workflow.html`) and **Catalogs** (`/catalogs.html`).
- Code identifiers keep their Jira names.
- The old `/jira-dashboard(.html)` and `/jira-worklist(.html)` redirect permanently (`ToolboxRouteSlugs.LegacyPages`); keep those redirects.
- In the Ctrl+K palette an issue key (`ABC-123`) opens that issue on the Project tree, in Jira or on the Search page, for people with the Jira screens.
- The browser does not know where Jira is: `GET /JiraIssue/Open?key=` checks the key and sends the new tab to the address of the person's own session, never to one from the request.

## Connection on a desktop

- Jira on a desktop: the connection is saved once on the Settings page (`/settings.html`, `SettingsController`) in `device.json` (`DeviceFileStore`), with the password or personal access token encrypted by Data Protection and never sent back to a page.
- `IDesktopJiraService` keeps one session and reopens it from the saved connection; `IJiraAuthService.GetCurrentSessionAsync` returns it on a desktop, so Jira screens and services keep calling the same method in both modes.
- Use `IJiraAuthService.IsAvailableAsync` to decide whether Jira UI shows.
- Without a connection, Jira screens redirect to Settings with `TempDataKeys.InfoMessage`; never add a Jira sign-in form to the desktop.

## Sign-in on the site and the web copy

- Jira sign-in on the IIS site and the web copy has no time limit (owner decision 2026-12-11; `Services/JiraSessionStore.cs`, `AddSession` in `Program.cs`): it is kept in memory per browser session and ends only when the browser session ends (browser closed, cookies cleared), the same Jira account signs in elsewhere (one active sign-in per Jira address and user), the person signs out, or the app restarts (an IIS application pool's idle time-out, recycle, deployment).
- Do not add a fixed or idle expiry back.
- `Jira:SessionTimeoutHours` is only how often a desktop reopens its saved connection.

## Shared script (`jira-common.js`)

- Jira screens share `Content/js/jira-common.js` (`window.ToolboxJira`): ISO period dates, status pills (`statusPill`; server side `JiraStatus.PillClass`), Tabulator defaults and formatters (`grid.options`, `grid.formatters`), the period picker (`Views/Jira/_JiraPeriodPicker.cshtml` + `periodPicker`), the filter chip bar (`chipBar`, `statusFilters`, `statusCounts`), grouping by parent issue (`grid.parentGroupHeader`), "late by N days" and "not estimated" cells (`grid.formatters.dueWithLate`, `grid.formatters.estimate`), the phone "+" column (`grid.isNarrow`, `grid.collapseColumn`) the JQL block (`Views/Jira/_JiraJqlBlock.cshtml` + `jql.update`, `jql.format`), and the helpers of the issue screens (`request` for calls answering `JiraApiResponse`, `cleanHtml` for Jira's HTML, `wallDateTime`, `whenText`, `initials`, `priorityTone`, `copyText`).
- New Jira screens use these instead of copying date, status, or picker code.
- Load it after `format.js` and before the page script.

## Log dialog and status dialog

- Shared by the Workflow, Requests and Schedule screens (owner request 2026-12-23): the log dialog (`jira-worklog.js`, `_LogDialog.cshtml`; texts in `JiraDialogTexts`) and the status dialog (`jira-move.js`, `_JiraMoveDialog.cshtml`).
- Both dialogs show one card per parent issue (`clusters`, `clusterHtml` in `jira-move.js`; owner decision 2026-12-24): the parent as its head with a box "sync the parent issue" (`parentsPanel`).
- Only while it is ticked the head shows the parent's status picker (nothing picked by itself) and its new due date, and only then the parent is written, last and only when its subtasks in the dialog were all written.
- It is ticked by default when the parent's type is in the Catalogs setting (`JiraCatalogSettings.ParentSyncTypes`, defaults in `JiraRules.DefaultParentSyncTypes`, asked with `ToolboxJiraCatalog.syncsParent`) and the parent is the person's own, its subtasks below, each with its own status picker in the log dialog.
- The heads outlive the cards: call `detach()` before drawing cards again and `mount(box)` after.
- Finishing a subtask always asks for its hours first.
- Logs may each have their own day: the subtask's due date by default, today when that is still to come or too far back for WorklogPRO (`dates` of `dialog.open` overrides it; Schedule passes the days of the ticked cards).
- A log on another day moves the subtask's due date to it (`dueChange`, a box per row) and the parent's with it (`parentDueAfter`; unlike the Schedule it may go back to an earlier day once nothing is open; owner decision 2026-12-24), through `mover.setDue` and `POST /JiraSchedule/Save`; totals, free starts and WorklogPRO's limit are per day.
- Only subtasks are logged on.
- An issue key on these screens is always `ToolboxJira.keyLink` (opens Jira); handlers of rows and cards leave its click alone with `onKeyLink`.
- The Requests tab `missing` ("Cần bổ sung") overlaps the others: finished work without a subtask of mine or without logged hours; its rows of parents are in no other tab and never on the Schedule.

## Day loads

- The Schedule screen keeps its due-date changes as a draft in the browser until the person writes them to Jira in its own dialog, which lists every issue (old → new due date) and reports the result per issue; other screens write through `jira-worklog.js` and `jira-move.js`.
- Day loads count `ToolboxJira.loadHours(row)` (logged hours when done, remaining estimate when open) on every Jira screen.

## Checks

- `Content/js/jira-request-rules.js`, `Content/js/jira-schedule-rules.js`, `Content/js/jira-issue-rules.js` or `Content/js/jira-tree-rules.js` change: `node --test tests/js/jira-request-rules.test.js tests/js/jira-schedule-rules.test.js tests/js/jira-tree-rules.test.js tests/js/jira-issue-rules.test.js` passes.
- Jira API or `JiraClient` change: on the owner's workstation, check the read requests against the real Jira as in `docs/JIRA_API.md`.
- Jira screens cannot be checked without a Jira account. In Development, start the app with `Jira__UseFakeData=true` and sign in on the Jira tab with any URL, username, and password to get sample data. The owner still does the final check against the real Jira.
