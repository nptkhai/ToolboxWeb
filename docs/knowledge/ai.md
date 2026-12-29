---
title: "AI connections, MCP server, Jira assistant"
read_when: "changing AI connections, masking, a connector, the MCP server or the Jira assistant"
paths:
  - "src/ToolboxWeb.Web/Infrastructure/Ai/**"
  - "src/ToolboxWeb.Web/Services/Ai/**"
  - "src/ToolboxWeb.Web/Controllers/Ai*.cs"
  - "src/ToolboxWeb.Web/Controllers/McpController.cs"
  - "src/ToolboxWeb.Web/Domain/Ai*.cs"
  - "src/ToolboxWeb.Web/Views/AiAssistant/**"
  - "src/ToolboxWeb.Web/Views/JiraCatalog/_AiConnections.cshtml"
  - "src/ToolboxWeb.Web/Views/Shared/_AiAssist.cshtml"
  - "src/ToolboxWeb.Web/Content/js/ai-*.js"
  - "src/ToolboxWeb.Web/Content/css/ai*.css"
---

# AI connections, MCP server, Jira assistant

Also read: [AI_PLAN](../AI_PLAN.md).

## AI: where it exists

- AI (`docs/AI_PLAN.md`: owner decisions of 2026-12-24, stages, how to add a feature; stages 1 to 4, the Jira assistant and the IIS site are done; of the real services only Codex was called yet): connections are managed in the third tab of Catalogs, **AI connections** (`Views/JiraCatalog/_AiConnections.cshtml`, `Content/js/ai-connections.js`, `Content/css/ai.css`, prefix `ai-`, `AiController`).
- It exists only where `Infrastructure/Ai/AiAccess.cs` allows it: the desktop, and on the IIS site the Jira accounts in `Ai:AllowedJiraUsers` (nobody as shipped; `docs/DEPLOYMENT_MODEL.md`); `[AiAccessRequired]` answers 404 elsewhere.
- The IIS site takes API keys only: whatever uses the sign-ins, files or programs of the computer Toolkit runs on carries `[AiLocalOnly]` and is left out of the page (`AiAccess.IsLocalAllowed`), a connection may name only an address in `Ai:AllowedServers` (checked again when it is used), and a key is refused over plain http and is off until the person turns it on.

## AI: what is sent

- Every screen goes through `IAiTaskService`: `PrepareAsync` masks the text (`AiRedactor`, tests in `tests/ToolboxWeb.Tests`) and keeps it for ten minutes, the page shows exactly that, `RunAsync` sends it by its id.
- Never send a text the person has not seen, never switch to another connection without asking, give the model no tools, write its answer with `textContent`, and never let an answer write to Jira or fill a field before a click.
- What is sent and answered is not stored or logged; `AiRuns` holds numbers only, and an `AiException` carries no words of the service (they can repeat the key).
- Pass the issue key in `AiDraft`, or a blocked project is not recognised.

## AI: keys and connectors

- Keys are encrypted per user (`AiSecretProtector`), never returned, never exported, and not kept when the service or its address changes.
- Connectors (`Infrastructure/Ai`): Anthropic's SDK at Anthropic's own address, OpenAI's SDK for OpenAI and compatible servers (`AiEndpoint`: http only for this computer or network).

## AI: agent CLIs

- Agent CLIs (`Infrastructure/Ai/Cli`, desktop only): Codex and Claude Code on this computer with the person's own sign-in, which Toolkit never reads; `AiCliPrograms` finds the newest .exe, `CliProcess` runs it without a shell, the text over standard input, in an empty folder, without the keys of the environment.
- Keep their tools off: a Codex that cannot turn `shell_tool` off is refused, and one that still reaches for a tool is stopped.
- What a CLI adds by itself is said in the preview (`Ai.Adds.*`).
- Source code goes along only through `AiSourceFinder` (off by default, picked by Toolkit, shown in the preview, never settings files); do not give a model a way to read files, because Codex's Windows sandbox cannot keep reading to one folder.
- `Ai__UseFakeData=true` (Development only) answers without a network or a CLI.

