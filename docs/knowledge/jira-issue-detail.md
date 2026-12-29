---
title: "Jira: issue detail, files and comments"
read_when: "changing the issue detail, attachments or comments on any Jira screen"
paths:
  - "src/ToolboxWeb.Web/Views/Shared/_JiraIssueView.cshtml"
  - "src/ToolboxWeb.Web/Controllers/JiraIssueController.cs"
  - "src/ToolboxWeb.Web/Services/JiraIssueService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/JiraFileTypes.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/JiraClient.Files.cs"
  - "src/ToolboxWeb.Web/Content/js/jira-issue-view.js"
  - "src/ToolboxWeb.Web/Content/js/jira-attachments.js"
  - "src/ToolboxWeb.Web/Content/js/jira-issue-rules.js"
  - "src/ToolboxWeb.Web/Content/css/jira-issue-view.css"
---

# Jira: issue detail, files and comments

Also read: [jira-common](jira-common.md).

## Tabs and use

- Issue detail, files and comments (owner decision 2026-12-25; `Views/Shared/_JiraIssueView.cshtml`, `Content/js/jira-issue-view.js`, `Content/js/jira-attachments.js`, `Content/js/jira-issue-rules.js` with its test, `Content/css/jira-issue-view.css`, prefix `iv-`): one detail for every Jira screen; do not draw descriptions, files or comments in a page script.
- A subtask has the tabs **Subtask** and **Parent issue**, an issue without a parent only **Issue**; a page may add tabs of its own (`extra`, the history on Requests); **Workflow is always the last tab**.
- Comments have no tab: they stand last under the text they belong to.
- The subtasks of the same parent are a block of the parent's tab, no tab.
- The Project tree has no tabs (its parent is one click away) and shows the two blocks with `showParts`.
- A page draws its own head and calls `view.show(host, { key, parent, subtask, issue })` as often as it likes: the view keeps its DOM, so a comment being written stays; call `view.hold()` before replacing the markup around it and its result afterwards.

## Reading files

- Everything comes from `GET /JiraWorkflow/Issue` (row, `renderedFields`, attachments) and is cleaned with `ToolboxJira.cleanHtml`.
- Files are read through Toolkit (`JiraIssueController`, `GET /JiraIssue/File?id=` and `/Thumbnail?id=`, `JiraClient.Files.cs`) with the person's own Jira session, never from Jira's address in the browser, and never stored: Jira answers a missing sign-in, permission or file with a redirect to its sign-in page, so redirects are not followed there.
- Only what `JiraFileTypes.Inline` lists (pictures, PDF, video, audio) is sent to be shown; everything else is a download, so a stored HTML page never runs as a page of Toolkit; keep that list and `SHOWN` in `jira-issue-rules.js` the same.

## The viewer

- The viewer writes sheets and texts as text and draws Word files (docx-preview) in an `iframe` whose `sandbox` has no `allow-scripts`, with `renderAltChunks: false` and only http, https and mailto links; never add `allow-scripts`.
- Libraries load with the first file that needs them.

## Writing comments and files

- Comments and files are written by `JiraIssueService` (`POST /JiraIssue/Comment`, `/Attach`), only after `#iv-write-modal`, once, files before the comment; without an answer the issue is read for something that was not there before, else the outcome stays unknown and nothing is sent again by itself.
- At most 25 MB a file (IIS refuses about 28 MB by default).
- **Neither is confirmed on the real Jira yet.**
- Nothing is edited or deleted there.

## Counts and seen comments

- How many comments and files a row of Requests has is asked after the list is shown (`POST /JiraRequests/Marks`, 100 keys): `comment` in a search makes Jira several times slower.
- Which comments were seen stays in `localStorage` (`toolbox.jiraSeen.v1:<hash>`), times in the app's wall clock; comments older than the first use are never new.
