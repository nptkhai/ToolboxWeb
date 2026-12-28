using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.ViewModels;

/// <summary>One page of the app menu.</summary>
/// <param name="GoKey">Second key of the "G then letter" shortcut, or null.</param>
/// <param name="InSidebar">False for pages reached another way (activity, account) that the command palette still lists.</param>
/// <param name="Section">Small heading above the item in the sidebar; items next to each other with the same one stand under it together. Null in a group without sections.</param>
public sealed record AppNavItem(
    string Key,
    string Href,
    string Icon,
    string Label,
    string? GoKey,
    bool InSidebar,
    Func<string, string, bool> IsActive,
    string? Section = null);

public sealed record AppNavGroup(string Key, string Label, IReadOnlyList<AppNavItem> Items);

/// <summary>
/// The single list of the app's pages: the sidebar, the command palette (Ctrl+K) and the
/// "G then letter" shortcuts all read it, so a new screen is added here once and shows up in
/// all three. Who sees which group (Jira user, developer tools) is decided here too.
/// </summary>
public static class AppNavigation
{
    /// <param name="isJiraUser">Whether the Jira screens apply: a Jira account, or a desktop with a saved Jira connection.</param>
    /// <param name="mode">
    /// A desktop copy also lists its Settings page; the web copy, which stores nothing, lists only
    /// the Jira screens, the focus timer, the text compare and the code playground (they work in
    /// the browser alone).
    /// </param>
    /// <param name="showFiles">"Files &amp; folders": the desktop owner, or an account listed in Files:AllowedUsers / Files:AllowedJiraUsers on the IIS site (Infrastructure/Files/FilesAccess.cs).</param>
    /// <param name="showAssistant">The Jira assistant: only where AI exists (Infrastructure/Ai/AiAccess.cs).</param>
    public static IReadOnlyList<AppNavGroup> Build(IUrlHelper url, IStringLocalizer localizer, bool isJiraUser, bool showDevTools, AppMode mode = AppMode.Server, bool showFiles = false, bool showAssistant = false)
    {
        string Href(string routeName, string fallback) => url.RouteUrl(routeName) ?? fallback;
        string L(string key) => localizer[key].Value;
        static Func<string, string, bool> On(params string[] controllers) =>
            (controller, _) => controllers.Any(c => string.Equals(c, controller, StringComparison.OrdinalIgnoreCase));

        var groups = new List<AppNavGroup>();
        if (isJiraUser)
        {
            // What is opened every day first (owner decision 2026-12-25).
            var daily = L("Nav.Section.Daily");
            var follow = L("Nav.Section.Follow");
            var support = L("Nav.Section.Support");
            var assistant = new AppNavItem("jira-assistant", Href(ToolboxRouteSlugs.RouteNames.AssistantHtml, "/assistant.html"), "wand-sparkles", L("Nav.Assistant"), "i", true, On("AiAssistant"), support);
            groups.Add(new AppNavGroup("jira", L("Nav.Group.Jira"),
            [
                new("jira-worklist", Href(ToolboxRouteSlugs.RouteNames.JiraWorklistHtml, "/tasks.html"), "kanban", L("Nav.JiraWorklist"), "w", true, On("JiraToday"), daily),
                new("jira-requests", Href(ToolboxRouteSlugs.RouteNames.JiraRequestsHtml, "/requests.html"), "inbox", L("Nav.JiraRequests"), "y", true, On("JiraRequests"), daily),
                new("jira-schedule", Href(ToolboxRouteSlugs.RouteNames.JiraScheduleHtml, "/schedule.html"), "calendar", L("Nav.JiraSchedule"), "k", true, On("JiraSchedule"), daily),
                // Reads the folders of this computer, so only a desktop has it (docs/AI_WORK_PLAN.md).
                .. mode == AppMode.Desktop ? new[] { new AppNavItem("ai-work", Href(ToolboxRouteSlugs.RouteNames.AgentWorkHtml, "/ai-work.html"), "zap", L("Nav.AgentWork"), "v", true, On("AgentWork"), daily) } : [],
                new("jira-workflow", Href(ToolboxRouteSlugs.RouteNames.JiraWorkflowHtml, "/workflow.html"), "workflow", L("Nav.JiraWorkflow"), "r", true, On("JiraWorkflow"), follow),
                new("jira-tree", Href(ToolboxRouteSlugs.RouteNames.JiraTreeHtml, "/project-tree.html"), "list-tree", L("Nav.JiraTree"), "b", true, On("JiraTree"), follow),
                new("jira-dashboard", Href(ToolboxRouteSlugs.RouteNames.JiraDashboardHtml, "/statistics.html"), "gauge", L("Nav.JiraDashboard"), "j", true, On("Jira"), follow),
                .. showAssistant ? new[] { assistant } : [],
                new("jira-catalog", Href(ToolboxRouteSlugs.RouteNames.JiraCatalogHtml, "/catalogs.html"), "library", L("Nav.JiraCatalog"), "m", true, On("JiraCatalog"), support),
                // Opened from Task management and Ctrl+K, so the menu stays short.
                new("jira-search", Href(ToolboxRouteSlugs.RouteNames.JiraSearchHtml, "/search.html"), "search", L("Nav.JiraSearch"), "o", false, On("JiraSearch"))
            ]));
        }

        var textCompare = new AppNavItem("text-compare", Href(ToolboxRouteSlugs.RouteNames.TextCompareHtml, "/text-compare.html"), "file-diff", L("Nav.TextCompare"), "x", true, On("TextCompare"));
        var codePlayground = new AppNavItem("code-playground", Href(ToolboxRouteSlugs.RouteNames.CodePlaygroundHtml, "/code-playground.html"), "code-xml", L("Nav.CodePlayground"), "h", true, On("CodePlayground"));
        var focusTimer = new AppNavItem("focus-timer", Href(ToolboxRouteSlugs.RouteNames.FocusTimerHtml, "/focus-timer.html"), "timer", L("Nav.FocusTimer"), "f", true, On("FocusTimer"));
        if (mode == AppMode.Web)
        {
            groups.Add(new AppNavGroup("personal", L("Nav.Group.Personal"), [focusTimer]));
            groups.Add(new AppNavGroup("tools", L("Nav.Group.Tools"), [textCompare, codePlayground]));
            if (showDevTools)
            {
                // The Tabulator demo saves its rows in the database, so it is not on the web copy.
                var dev = DevGroup();
                groups.Add(dev with { Items = dev.Items.Where(x => x.Key != "tabulator-demo").ToList() });
            }

            return groups;
        }

        groups.Add(new AppNavGroup("personal", L("Nav.Group.Personal"),
        [
            new("dashboard", Href(ToolboxRouteSlugs.RouteNames.DashboardHtml, "/dashboard.html"), "layout-dashboard", L("Nav.Dashboard"), "d", true, On("Dashboard", "Activity")),
            new("notes", Href(ToolboxRouteSlugs.RouteNames.NotesHtml, "/notes.html"), "sticky-note", L("Nav.Notes"), "n", true, On("Notes")),
            new("checklist", Href(ToolboxRouteSlugs.RouteNames.ChecklistHtml, "/checklist.html"), "list-checks", L("Nav.Checklist"), "t", true, On("Checklist")),
            focusTimer,
            new("quick-links", Href(ToolboxRouteSlugs.RouteNames.QuickLinksHtml, "/quick-links.html"), "link", L("Nav.QuickLinks"), "l", true, On("QuickLinks")),
            new("prompts", Href(ToolboxRouteSlugs.RouteNames.PromptTemplatesHtml, "/prompt-templates.html"), "message-square-text", L("Nav.PromptTemplates"), "p", true, On("PromptTemplates")),
            new("activity", Href(ToolboxRouteSlugs.RouteNames.ActivityHtml, "/activity.html"), "activity", L("Activity.Title"), "a", false, On("Activity"))
        ]));

        var tools = new List<AppNavItem> { textCompare, codePlayground };
        if (showFiles)
        {
            tools.Add(new("files", Href(ToolboxRouteSlugs.RouteNames.FilesHtml, "/files.html"), "folder-open", L("Nav.Files"), "e", true, On("Files")));
        }

        groups.Add(new AppNavGroup("tools", L("Nav.Group.Tools"),
        [
            .. tools,
            new("schema-compare", Href(ToolboxRouteSlugs.RouteNames.SchemaCompareHtml, "/schema-compare.html"), "git-compare", L("Nav.SchemaCompare"), "s", true, On("SchemaCompare")),
            new("sql-profiler", Href(ToolboxRouteSlugs.RouteNames.SqlProfilerHtml, "/sql-profiler.html"), "database", L("Nav.SqlProfiler"), "q", true, On("SqlProfiler"))
        ]));

        if (showDevTools)
        {
            groups.Add(DevGroup());
        }

        var account = new List<AppNavItem>
        {
            new("account", url.Page("/Account/Manage/Index", new { area = "Identity" }) ?? "/Identity/Account/Manage", "user", L("Auth.ManageAccount"), null, false, (_, _) => false)
        };
        if (mode != AppMode.Web)
        {
            account.Add(new("backup-sync", Href(ToolboxRouteSlugs.RouteNames.BackupSyncHtml, "/backup-sync.html"), "refresh-cw", L("BackupSync.Title"), null, false, On("BackupSync")));
        }

        if (mode == AppMode.Desktop)
        {
            account.Add(new("settings", Href(ToolboxRouteSlugs.RouteNames.SettingsHtml, "/settings.html"), "settings", L("Settings.Title"), null, false, On("Settings")));
            account.Add(new("activate", Href(ToolboxRouteSlugs.RouteNames.ActivateHtml, "/activate.html"), "key-round", L("Activation.Title"), null, false, On("Activation")));
            account.Add(new("update", Href(ToolboxRouteSlugs.RouteNames.UpdateHtml, "/update.html"), "download", L("Update.Title"), null, false, (controller, action) => string.Equals(controller, "Desktop", StringComparison.OrdinalIgnoreCase) && string.Equals(action, "Update", StringComparison.OrdinalIgnoreCase)));
        }

        groups.Add(new AppNavGroup("account", L("Nav.Group.Account"), account));

        return groups;

        AppNavGroup DevGroup() => new AppNavGroup("dev", L("Nav.Group.Dev"),
            [
                new("components", Href(ToolboxRouteSlugs.RouteNames.ComponentsHtml, "/component.html"), "blocks", L("Nav.Components"), "c", true, On("Components", "DemoKendo", "TabulatorDemo")),
                new("kendo-demo", Href(ToolboxRouteSlugs.RouteNames.KendoDemoHtml, "/demo-kendo.html"), "layout-grid", L("Nav.KendoDemo"), null, false, On("DemoKendo")),
                new("tabulator-demo", Href(ToolboxRouteSlugs.RouteNames.TabulatorDemoHtml, "/tabulator-demo.html"), "table", L("Nav.TabulatorDemo"), null, false, On("TabulatorDemo"))
            ]);
    }
}
