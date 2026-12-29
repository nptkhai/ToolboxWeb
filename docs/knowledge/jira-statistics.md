---
title: "Jira: Statistics"
read_when: "changing the Statistics screen or a figure on it"
paths:
  - "src/ToolboxWeb.Web/Views/Jira/Dashboard.cshtml"
  - "src/ToolboxWeb.Web/Controllers/JiraController.cs"
  - "src/ToolboxWeb.Web/Services/JiraStatistics*.cs"
  - "src/ToolboxWeb.Web/Services/JiraPeriod.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Jira/JiraClient.Statistics.cs"
  - "src/ToolboxWeb.Web/Content/js/jira-dashboard.js"
  - "src/ToolboxWeb.Web/Content/css/jira-dashboard.css"
---

# Jira: Statistics

Also read: [jira-common](jira-common.md).

## Reading from Jira

- Statistics screen (**Statistics** / "Thống kê", `/statistics.html`, `JiraController`, `JiraStatisticsService`, `Views/Jira/Dashboard.cshtml`, `Content/js/jira-dashboard.js`, `Content/css/jira-dashboard.css` (prefix `jd-`), G then J, all three run modes; owner decisions 2026-12-25): the signed-in person's own work only, **never compared with a colleague** (so no volume score, no total of 100, no grade).
- Jira is read only by the "Sync" button (`POST /Jira/SyncDashboard`), never on opening the page, on another period or for a list; do not add an automatic sync, and do not load the catalogs script here (its first sync is automatic).
- A sync keeps the years of the shown period in `JiraStatSnapshots` (one JSON row per user, Jira address and year; on the web copy that table is in memory, so a restart empties it): it lists every key with its `updated` (`GetStatRefsAsync`), then reads only the issues that changed, with their history (`GetStatIssuesAsync`), and saves once everything was read.

## Figures

- All figures are pure functions in `Services/JiraStatistics.cs`; a figure is counted from the same rows its list shows (`Items`, `GET /Jira/DashboardItems`, read when the person opens it), and `tests/ToolboxWeb.Tests/JiraStatisticsTests.cs` checks that for every figure, so a new one gets a list and a line there.
- A log is late when it is written after the day of the work.
- "Progress" follows the team's yearly review (9 points on time, 6 for control of late work, checked against its report on 2026-12-25) on issues created in the year, in the project category `JiraStatistics.ReviewCategory` or on every project; hours always count every project.
- Reopened, returned and rejected work is only counted: the review does not publish what it costs.
- When a work item was finished comes from its status changes, because `resolutiondate` is empty on nearly every subtask of this Jira.
- A running period is compared with as much of the period before (`JiraPeriod.Before`).
- Public holidays are not known.

## Checks

- `Services/JiraStatistics*.cs` or `JiraClient.Statistics.cs` change: `dotnet test tests/ToolboxWeb.Tests/ToolboxWeb.Tests.csproj --filter "FullyQualifiedName~JiraStatistics"` passes.
