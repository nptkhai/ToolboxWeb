# ToolboxWeb (Toolkit)

@AGENTS.md

- `AGENTS.md`, loaded by the line above, holds the rules for every change and the map of `docs/knowledge/`. Before changing a file, read the knowledge file the map names for it. Put new rules there, not here.
- When a task touches Jira (reading data, testing an API, `JiraClient`, any Jira screen), read `docs/JIRA_API.md` first. It has the connection (environment variables, already set on the owner's workstation), ready-to-run snippets and the list of endpoints already known to work.
  - `GET` requests run without asking. Any write to Jira needs the owner's yes in chat first.
  - Never print, log or commit the token.
  - Need an endpoint that is not on the list? Test it with `GET`; when it works, add it to the list in `docs/JIRA_API.md` (section 4) in the same task, so the next session does not have to search and test again.
