# ToolboxWeb.Tests

C# tests (xUnit). Run from the repository root:

```powershell
dotnet test tests\ToolboxWeb.Tests\ToolboxWeb.Tests.csproj
```

- `AiRedactorTests`: what is masked before a text goes to an AI service, what stays readable, Jira's HTML as text, accepted server addresses.
- `AiServiceTests`: AI connections, rules and requests on an in-memory SQLite database built by the real migrations: key encryption, previews, blocked projects, limits, other people's rows.
- `AiJiraTests`: the text sent about an issue, reading the answers of the three features, similar finished work, judging estimates.
- `AiEstimateCheckTests`: the check on finished subtasks from end to end, over made-up issues and a made-up AI.
- `AiConnectorTests`: the Anthropic and OpenAI SDKs against a small server on this computer. No test calls a real service.
- `AiCliTests`: Codex and Claude Code as real processes played by `tests/FakeCli`: what arrives, tools off, failures, cancelling.
- `McpTests`: Toolkit's MCP server over the sample Jira: who passes the gate, tokens, what each tool answers, blocked projects, masking, and that no tool calls a method that writes.
- `AiAccessTests`: AI on the IIS site: nobody by default, listed Jira accounts, API keys only, listed addresses, no key over http, nothing of the server's own computer.
- `SyncPlannerTests`: what a sync does with one item, for every row of the table in `docs/BACKUP_SYNC.md`.
- `SyncTests` (with `SyncCopy`): a site and a desktop, each with its own database and encryption keys, linked and synced: conflicts, passwords, a sync that is cut off, a site put back from an old copy, other people's rows.
- `SyncSignInTests`: who gets into `/api/sync`: https or the same computer, the right version, a token, only on the site.
- `BackupTests`: backups of one account and of the whole site, restoring, and data files of version 1.
- `AiAssistantTests`: the Jira assistant from question to answer with a scripted AI: what is shown is what is sent, steps, limits, blocked projects, unknown issue keys.
- `JiraStatisticsTests`: Statistics: the review's points against its own report, late logs, reasons for late work, every figure against its list; the sync on the real migrations: only what changed, failures, other people's rows.
- `JiraClientTests`: what the Jira client sends, against a small server on this computer.
- `JiraIssueTests`: files and comments of an issue: which files may be shown, clean names, refused, lost and unknown answers, over the sample Jira.
- `JiraFileTransferTests`: files to and from Jira against a small server on this computer: its sign-in page is no file, one new sign-in for many pictures, parts of a video, Vietnamese names.
- `McpBridgeTests`: the `--mcp` bridge against a small server on this computer: closed Toolkit, refusals, cancelling.
- `AiSourceFinderTests`: which pieces of source code are picked, and which files are never read.
- `DossierTests`: the files an AI workflow keeps per issue, in every wording met so far: steps, decisions, scope, tests, commands; a made-up workspace and its git repository.
- `DossierWriterTests`: answers and test results written into those files: only the person's cells change, notes with pipes and line breaks, rows in other forms; on disk: BOM and mixed line endings, a file that changed or is held, copies and putting them back.
- `AgentWorkServiceTests`: the AI work screen: whose folder it is, that a server has none, which files may be read, what is outside the scope, that looking changes no file, and what an answer may be.
- `AgentSignalTests`: what Toolkit takes from a report of Claude Code and what it leaves behind: short commands, tools, masked commands, states.
- `AgentHookTests`: connecting Claude Code to a made-up settings file and taking it away gives the same file back; who may report; sessions, issues, questions that are not stored, on the real migrations.
- `AgentRunGuardTests`: what a run of the AI may write and which commands are refused or asked, and that every change in a real repository is found afterwards, whatever made it.
- `AgentRunTests`: runs from the order to the report: `tests/FakeCli` plays Claude Code over real HTTP: questions, permissions, the queue, stopping, usage limits, the gate.
- `AgentWorkflowTests`: the two workflows: their commands, which step follows by itself, the files a new work folder gets, reading an issue from the templates, and the figures of the comparison.
- `DesktopTrayTests`: the icon next to the clock: which windows are Toolkit's, and the language of its menu.

Still worth adding: user isolation and CRUD of the other services, controller redirects and validation.
