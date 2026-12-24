namespace ToolboxWeb.Web.Infrastructure.Web;

/// <summary>
/// Texts (JiraRequests.*) of the dialogs that create subtasks and log time, for the pages that use
/// them: Content/js/jira-subtask.js, jira-accept.js and jira-worklog.js read them from config.text.
/// </summary>
public static class JiraDialogTexts
{
    public static readonly string[] Create =
    [
        "Create.Title.accept", "Create.Title.redo", "Create.Title.add", "Create.RedoPrefix", "Create.NoType", "Create.FormFailed", "Create.ParentIsSubtask",
        "Create.NotAllowed", "Create.OtherRequired", "Create.ParentDue", "Create.TitleNeeded", "Create.TooMany", "Create.TitleLong", "Create.TitleTwice",
        "Create.EstimateWrong", "Create.DueWrong", "Create.WarnTaken", "Create.WarnClosed", "Create.WarnDueLater", "Create.WarnDuePast", "Create.MoveParent",
        "Create.ParentMoved", "Create.ParentNotMoved", "Create.CopiedFiles", "Create.Submit.one", "Create.Submit.many", "Create.Working", "Create.Row.wait",
        "Create.Row.running", "Create.Row.created", "Create.Row.failed", "Create.Row.unknown", "Create.NoAnswer", "Create.StartFailed", "Create.StartRetry",
        "Create.Summary", "Create.Check", "Create.Again", "Create.Close", "Create.Cancel", "Create.LeftUnknown", "Create.Titles", "Create.Type", "Create.Start"
    ];

    public static readonly string[] Accept =
    [
        "Accept.Submit", "Accept.TooMany", "Accept.TitleNeeded", "Accept.EstimateWrong", "Accept.ParentPath", "Accept.ParentStays", "Accept.ParentReading",
        "Accept.ParentMoving", "Accept.ParentMoved", "Accept.ParentNotMoved", "Accept.Summary", "Accept.Again"
    ];

    public static readonly string[] Log =
    [
        "Log.Button", "Log.TooMany", "Log.Date", "Log.Due", "Log.DueNew", "Log.Row.due", "Log.Row.notDue", "Log.Row.dueing", "Log.Quick", "Log.StartAt", "Log.TakenByLog", "Log.TakenByRow", "Log.RowTarget", "Log.Target.mixed", "Log.SubmitMoves", "Log.WarnOld", "Log.TooOldShort", "Log.Clamp", "Log.Target.none", "Log.FormFailed", "Log.DayFailed", "Log.DayReading", "Log.Day", "Log.DayOff", "Log.Facts",
        "Log.FactsNoEstimate", "Log.NoPath", "Log.Skipped", "Log.Spent", "Log.SpentExample", "Log.Start", "Log.Comment",
        "Log.Fill.left", "Log.Fill.day", "Log.Fill.worked", "Log.Share", "Log.Add", "Log.Remove", "Log.Keep", "Log.TooOld", "Log.TooOldRows",
        "Log.NextFinish", "Log.NextMove", "Log.NextParent", "Log.NextParentMove", "Log.Delete", "Log.DeleteAsk", "Log.DeleteStatus", "Log.DeleteNo",
        "Log.DeleteNoAnswer", "Log.Row.deleting", "Log.Row.deleted", "Log.DateLater", "Log.SpentWrong", "Log.SpentNeeded", "Log.CommentNeeded", "Log.StartWrong", "Log.DayFull",
        "Log.WarnOver", "Log.WarnOverHint", "Log.WarnDayOff", "Log.WarnOverlap", "Log.WarnLater", "Log.WarnEstimate", "Log.WarnNoTime", "Log.Submit",
        "Log.SubmitMove", "Log.Working", "Log.Summary", "Log.Again", "Log.NoAnswer", "Log.LeftUnknown", "Log.Row.running", "Log.Row.created", "Log.Row.failed",
        "Log.Row.moving", "Log.Row.moved", "Log.Row.notMoved", "Log.Row.notMovedYet"
    ];
}