## AI on the Jira screens

- On the Jira screens (hours for a new subtask in `jira-subtask.js` and `jira-accept.js`, the issue summary in the detail of Requests and Workflow, the text of a log in `jira-worklog.js`): `AiJiraService` reads Jira and prepares, `AiAnswers` holds each feature's JSON schema and drops issue keys and comment labels that were not sent, and `Content/js/ai-assist.js` (`window.ToolboxAi`, loaded by `Views/Shared/_AiAssist.cshtml`) draws the one panel they all use (preview, send, answer, use, undo).
- The object is missing where AI is not allowed: page scripts check it before drawing anything, and buttons carry `ai-only` (shown while AI is on; the AI tab tells open screens through a `BroadcastChannel`).
- People are sent by their part (reporter, assignee, other), never by name.
- "Suggest hours for all" (`ai-bulk-only`) stays closed until the estimate check in the AI tab passed with the connection and model in use (`AiJiraRules.Judge`); do not open it another way.

## MCP server

- MCP server (`docs/AI_PLAN.md`, stage 4; desktop only, off by default): AI apps on this computer ask Jira through `/mcp` (`McpController`), managed in the last section of the AI connections tab (`Content/js/ai-mcp.js`).
- **Every tool only reads**; a tool that writes needs the owner's decision first.
- `McpGateMiddleware` must stay before `DesktopOwnerSignInMiddleware`, which signs every request in as the owner: it asks for the app's token (kept as a hash in `AiMcpClients`, told once), refuses any request with an `Origin`, and is the only place that sets `McpCaller`.
- The person sees no preview here, so everything a tool answers goes through `JiraReadTools.Finish` (masking), blocked projects are checked before Jira is read and again on what it answers, and people are named by their part.
- What is asked and answered is never stored or logged.
- `McpBridge` (`--mcp`) is what Claude Desktop, Codex and Claude Code start; it runs before Velopack and before any logging in `Program.cs`, because nothing but MCP messages may reach standard output.
- The protocol is written in `McpProtocol`: the official package did not build with this app on .NET 9, and what is needed is small.
- Do not add it now without a reason.

## Jira assistant

- Jira assistant (**Jira assistant** / "Trợ lý Jira", `/assistant.html`, `AiAssistantController`, `AiAssistantService`, `Views/AiAssistant/`, `Content/js/ai-assistant.js`, `Content/css/ai-assistant.css` (prefix `as-`) on top of `ai.css`, G then I, only where `AiAccess` allows AI; `docs/AI_PLAN.md`, stage 5a): questions about Jira, answered in at most six steps.
- The model gets no tools: it answers in one fixed form, either what it wants read or the answer, and Toolkit reads that itself through `JiraReadTools` (shared with the MCP server, read only).
- What was read is shown exactly as it goes out and waits for a click, unless the person turned on "send the next steps by itself"; keep that off by default.
- Every step goes through `IAiTaskService`.
- Conversations live in memory only (`AiAssistantStore`).
- Only issue keys from the question or from Jira become links; the others are pointed out.
- After a change to `Ai.Assistant.Instructions` or the tool descriptions, ask the real Codex several questions: a wording that sounds like tools makes it reach for one, and Toolkit then stops it.

## Checks

- `Infrastructure/Ai/Mcp`, `Services/Ai/Mcp` or `McpController` change: besides the tests, start the bridge once by hand (`TOOLKIT_MCP_TOKEN` set, `ToolboxWeb.Web.exe --mcp "<data folder>"`) against a desktop with sample data; only MCP messages may appear on its standard output.
- `Infrastructure/Ai`, `Services/Ai` or a masking rule change: `dotnet test tests/ToolboxWeb.Tests/ToolboxWeb.Tests.csproj` passes; a new masking rule comes with an example it masks and an ordinary text it leaves alone. After a change in `Infrastructure/Ai/Cli`, also try the real program once with made-up text: `tests/FakeCli` only plays it.
