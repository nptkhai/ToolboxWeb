namespace ToolboxWeb.Web.ViewModels.Jira;

public class JiraOptions
{
    public string DefaultBaseUrl { get; set; } = "https://task.ascvn.com.vn";
    /// <summary>
    /// Desktop only: how often its saved Jira connection is reopened in the background (no one is
    /// signed out). The IIS site and the web copy keep a Jira sign-in without a time limit.
    /// </summary>
    public int SessionTimeoutHours { get; set; } = 4;
}
