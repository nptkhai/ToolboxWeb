---
title: "AI work screen"
read_when: "changing the AI work screen, the dossier reader or writer, hooks, runs or the workflow templates"
paths:
  - "src/ToolboxWeb.Web/Infrastructure/Agents/**"
  - "src/ToolboxWeb.Web/Services/Agents/**"
  - "src/ToolboxWeb.Web/Controllers/AgentWorkController.cs"
  - "src/ToolboxWeb.Web/Domain/Agent*.cs"
  - "src/ToolboxWeb.Web/Views/AgentWork/**"
  - "src/ToolboxWeb.Web/Content/js/agent-work*.js"
  - "src/ToolboxWeb.Web/Content/css/agent-work.css"
---

# AI work screen

Also read: [AI_WORK_PLAN](../AI_WORK_PLAN.md) (section 14 is the current plan, owner 2026-12-30).

## Which issues are listed

- The list is the person's Jira work, not the folders (owner decision 2026-12-30): issues assigned to them and issues with a subtask of theirs, plus every issue that has files; or what a JQL query finds, a subtask standing for its parent. `AgentIssueService` reads, `mergeRows` in `agent-work-rules.js` puts files and Jira together, `agent-work-issues.js` draws the run bar, the subtasks and the query dialog.
- Everybody's subtasks are listed here with their person, status, hours and due date. The Requests screen still only counts those of others.
- `AgentIssue` keeps what the person chose for an issue (workflow, repositories, prompt, done). It never says where the work stands: that is in the files.
- "Mark done" (Chốt xong) has two forms (owner decision 2026-12-30): with a work log in Jira, and a status when the person picks one; or in Toolkit alone, however far the AI came. Neither touches the files, and both can be taken back in Toolkit (a log only in the dialog that wrote it).
- The bar on an issue starts its next steps. The number of steps is 1 unless picked, and 1 again after a run; it never reaches past the approval.
- An issue Jira does not find any more is "gone" and counts as closed.
- From Ready To Test on, an issue whose code is written waits for tests, whatever the log says of older checks. What changed in the last three days stands on top of its group.

## The files are the truth

- AI work screen (**AI work** / "Điều phối AI", `/ai-work.html`, `AgentWorkController`, `AgentWorkService`, `Infrastructure/Agents/`, `Views/AgentWork/`, `Content/js/agent-work.js`, `Content/js/agent-work-rules.js`, `Content/css/agent-work.css` (prefix `aw-`), G then V, Desktop only: `[AiLocalOnly]` and `[NotInWebMode]`; plan, stages and owner decisions 2026-12-28 in `docs/AI_WORK_PLAN.md`; all four stages are done): the issues an AI agent works on, read from the workflow's Markdown files in the person's workspace (`TASK/issues/<PROJECT>/<KEY>`, older ones in `TASK/<KEY>`).
- **The files are the truth**: Toolkit keeps no copy of a status in the database, only the folder's path (`AiRules.AgentWorkspace`) and the person's choices (`AgentIssue`).
- **Only what the person presses for is written into the workspace**: the files a new issue begins with, files they attach, two cells of an open decision (Confirm, note) and two of a test they run (Status, Evidence), by `DossierWriter` (pure: every other character stays, and the result is read back before it counts) through `DossierStore` (refuses a file that is another one than the page showed, copies it into `agent-backup` of the data folder first, keeps BOM and line endings).
- The status of a decision and its hash belong to the AI.
- Never write `AGENTS.md`, the prompts, the template or the rule files of the workspace.
- Answers are a draft in the browser until "Save"; a draft is dropped when its question or proposal changes in the file.
- Toolkit adapts to the files: a new wording is taught to `DossierReader` (a pure reader) with a test in `DossierTests`, and a status nobody knows is shown as unread, never guessed.

## Live view

