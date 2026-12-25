namespace ToolboxWeb.Web.Constants;

/// <summary>What is kept in step between the IIS site and a desktop, and what a backup holds (docs/BACKUP_SYNC.md).</summary>
public static class SyncKinds
{
    public const string Note = "note";
    public const string Todo = "todo";
    public const string Focus = "focus";
    public const string Link = "link";
    public const string Prompt = "prompt";
    public const string Avatar = "avatar";

    /// <summary>The person's choices in Catalogs, one item per Jira address; never what was read from Jira.</summary>
    public const string JiraSettings = "jira";

    /// <summary>The rules for using AI that make sense on every computer; never a key, a folder or the switch itself.</summary>
    public const string AiRules = "ai";
    public const string Activity = "activity";

    /// <summary>In the order they are written: a to-do before the focus sessions that name it.</summary>
    public static readonly IReadOnlyList<string> All = [Note, Todo, Focus, Link, Prompt, Avatar, JiraSettings, AiRules, Activity];

    public static bool IsKnown(string? kind) => kind is not null && All.Contains(kind);

    /// <summary>Missing on one side never means "deleted": nobody can delete these by themselves.</summary>
    public static bool NeverDeleted(string kind) => kind is JiraSettings or AiRules or Activity;
}

/// <summary>What the site can ask a linked desktop to do.</summary>
public static class SyncRequestKinds
{
    /// <summary>Take the account's data from the site.</summary>
    public const string Pull = "pull";

    /// <summary>Sync both ways.</summary>
    public const string Both = "both";

    /// <summary>Offer a backup; the person applies it on the desktop.</summary>
    public const string Backup = "backup";

    public static bool IsKnown(string? kind) => kind is Pull or Both or Backup;
}

/// <summary>What came of a <see cref="Domain.SyncRequest"/>.</summary>
public static class SyncOutcomes
{
    public const string Done = "done";

    /// <summary>The desktop shows what would change and waits for the person.</summary>
    public const string Review = "review";
    public const string Dismissed = "dismissed";
    public const string Failed = "failed";

    public static bool IsKnown(string? outcome) => outcome is Done or Review or Dismissed or Failed;
}
