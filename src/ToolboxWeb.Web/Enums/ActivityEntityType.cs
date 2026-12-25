namespace ToolboxWeb.Web.Enums;

public enum ActivityEntityType
{
    Note = 1,
    ChecklistItem = 2,
    FocusSession = 3,
    QuickLink = 4,
    PromptTemplate = 5,
    TabulatorTask = 6,
    UserProfile = 7,
    SchemaCompare = 8,
    SqlProfiler = 9,
    JiraIssue = 10,
    License = 11,
    JiraCatalog = 12,
    FileRoot = 13,
    File = 14,
    AiConnection = 15,

    /// <summary>Backups and syncing; these lines stay on the copy that wrote them.</summary>
    DataSync = 16
}
