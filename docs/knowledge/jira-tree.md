---
title: "Jira: Project tree"
read_when: "changing the Project tree screen or creating issues"
paths:
  - "src/ToolboxWeb.Web/Views/JiraTree/**"
  - "src/ToolboxWeb.Web/Controllers/JiraTreeController.cs"
  - "src/ToolboxWeb.Web/Services/JiraTreeService.cs"
  - "src/ToolboxWeb.Web/Services/JiraIssueCreateService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/JiraClient.Tree.cs"
  - "src/ToolboxWeb.Web/Content/js/jira-tree*.js"
  - "src/ToolboxWeb.Web/Content/js/jira-issue-create.js"
  - "src/ToolboxWeb.Web/Content/css/jira-tree.css"
---

# Jira: Project tree

Also read: [jira-common](jira-common.md), [jira-issue-detail](jira-issue-detail.md).

## The tree

- Project tree screen (**Project tree** / "Cây dự án", `/project-tree.html`, `JiraTreeController`, `JiraTreeService`, `Views/JiraTree/`, `Content/js/jira-tree.js`, `Content/css/jira-tree.css` (prefix `jt-`) on top of `jira-workflow.css`, G then B, all three run modes; decisions of 2026-12-24, rules and how to try it in `docs/PROJECT_TREE_PLAN.md`; creating an issue is not confirmed on the real Jira yet): a whole project as one tree, the picked branch beside it.
- The tree is built from Jira, not from BigPicture, whose REST answers 500 to a token: subtask parent, then Epic Link, then an "is child of" link, else the project (`build` in `Content/js/jira-tree-rules.js`, pure functions; change them only together with `tests/js/jira-tree-rules.test.js`).
- Epics and issues are read first (`GET /JiraTree/Issues`), subtasks after them (`GET /JiraTree/Subtasks`), at most `JiraTreeService.MaxIssues` of each; field and link type ids are looked up, never written down.
- The tree draws only the rows in sight (`rowPx` in the script is read from `--row-height-tree`), so it has one Tab stop and `aria-activedescendant`.
- What can be created where is `creation` in the rules: issues under the project or an epic, subtasks under any issue and right under an epic; never an epic.

## Keys and address

- **Issue keys on this screen open their branch** (`data-jt-open`), with a small icon beside them for Jira: the exception to `ToolboxJira.keyLink`.
- The address follows the branch (`?project=…&key=…`); a page that moves itself with `history.pushState` tells the shell with `Toolbox.screenFrame.setUrl(url)`.

## New issues

- New issues (`Content/js/jira-issue-create.js`, `_IssueDialog.cshtml`, `JiraIssueCreateService`, `POST /JiraTree/Issue`): project and branch are shown locked and checked again on the server; no parent lists an epic's issues, so an unanswered creation is looked for by title among this account's issues with a higher number than the last one when the dialog opened, in the search index and by reading the next numbers one by one; creating again then needs the person's tick that Jira does not have it.
- New subtasks, status changes and logs are the shared dialogs.

## Remembered state

- One pinned branch per project, the last open project and the tree's width stay in `localStorage` (`toolbox.jiraTree.prefs.v1:<hash>`).
- The right-click menu of the Workflow, Requests and Schedule screens has "Show on the project tree" (`jira-move.js`, `treeUrl`; left out with `noTree`).
