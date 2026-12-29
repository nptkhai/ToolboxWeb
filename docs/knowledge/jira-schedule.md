---
title: "Jira: Schedule"
read_when: "changing the Schedule screen, auto-schedule or how due dates are written"
paths:
  - "src/ToolboxWeb.Web/Views/JiraSchedule/**"
  - "src/ToolboxWeb.Web/Controllers/JiraScheduleController.cs"
  - "src/ToolboxWeb.Web/Services/JiraScheduleService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/JiraClient.Schedule.cs"
  - "src/ToolboxWeb.Web/Content/js/jira-schedule*.js"
  - "src/ToolboxWeb.Web/Content/css/jira-schedule.css"
---

# Jira: Schedule

Also read: [jira-common](jira-common.md), [jira-requests](jira-requests.md).

## The board

- Schedule screen (**Schedule** / "Lập lịch", `/schedule.html`, `JiraScheduleController`, `JiraScheduleService`, `Views/JiraSchedule/`, `Content/css/jira-schedule.css` (prefix `sch-`; `sc-` is Schema compare's), G then K, all three run modes; decisions of 2026-12-23, rules and how to try it in `docs/SCHEDULE_SCREEN_PLAN.md`; writing an estimate is not confirmed on the real Jira yet): the signed-in person's open subtasks on the days of a week.
- **A subtask's due date is its day**: there is no table and no other place for a plan.
- One board, no tabs; late work shows on its own past day while that week is on show (owner decision 2026-12-23) and in the list on the left otherwise, so every task shows exactly once (`onBoard`, `poolOf`); the list also holds work without a due date and parents without a subtask of theirs (the "waiting" rows of `jira-request-rules.js`).

## The draft

- Every change (drag, right-click menu, Shift+←/→, date dialog, both plans) goes through `change(patches)` in `Content/js/jira-schedule.js` into a draft in the browser, one undo step each; nothing reaches Jira before the dialog of `jira-schedule-save.js`, which lists every change.

## Rules and auto-schedule

- Counting and placing are pure functions in `Content/js/jira-schedule-rules.js` (dates are plain `yyyy-MM-dd` texts); change them only together with `tests/js/jira-schedule-rules.test.js`, whose last test checks 1,500 random weeks: nothing is lost (what finds no room is told, with a reason), no day off, no overload, locks hold.
- Auto-schedule and "make room" (`jira-schedule-plan.js`) work the plan out while the choices change, so the panel says what will happen before the button is pressed.

## Cards and locks

- Late and locked cards carry a tinted pill with an icon, finished work is one line, "To Do" is not written; a lock is a two-way switch, Open | Locked (`.tbx-segmented`, `lockSwitch` and `setLocks`), on a card, the head of a day, the bar of ticked cards and in the detail; work locked in part has neither side down and says how much is (owner decision 2026-12-25).
- "Cancel all locks" stays a button that asks, because it reaches every week.
- Locked work, work in a waiting status and work without an estimate is never moved by a plan; today only takes the working hours that are left.

## Writing to Jira

- Writing order: new subtasks (`ToolboxJiraSubtask.write`, then the parent moves on), dates and first estimates (`POST /JiraSchedule/Save`, at most `JiraScheduleService.MaxChanges` per call: each issue is read first, another due date than the page saw is a conflict and is not overwritten, and it is read again afterwards; work placed on a past day is left out), then parents' due dates worked out from what was written: only filled in or moved later, never earlier, and unticked for a parent of somebody else.
- An estimate is written only when Jira has none.

## Past days

- Past days (owner decision 2026-12-25): their hours are what was logged (`GET /JiraSchedule/Past`, `IJiraWorklogService.GetPastAsync`, read after the board; without an answer they count by due date and take no work), and one takes work again only while hours are missing and the project still takes a log on it (`pastRefusal`).
- Work on such a day is `held` (`heldFor`: "log" waits for its log, "status" has all its hours logged): no plan moves it, and only the log dialog writes it (log, due date, status), so never let `jira-schedule-save.js` write a `placed` task.
- "Fill the day" (`Content/js/jira-schedule-fill.js`, `_FillDialog.cshtml`) offers what may have been done that day and ticks nothing by itself.

## Remembered state and shared dialogs

- Locks and settings (shifts, working days, days off, hours per week) stay in `localStorage` (`toolbox.jiraSchedule.prefs.v1:<hash>`).
- Status changes and work logs are the Requests screen's dialogs (`_LogDialog.cshtml` by path); the texts those dialogs read are listed once in `Infrastructure/Web/JiraDialogTexts.cs`, and a page that uses `jira-worklog.js` also needs `historyUrl` in its config.
