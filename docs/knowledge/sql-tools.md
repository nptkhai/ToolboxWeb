---
title: "SQL Server tools"
read_when: "changing Schema compare, SQL capture or a SQL Server connection form"
paths:
  - "src/ToolboxWeb.Web/Views/SchemaCompare/**"
  - "src/ToolboxWeb.Web/Views/SqlProfiler/**"
  - "src/ToolboxWeb.Web/Views/Shared/_SqlConnectionForm.cshtml"
  - "src/ToolboxWeb.Web/Controllers/SchemaCompareController.cs"
  - "src/ToolboxWeb.Web/Controllers/SqlProfilerController.cs"
  - "src/ToolboxWeb.Web/Services/SchemaCompare*.cs"
  - "src/ToolboxWeb.Web/Services/SqlProfiler*.cs"
  - "src/ToolboxWeb.Web/Services/DacFxSchemaCompareService.cs"
  - "src/ToolboxWeb.Web/Infrastructure/DacFx/**"
  - "src/ToolboxWeb.Web/Infrastructure/SqlSchema/**"
  - "src/ToolboxWeb.Web/Infrastructure/SqlProfiler/**"
  - "src/ToolboxWeb.Web/Content/js/schema-compare.js"
  - "src/ToolboxWeb.Web/Content/js/sql-*.js"
---

# SQL Server tools

Also read: [ui](ui.md), [run-modes](run-modes.md).

## Connection form

- SQL Server connection forms use `Views/Shared/_SqlConnectionForm.cshtml` with `SqlConnectionFormViewModel` and `Content/js/sql-connection.js` (`ToolboxSqlConnection.init(panel, options)`; `read`, `set`, `test`, `setStatus`, `status`, `remember`, `databases`, `setDatabases`).
- Pages add their own rules through `onTested`, `onChange`, and `beforeTest` instead of copying the form.
- `recent: true` turns on the shared "Recent" menu (`toolbox.sqlConnection.recent.v1`, never the password).
- "Trust the server certificate" is off by default and shows a warning when ticked; keep it that way.
- Schema compare locks Compare until both sides passed a test; a page that writes to SQL Server confirms in a modal that names the statements.