- **Live view** (stage 2): Claude Code's hooks report to `POST /api/agent-hook` (`AgentHookGateMiddleware`: this computer, a token, no `Origin`; before the owner sign-in).
- `AgentHookSetup` adds them to the person's `~/.claude/settings.json` only when they press for it, as `curl.exe` in the background that reads address and token from `agent-hook.curl` in the data folder; an "http" hook would show errors in every session while Toolkit is closed.
- What is kept is decided in `AgentSignalReader`: tool, path, masked command, time, result; never what the person typed, contents of files, outputs, or the question the AI asks (memory only, `AgentLive`).
- Sessions outside the work folder leave nothing; the rest goes after 30 days.
- Try it with `Desktop:ClaudeFolder` set to a temp folder, never with the real settings.

## Runs

- **Runs** (stage 3): `AgentRunWorker` runs a few issues at a time (`AiRules.AgentParallel`, 2 unless the person picks 1 to 4) with `claude -p`: copies the files, looks at every repository and TASK (`WorkspacePictures`), sends the workflow's own short command over standard input, looks again and reports what changed outside the scope.
- Rules that must hold: `AgentRunGuard` answers every tool call through the run's own hook with `onFailure: "block"` (so Claude Code ≥ `AgentRunProgram.Needed`; never lower it), anything but 200 stops the call; files are written in the issue's folder, and in the Scope Lock only for the approval (`4 approve`, `2b approve`); git only looks; Toolkit reports stray changes and never undoes them.
- Never start a run with `bypassPermissions`.
- Tests play Claude Code with `tests/FakeCli` over real HTTP; a real program is tried with `Desktop:ClaudeProgram`, `Desktop:ClaudeModel` and a made-up work folder.

- An issue has one run at a time, and so has a repository that is used without a copy (`AgentRunOrder.Whole`). An order that has to wait lets the others pass; a usage limit stops everything that has not begun.
- What changed in a repository where another run or the person was at work too is "unsure": shown, but it neither stops a batch nor warns. Only what a command of the run names is held against it.

## Copies of an issue

- When code is approved, each repository of the scope gets a git worktree for the issue: `<work folder>.wt/<KEY>/<repo>` on the branch `ai/<KEY>`, from the commit the person stands on (owner decision 2026-12-30). Every later step works there; `CopiesText` tells the AI, and the guard refuses the person's own copy.
- `GitWorktrees` is the only place that writes with git, and only for the approval of code and for the buttons "Bring to my branch" and "Delete the copy". It never commits on a branch, never pushes, runs none of the repository's hooks. The AI still only looks with git.
- Bringing back is tried first (`merge-tree`) and then done by `read-tree -m -u`, which refuses the whole of it when a touched file has open changes. All repositories or none. The result stands staged and not committed (owner decision 2026-12-30); a patch is kept in `agent-backup`.
- Files outside the scope are not picked unless the person ticks them.
- A copy goes without a warning only when all of its changes are in commits of the person; else the dialog says what is lost, and a patch is kept.
- `packages` and `node_modules` at the root are junctions to the person's own. They are unlinked before anything is deleted: deleting through a junction deletes the real folder. Never delete a copy any other way than `GitWorktrees`.
- Files of the scope that have open changes in the person's copy stop the approval: the copy would not have them. Code that was begun in the person's copy is finished there.
- `AgentIssue.Branches` only says from which commit a copy was made and when it was brought back; whether it is there says the folder.
- A repository with more than some 40,000 files gets no copy unless the person turns it on ("How to run", `AiRules.AgentSplit`): a copy of 60,800 files took 6.5 minutes, one of 18,600 took 19 seconds.
- A fresh copy has no `bin`: a project that takes a DLL from the `bin` of another one builds only after that one.

## Three workflows

- Docs-as-State, the six steps and the three steps (find and fix) are all there to choose from (owner decision 2026-12-30; the eight steps of before were never used and are gone). They write the same files and differ in their steps and commands; `AgentWorkflow` (server) and `WORKFLOWS` in `agent-work-rules.js` (page) say how. Steps are counted from 1 inside and called by their label outside: the third step of three is "2b". Never test a step by its bare number.
- An issue keeps the workflow it began with (`- Workflow: 6-step` or `3-step` in its log; none is Docs-as-State).
- The prompts, the roles and the general files for a new work folder are embedded from `Infrastructure/Agents/Templates` (`AGENTS.template.md` becomes `AGENTS.md`; the texts name no company, folder or product); `AgentTemplates` creates only files that are not there, after the person saw them. The three steps refer to texts of the six.
- Step 1 of the six and three steps begins with files that Toolkit made (`AgentTemplates.StartIssue`); a file that is there stays.
- A change to a prompt is tried with a real Claude Code on a made-up folder, and existing folders do not get it by themselves.

