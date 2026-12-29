---
title: "Jira: Catalogs"
read_when: "changing the Catalogs screen, the workflow lookup or how issues are counted"
paths:
  - "src/ToolboxWeb.Web/Views/JiraCatalog/**"
  - "src/ToolboxWeb.Web/Controllers/JiraCatalogController.cs"
  - "src/ToolboxWeb.Web/Services/JiraCatalogService.cs"
  - "src/ToolboxWeb.Web/Services/JiraWorkflowReader.cs"
  - "src/ToolboxWeb.Web/Services/JiraWorkflowLookup.cs"
  - "src/ToolboxWeb.Web/Services/JiraRules.cs"
  - "src/ToolboxWeb.Web/Views/Shared/_JiraCatalogScript.cshtml"
  - "src/ToolboxWeb.Web/Content/js/jira-catalog*.js"
  - "src/ToolboxWeb.Web/Content/css/jira-catalog.css"
---

# Jira: Catalogs

Also read: [jira-common](jira-common.md).

## What it holds

- Jira catalogs (**Catalogs**, `/catalogs.html`, `JiraCatalogController`, `Views/JiraCatalog/Index.cshtml`, G then M, all three run modes): projects, statuses with their status category, issue types, Sub-task Type, priorities, resolutions, favourite filters, users, versions (only the projects chosen in its settings), workflows and Jira's config.
- Two tabs (owner decision 2026-12-24), plus "AI connections" where AI is allowed: "Catalogs", a table with one line per catalog in the groups of `JiraCatalogKinds.Groups` (last sync as "18 days ago" through `Toolbox.format.relative`, the date and time in the tooltip; the summary names the oldest sync), and "Settings", whose Cancel/Save bar shows only while something is changed; a change not saved yet stays when a sync or another page brings a new state (`renderSettings` in `jira-catalog-page.js`).

## Workflows

- Workflows (`JiraWorkflowReader`, GET only) ask every project for its scheme through Jira's project administration API (`/rest/projectconfig/1/workflowscheme/{key}`, shown only for projects the account administers; projects a read scheme lists as sharing it are not asked again), then read each workflow once (`/rest/projectconfig/1/workflow`); the page polls `GET /JiraCatalog/Progress` meanwhile, and they are never part of the first sync.
- The view dialog opens each workflow as a From × To matrix (owner decision 2026-12-11: real workflows have too many steps for a readable drawing; a row is the status a step leaves, a column the status it reaches, the step names sit in the cell, the row heads stay in view while it scrolls sideways).
- A Matrix / Diagram / Table switch holds while the page stays open.
- The diagram goes through `ToolboxCharts` (ECharts graph, loaded only when a diagram is shown; top to bottom by distance from the first status, since Jira's diagram positions are not readable without Jira admin rights) with zoom buttons and Save as PNG (`ToolboxCharts.toPng`).
- A picked status (status list, matrix row head or diagram node) marks its steps out and in, in every view.

## Looking up a workflow

- Features that handle issues by workflow use the shared lookups instead of reading the catalog themselves: `IJiraCatalogService.GetWorkflowsAsync` → `JiraWorkflowLookup` (`WorkflowFor(project, issueType)` with source mapped/default/unknown, `StatusesOf`, `StepsFrom`) on the server, `ToolboxJiraCatalog.workflowFor / statusesOf / stepsFrom / projectOf` in the browser (issue types and statuses by id or name).
- An account that administers only some projects sees a shared scheme's project list only partly (Jira counts 257, lists the few it administers): for a project missing from the catalog, both lookups answer source `inferred` when every scheme whose `totalProjects` is larger than its listed projects (or the only scheme) sends that issue type to the same workflow; a caller checks the issue's status against that workflow and treats it as unknown when the status is not one of its own (the Workflow screen does).
- The catalog has no step ids: to move an issue, read `/rest/api/2/issue/{key}/transitions` at that moment and match the step name.

## Syncing and storage

- `IJiraCatalogService` reads them from Jira only when the user presses Sync, plus one automatic first sync while there is none (`ToolboxJiraCatalog.ensure()`, once per browser session, never Versions); never sync on sign-in or page load.
- Storage: the `JiraCatalogs` table per user and Jira address (kind `settings` holds the user's choices) on the IIS site and the desktop; on the web copy the catalogs stay in `localStorage` (`toolbox.jiraCatalog.v1:<hash of the user id>`, not part of `toolkit.export`) and the waiting statuses and hours per day in the cookies `toolbox.jira.waiting` and `toolbox.jira.hoursPerDay`.
- Jira screens load `Views/Shared/_JiraCatalogScript.cshtml` (model: the Jira base URL) after `jira-common.js` and read `window.ToolboxJiraCatalog` (`items(state, kind)`, the `toolbox:jira-catalog` event, which also fires after a sync or settings change on another page of the same browser through a `BroadcastChannel`) for their pickers.

## How issues are counted

- How issues are counted is `JiraRules` (from `IJiraCatalogService.GetRulesAsync`): the tone comes from Jira's status category (Cancelled and Rejected are done), a waiting status is never late (`isWaiting`, pause mark in the status cell), hours come from seconds and "1d" uses Jira's hours per day; Jira dates are converted to `App:TimeZone`.
- Use them instead of guessing from status names.
