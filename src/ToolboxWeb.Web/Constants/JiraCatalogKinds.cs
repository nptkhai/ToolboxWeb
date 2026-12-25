namespace ToolboxWeb.Web.Constants;

/// <summary>The catalogs Toolkit keeps from Jira.</summary>
public static class JiraCatalogKinds
{
    public const string Projects = "projects";
    public const string Statuses = "statuses";
    public const string IssueTypes = "issuetypes";
    public const string SubTaskTypes = "subtasktypes";
    public const string Priorities = "priorities";
    public const string Resolutions = "resolutions";
    public const string Filters = "filters";
    public const string Users = "users";
    public const string Versions = "versions";

    /// <summary>Workflow schemes, workflows and their steps (Services/JiraWorkflowReader.cs); never in the first sync.</summary>
    public const string Workflows = "workflows";
    public const string Config = "config";

    /// <summary>Not a catalog: the user's settings, stored next to them.</summary>
    public const string Settings = "settings";

    public static readonly IReadOnlyList<string> All =
        [Projects, Statuses, IssueTypes, SubTaskTypes, Priorities, Resolutions, Filters, Users, Versions, Workflows, Config];

    /// <summary>The catalog page's groups (text key JiraCatalog.Group.*) and the catalogs in each, in the order it lists them. Every kind of <see cref="All"/> is in exactly one.</summary>
    public static readonly IReadOnlyList<(string Key, IReadOnlyList<string> Kinds)> Groups =
    [
        ("data", [Projects, Users, Filters, Versions]),
        ("issue", [Statuses, IssueTypes, SubTaskTypes, Priorities, Resolutions]),
        ("system", [Workflows, Config])
    ];

    /// <summary>What the first, automatic sync reads: everything but versions (they need chosen projects) and workflows (every project is asked).</summary>
    public static readonly IReadOnlyList<string> FirstSync =
        [Projects, Statuses, IssueTypes, SubTaskTypes, Priorities, Resolutions, Filters, Users, Config];

    public static bool IsKnown(string? kind) => kind is not null && All.Contains(kind);
}