## Roles

- The main session of a run is the "PM"; `AgentRoles` gives it sub-agents for that run (`--agents`): `khao-sat`, `dev`, `qa`, `du-lieu`, only those its step works with. Their texts are in `TASK/vai-tro`, for the person to change; what they may do is not.
- Only `dev` writes source, and only in the approved Scope Lock: `AgentRunGuard` tells the caller by `agent_type`, which is missing for the main session. Docs-as-State has no roles.
- Sub-agents cannot ask the person: they give a slip back (done, evidence, open, next), and the PM asks. They run in the foreground and start no agents of their own.
- `qa` is not told what `dev` did or why.

## Batches

- A run is always one step. "Number of steps" makes a batch: `AgentIssue.TargetStep` holds where it goes, `AgentRunWorker.FollowAsync` starts the next step while nothing is in the way (`AgentWorkflow.Next`).
- A batch stops at a question, an error, a change outside the scope, the approval and the person's tests; it keeps its goal and goes on from there when the person runs the next step. It never starts the approval, nor the handover before the person had a look.
- Asking back about a question (`2 ask`, `2a ask`) changes neither the steps nor the batch.

## Files of the person

- Results of scripts and pictures go into `attachments` of the issue's folder (`AttachAsync`): new names only, nothing that runs.
- The AI never runs SQL. A script that is only to look is `07-check_KEY.sql`; `SqlScriptCheck` names the words in it that change something, before the person runs it.
- `06-subtasks.md` is a proposal: Toolkit shows it and marks what is over 8 hours; nothing makes subtasks by itself.

## Writing to Jira

- Everything this screen writes to Jira is in `agent-work-jira.js`, each time after the person pressed for it in a dialog that names the issue. The AI never writes to Jira.
- It has no write of its own: subtasks go through `ToolboxJiraSubtask.write`, hours of a subtask without any through `POST /JiraSchedule/Save`, logs and statuses through `jira-worklog.js` and `jira-move.js`. Their rules in [jira-requests](jira-requests.md) and [jira-schedule](jira-schedule.md) hold here.
- A subtask of more than 8 hours is refused (split or lowered first, owner decision 2026-12-30). A day that gets more work than it holds is only a warning; days are suggested by `placeNew` with the settings and the work of the Schedule screen.
- A proposed title that begins with the key of a subtask of the issue only fills in that one's hours.
- An issue is marked done with a log only when nothing asked for was left behind (`settledIssues`); a cancelled dialog marks nothing.
- What was written is put into the kept sync (`onWritten`), not read again by a search: Jira's index can lag. What was made from a proposal under another title is kept in the browser (`prefs.made`).
- One `ToolboxJiraMove` for the whole page: a second one would take its dialog away from the first.

## Groups, git and Jira

- Which group and stage an issue is in is decided by `agent-work-rules.js` in the browser; change it only together with `tests/js/agent-work-rules.test.js`.
- For looking, git is only read (`GitReader`: `--no-optional-locks`, no external diff or textconv, merges left out).
- Jira is read by the "Sync" button and when the person applies another query; only the first visit of a folder reads it by itself.

## Checks

- `Infrastructure/Agents`, `Services/Agents` or `Content/js/agent-work-rules.js` change: `dotnet test tests/ToolboxWeb.Tests/ToolboxWeb.Tests.csproj --filter "FullyQualifiedName~Dossier|FullyQualifiedName~Agent|FullyQualifiedName~GitWorktrees"` and `node --test tests/js/agent-work-rules.test.js` pass. Try it on a real workspace only for reading; writing is tried on a copy.
