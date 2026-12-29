---
title: "Jira: Requests"
read_when: "changing the Requests screen, new subtasks or work logs"
paths:
  - "src/ToolboxWeb.Web/Views/JiraRequests/**"
  - "src/ToolboxWeb.Web/Controllers/JiraRequestsController.cs"
  - "src/ToolboxWeb.Web/Services/JiraRequestService.cs"
  - "src/ToolboxWeb.Web/Services/JiraSubtaskService.cs"
  - "src/ToolboxWeb.Web/Services/JiraWorklogService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/JiraClient.Worklog*.cs"
  - "src/ToolboxWeb.Web/Content/js/jira-request*.js"
  - "src/ToolboxWeb.Web/Content/js/jira-subtask.js"
  - "src/ToolboxWeb.Web/Content/js/jira-accept.js"
  - "src/ToolboxWeb.Web/Content/js/jira-worklog.js"
  - "src/ToolboxWeb.Web/Content/css/jira-requests.css"
---

# Jira: Requests

Also read: [jira-common](jira-common.md), [jira-workflow](jira-workflow.md).

## Tabs and what is listed

- Requests screen (**Requests** / "Yêu cầu", `/requests.html`, `JiraRequestsController`, `JiraRequestService`, `Views/JiraRequests/Index.cshtml`, `Content/js/jira-requests.js`, `Content/css/jira-requests.css` on top of `jira-workflow.css`, G then Y, all three run modes; plan, stages and owner decisions 2026-12-22 in `docs/REQUESTS_SCREEN_PLAN.md`; stages A, view, B, status changes, C, new subtasks, D, work logs, and E, sharing hours, hints and taking a log back, are done; creating a subtask, an overtime log and deleting a log are not confirmed on the real Jira yet): the signed-in person's subtasks in eight tabs, plus a placeholder row per open parent of theirs without a subtask **of theirs**.
- Other people's subtasks are only counted, never listed.
- The tab rules are pure functions in `Content/js/jira-request-rules.js` (no DOM, no network; tests in `tests/js/`, run `node --test tests/js/jira-request-rules.test.js`) and run in the browser because the web copy keeps the Workflow catalog there; change a rule only together with its test.
- `all` = the six lifecycle tabs + rejected; "today" overlaps them.
- A parent's milestone is `Ready To Test` in its own workflow (`ToolboxJiraCatalog.workflowFor`), with a list of status names as the fallback and a note asking to sync; a workflow without it never makes a finished subtask "unfinished".

## Reading from Jira

- The server reads (`GET /JiraRequests/Data`) and the page asks for status histories (`POST /JiraRequests/History`, at most 100 keys, `[AllowWhenUnlicensed]`) only for parents they can matter for, after the list is shown.

## Status changes

- Status changes use `jira-move.js` and the `/JiraWorkflow/Check` and `/JiraWorkflow/Transition` endpoints, always confirmed: one subtask (detail, right-click, T), several ticked ones (at most `JiraTransitionService.MaxIssues`; mixed statuses, each issue with its own steps, `moveChoices`; ticks survive tabs and filters and the bar says how many are not shown; "select all" takes only the rows shown), or the parent of a finished subtask on to `Ready To Test` from the "unfinished" banner (`parentPush`: a primary button only when every subtask of the parent is done; separate warnings for open subtasks, for a path through `Review Code` and for a parent that is not theirs).
- Choosing `Done` opens the log dialog first (`asksForLog`); its "only change the status" goes to the move dialog.

## Filters and pickers

- Finished and rejected rows, their tab and the day range are hidden until "Hide finished" is unticked (`isSettled`, `prefs.hideDone`, on by default; "unfinished" and "reopened" always show; owner decision 2026-12-22).
- Every picker is a Kendo ComboBox: a `<select>` goes through `mover.list(select, onChange)`, which always holds one of its values; read and set its `.value`, never the `<select>`'s.

## New subtasks

- New subtasks (`Content/js/jira-subtask.js`, `_SubtaskDialog.cshtml`, `JiraSubtaskService`, `GET /JiraRequests/SubtaskForm`, `POST /JiraRequests/Subtask`, one subtask per call): pick up a waiting parent, rework one that came back, or add a sibling.
- A new one starts at `To Do` and the parent's move to `In Developing` is ticked by default (owner decision 2026-12-22: picked up now, worked on its day).
- Several ticked waiting parents (at most `JiraSubtaskService.MaxParents`) use `Content/js/jira-accept.js` and `_AcceptDialog.cshtml`: a row and one subtask per parent, then the parent always moves and the row only says so; a failed row does not stop the others, an unknown one does; the creation is `ToolboxJiraSubtask.write`, shared by both dialogs.
- Never create without looking first: the service reads the parent's own `subtasks` (an issue read, never JQL: the index can lag) before each creation and after every unanswered one, and takes a new one with the same title and this account as creator; an outcome that stays unknown allows only `checkOnly` until Jira was read.
- `CreateAsync` takes no cancellation token and must not throw once the subtask exists.
- A sent request that fails without an answer from Toolkit (`error.answered` of `ToolboxJira.request` is false) is unknown too, never failed.

## Work logs

- Work logs follow the same pattern (`Content/js/jira-worklog.js`, `_LogDialog.cshtml`, `JiraWorklogService`, `GET /JiraRequests/LogForm`, `GET /JiraRequests/LogDay`, `POST /JiraRequests/Worklog`, one log per call): the same log is one of this account with the same start minute and length whose id was not there when the dialog opened, and it is looked for after a good answer too, because WorklogPRO can answer 200 without writing.
- Logs go through the WorklogPRO add-on (the only way to fill its "Over Time?" box, which is read back after each log); Jira's own API is the fallback only when the add-on is absent, never when it fails.
- Logs go through the form of the add-on's own dialog (`JiraClient.WorklogForm.cs`), not its REST write, which refuses this company's accounts with an empty 403; a 200 without the add-on's headers is not a success; when its settings demand a text (`IsLogCommentRequiredAsync`), the dialog and `JiraWorklogService` both stop an empty one before it is sent; and a refusal shows Jira's code and words (`JiraErrorHelper` with `withJiraMessages` and `forbidden`: 401 is an ended sign-in, 403 a missing permission) and writes one line to the log file.
- Per subtask the log comes first and the status steps after it, only once the log is there; a resolution the steps need is asked before anything is written (`mover.check`, `mover.resolutionOf`).
- A day further back than WorklogPRO allows is an error, not a warning (owner decision 2026-12-22; limit and exempt roles per project, `GetLogDaysBackAsync`; unreadable means Jira decides), checked in the dialog and again in the service.
- Hours beyond the estimate are only ever suggested (`QUICK_TIMES`, `shareTime`, `workedTime` in the rules file): a row opens with its estimate as the time and its title as the text (owner decisions 2026-12-23 and 2026-12-24), nothing else is filled in before the person clicks.
- A warning about shared time names the log in the way, not only the row (`clashes`).

## Taking a log back

- A log can be deleted only from the result view that wrote it, after a second click (`POST /JiraRequests/DeleteWorklog`): the service deletes only this account's own log with the same id, start and length, reads the issue back, puts the remaining estimate back, and never touches the status.
- Any later write from this screen follows this pattern too.

## Remembered state

- Choices stay in `localStorage` (`toolbox.jiraRequests.prefs.v1:<hash>`); nothing reloads on a timer.
