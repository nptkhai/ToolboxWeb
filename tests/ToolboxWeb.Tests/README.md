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
- `AiAssistantTests`: the Jira assistant from question to answer with a scripted AI: what is shown is what is sent, steps, limits, blocked projects, unknown issue keys.
- `McpBridgeTests`: the `--mcp` bridge against a small server on this computer: closed Toolkit, refusals, cancelling.
- `AiSourceFinderTests`: which pieces of source code are picked, and which files are never read.

Still worth adding: user isolation and CRUD of the other services, controller redirects and validation.
