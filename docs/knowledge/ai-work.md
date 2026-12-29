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

Also read: [AI_WORK_PLAN](../AI_WORK_PLAN.md).

## The files are the truth

- AI work screen (**AI work** / "Điều phối AI", `/ai-work.html`, `AgentWorkController`, `AgentWorkService`, `Infrastructure/Agents/`, `Views/AgentWork/`, `Content/js/agent-work.js`, `Content/js/agent-work-rules.js`, `Content/css/agent-work.css` (prefix `aw-`), G then V, Desktop only: `[AiLocalOnly]` and `[NotInWebMode]`; plan, stages and owner decisions 2026-12-28 in `docs/AI_WORK_PLAN.md`; all four stages are done): the issues an AI agent works on, read from the workflow's Markdown files in the person's workspace (`TASK/issues/<PROJECT>/<KEY>`, older ones in `TASK/<KEY>`).
- **The files are the truth**: Toolkit keeps no copy of a status in the database, only the folder's path (`AiRules.AgentWorkspace`).
- **Only what the person presses for is written into the workspace**: two cells of an open decision (Confirm, note) and two of a test they run (Status, Evidence), by `DossierWriter` (pure: every other character stays, and the result is read back before it counts) through `DossierStore` (refuses a file that is another one than the page showed, copies it into `agent-backup` of the data folder first, keeps BOM and line endings).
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

- **Runs** (stage 3): `AgentRunWorker` runs one order after the other with `claude -p`: copies the files, looks at every repository and TASK (`WorkspacePictures`), sends the workflow's own short command over standard input, looks again and reports what changed outside the scope.
- Rules that must hold: `AgentRunGuard` answers every tool call through the run's own hook with `onFailure: "block"` (so Claude Code ≥ `AgentRunProgram.Needed`; never lower it), anything but 200 stops the call; files are written in the issue's folder, and in the Scope Lock only for `4 approve`; git only looks; Toolkit reports stray changes and never undoes them.
- Never start a run with `bypassPermissions`.
- Tests play Claude Code with `tests/FakeCli` over real HTTP; a real program is tried with `Desktop:ClaudeProgram`, `Desktop:ClaudeModel` and a made-up work folder.

## Two workflows

- **Two workflows** (stage 4): Docs-as-State and the eight steps write the same files and differ in their steps and commands; `AgentWorkflow` (server) and `WORKFLOWS` in `agent-work-rules.js` (page) say how, so never test a step by its bare number.
- An issue keeps the workflow it began with (`- Workflow: 8-step` in its log).
- `AgentWorkflow.Next` decides what follows by itself and never names the approval.
- The prompts of the eight steps and the general files for a new work folder are embedded from `Infrastructure/Agents/Templates` (`AGENTS.template.md` becomes `AGENTS.md`; the texts name no company, folder or product); `AgentTemplates` creates only files that are not there, after the person saw them.
- A change to a prompt is tried with a real Claude Code on a made-up folder, and existing folders do not get it by themselves.

## Groups, git and Jira

- Which group and stage an issue is in is decided by `agent-work-rules.js` in the browser; change it only together with `tests/js/agent-work-rules.test.js`.
- Git is only read (`GitReader`: `--no-optional-locks`, no external diff or textconv, merges left out).
- Jira is read by the "Sync" button; only the first visit of a folder reads it by itself.

## Checks

- `Infrastructure/Agents`, `Services/Agents` or `Content/js/agent-work-rules.js` change: `dotnet test tests/ToolboxWeb.Tests/ToolboxWeb.Tests.csproj --filter "FullyQualifiedName~Dossier|FullyQualifiedName~Agent"` and `node --test tests/js/agent-work-rules.test.js` pass. Try it on a real workspace only for reading; writing is tried on a copy.
