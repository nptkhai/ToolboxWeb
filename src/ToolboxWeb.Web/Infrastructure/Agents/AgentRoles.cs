using System.Text.Json.Nodes;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <param name="Name">Its file under TASK\vai-tro, and what the main session calls it.</param>
/// <param name="Description">When the main session gives it work.</param>
/// <param name="ReadsOnly">Has no tool that writes files.</param>
public sealed record AgentRole(string Name, string Description, bool ReadsOnly);

/// <summary>
/// The roles that work under the main session of a run (the "PM"): sub-agents of Claude Code, given
/// for this run only (--agents). What each does is in the work folder, where the person can change
/// it; what it may do is decided here and by <see cref="AgentRunGuard"/>.
/// </summary>
public static class AgentRoles
{
    public const string Folder = "vai-tro";

    /// <summary>The only role that writes source.</summary>
    public const string Dev = "dev";

    public static IReadOnlyList<AgentRole> All { get; } =
    [
        new("khao-sat", "Tìm luồng xử lý trong mã nguồn của một repo. Chỉ đọc.", ReadsOnly: true),
        new(Dev, "Sửa mã nguồn đúng Scope Lock đã duyệt rồi build. Vai duy nhất được sửa mã nguồn.", ReadsOnly: false),
        new("qa", "Kiểm tra thay đổi theo từng tiêu chí với cái nhìn mới. Không sửa gì.", ReadsOnly: true),
        new("du-lieu", "Viết script SQL kiểm tra, script thay đổi và cách quay lại vào hồ sơ. Không chạy SQL.", ReadsOnly: false)
    ];

    // Its own words are the work; another level of agents would only hide who did what.
    private static readonly string[] NoAgents = ["Agent", "Task"];
    private static readonly string[] NoWriting = ["Agent", "Task", "Write", "Edit", "MultiEdit", "NotebookEdit"];

    private static string[] For(AgentWorkflow flow, int step) =>
        !flow.HasRoles ? []
        : step == flow.Code ? [Dev, "du-lieu"]
        : flow.Verify > 0 && step == flow.Verify ? ["qa"]
        : flow == AgentWorkflow.Six && step == 2 ? ["khao-sat"]
        : flow == AgentWorkflow.Three && step == 2 ? ["khao-sat", "du-lieu"]
        : [];

    /// <summary>What --agents gets for an order: the roles its step works with; null for none.</summary>
    /// <param name="words">What every role is told besides.</param>
    public static string? Json(string root, AgentWorkflow flow, string order, string? words = null)
    {
        var agents = new JsonObject();
        foreach (var role in All.Where(x => For(flow, flow.StepOf(order)).Contains(x.Name)))
        {
            agents[role.Name] = new JsonObject
            {
                ["description"] = role.Description,
                ["prompt"] = AgentTemplates.TextOf(root, $@"{AgentWorkspace.TaskFolder}\{Folder}\{role.Name}.md") + (words is null ? string.Empty : "\n\n" + words),
                ["disallowedTools"] = new JsonArray([.. (role.ReadsOnly ? NoWriting : NoAgents).Select(x => JsonValue.Create(x))]),
                // The main session waits for the slip: nobody is left at work when it ends.
                ["background"] = false
            };
        }

        return agents.Count == 0 ? null : agents.ToJsonString();
    }
}
