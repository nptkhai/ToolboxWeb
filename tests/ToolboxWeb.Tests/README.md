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
- `DesktopTrayTests`: the icon next to the clock: which windows are Toolkit's, and the language of its menu.

Still worth adding: user isolation and CRUD of the other services, controller redirects and validation.
