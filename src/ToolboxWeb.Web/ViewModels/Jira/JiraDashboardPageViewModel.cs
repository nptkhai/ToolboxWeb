namespace ToolboxWeb.Web.ViewModels.Jira;

public sealed class JiraDashboardPageViewModel
{
    public JiraSessionSummaryViewModel Session { get; init; } = new();
    public JiraStatisticsViewModel Statistics { get; init; } = new();
}
