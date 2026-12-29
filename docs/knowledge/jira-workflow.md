---
title: "Jira: Workflow"
read_when: "changing the Workflow screen, the Kanban board or how a status is changed"
paths:
  - "src/ToolboxWeb.Web/Views/JiraWorkflow/**"
  - "src/ToolboxWeb.Web/Controllers/JiraWorkflowController.cs"
  - "src/ToolboxWeb.Web/Services/JiraWorkService.cs"
  - "src/ToolboxWeb.Web/Services/JiraTransitionService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/FakeJiraClient.Work.cs"
  - "src/ToolboxWeb.Web/Content/js/jira-workflow.js"
  - "src/ToolboxWeb.Web/Content/js/jira-move.js"
  - "src/ToolboxWeb.Web/Content/css/jira-workflow.css"
---

# Jira: Workflow

Also read: [jira-common](jira-common.md), [jira-catalogs](jira-catalogs.md), [jira-issue-detail](jira-issue-detail.md).

## Tabs and what they show

- Workflow screen (**Workflow** / "Quy trình", `/workflow.html`, `JiraWorkflowController`, `Views/JiraWorkflow/Index.cshtml`, `Content/js/jira-workflow.js`, `Content/css/jira-workflow.css`, G then R, all three run modes; plan and owner decisions 2026-12-11: confirm every write to Jira, no scope picker and no project in the query, no status history tab): one tab per workflow of the Workflow catalog plus "All" and "Other" (issue types no workflow tab covers; shown only when there are some).
- Each tab reads the issues assigned to the signed-in person: `assignee = currentUser() AND issuetype in (…) AND status in (…)`, the types being those a scheme maps to that workflow (plus, for a scheme's default workflow, every type that scheme does not map; ids unquoted) and the statuses those picked in the status filter (Kendo MultiSelect, per tab in the prefs; default every status but the finished ones, "Pick all" / "All but finished" in its list; All and Other say `statusCategory != Done` for that default).
- Issues the catalog places in another workflow (by their project's scheme) are left out in the browser; issues of a project the account does not administer take the `inferred` workflow while their status belongs to it (`workflowOf`), and only issues still unknown stay in the list without a place on the Kanban board.
- Columns, steps and limits read an issue's status through `wfStatus` (its own id, or the workflow's status of the same name when Jira holds two statuses of one name).
- The board follows the chips and the search box like the list.

## Reading from Jira

- **Only the open tab reads its issues** (`POST /JiraWorkflow/Search`, the query in the body, at most `JiraWorkService.MaxIssuesPerTab`), the other tabs are only counted (`POST /JiraWorkflow/Count`, `maxResults=0`), and a tab read once stays in memory until Refresh, a sync or a change of its status filter.
- `JiraClient.PostSearchAsync` sends `validateQuery: false` for the screens (names picked earlier; on Jira 9.14 an unknown name then finds nothing, without a warning) and `true` for a query a person or a model wrote (`strict`), always as a boolean: Jira Server and Data Center answer 400 to the string "warn" (Cloud only); a Jira or proxy that refuses POST there gets the same search as GET while the address stays under 6,000 characters.
- Jira errors are `JiraApiException` (status code and Jira's `errorMessages`); `JiraErrorHelper` decides by the status code and, for this screen, adds Jira's own words to a 400 / 404 message.

## Layout and remembered state

- The pickers of status changes (detail, ticked issues, Resolution in the dialog) are Kendo ComboBoxes (`combo()` in `jira-move.js`; a plain select without Kendo), destroyed with `kendo.destroy` before their box is drawn again.
- Layout as the owner's mockup: one white `.wf-workspace` holding the tab strip (the `.fx-tabs` look of Files & folders: icon, short name without the version, "statuses · issues", pin), the chips with the counter, then the list joined to the detail (rows: key, status, time; title; type · workflow, priority, estimate, initials) or the board.
- Jira times come already in `App:TimeZone` without an offset: show them with `wallClock` / `wallDateTime`, never through the browser's zone.
- The tabs of the detail are the shared issue detail ([jira-issue-detail](jira-issue-detail.md)).
- The status filter per tab, the pinned tab, the view, Kanban pins and limits stay in `localStorage` (`toolbox.jiraWorkflow.prefs.v1:<hash of the user id>`, not part of `toolkit.export`).
- The searches are POSTs that change nothing, so they carry `[AllowWhenUnlicensed]`.
- `FakeJiraClient.Work.cs` has sample issues for the six sample workflows and a small JQL reader for these queries.

## Status changes

- Status changes (`JiraTransitionService`; routes, pickers, right-click menu and confirm dialog are shared with the Requests and Schedule screens in `Content/js/jira-move.js` + `Views/Shared/_JiraMoveDialog.cshtml`, texts `JiraWorkflow.Move.*`: a change there is checked on both screens): the page offers every status the issue can reach, one step away or, through a shortest path in the catalog, up to 4 steps away (issues of an unknown workflow get only the steps Jira offers now, `GET /JiraWorkflow/Transitions`), as one list of status pills in the workflow's order, one entry per status (owner decision 2026-12-15: the pickers and the right-click menu do not split one step from several), from the detail, a right-click menu (Shift+F10 / ContextMenu key) or several ticked issues of one status and workflow.
- Every change asks first in `#wf-move-modal` (issues old → new); a status several steps away is warned about there (`.wf-move-alert`: not reachable in one step, the statuses it goes through) and its button reads "Continue (n steps)", which runs `POST /JiraWorkflow/Check` (still in the status the page saw, first step offered now, Resolution needed; writes nothing, `[AllowWhenUnlicensed]`) before `POST /JiraWorkflow/Transition` (no `[AllowWhenUnlicensed]`: an ended desktop license refuses it).
- The server matches each step, when it is taken, against `/rest/api/2/issue/{key}/transitions?expand=transitions.fields` by target status (and name), sends the Resolution only to steps whose screen has it, stops an issue at the first step that fails (Jira's own message is shown), writes one activity entry per moved issue (`ActivityLog.JiraTransition`) and answers with the rows as Jira has them now.

## Kanban

- Kanban (List / Kanban switch, `state.prefs.view`, only on a workflow tab; All and Other fall back to the list): one column per status of the workflow, three at a time (one under 900px) with ‹ ›; a pinned column (`pinnedColumns[workflow name]`) opens in the middle.
- Cards drag onto a column the workflow reaches from their status (`routesFor`, shortest path first; dimmed columns refuse the drop and say why) and go through the same `#wf-move-modal`; ticked cards of one column move together.
- Both views read the same state, so a move shows in both.
- The detail of a card opens in the sliding panel `#wf-drawer` (Bootstrap offcanvas without backdrop, moved to `<body>`, same content and handlers as the list's detail): "slide away" keeps the card picked and leaves a reopen button at the right edge, close or Esc drops the pick.

## Refresh, keys and export

- Nothing reloads on a timer (owner decision 2026-12-11): the open tab is read again by Refresh or by a sync of the workflows, here or on another page of the same browser (`jira-catalog.js` passes a sync or a settings change on through a `BroadcastChannel`, the other pages load the catalogs again); the tab, the view and the picked issue stay, the other tabs are only counted again, and the counter says when the tab was read.
- Keys (`Toolbox.keys`): J/K next and previous issue (column by column on the board), T the steps menu of the picked issue, X ticks it (the row keeps the focus), `[` / `]` columns, Shift+L / Shift+K the view; Ctrl+K has open a workflow tab, list, Kanban, refresh, sync and export.
- "Export to Excel" writes what is shown (tab, search, chips; SheetJS loaded on click).

## Column limits

- A Kanban column can have an issue limit (`prefs.limits[workflow][status]`, counts every issue of the column in the tab): over it, the head is marked "5 / 4", and the move dialog warns before a move that goes over (only a warning; Jira has no such limit).
