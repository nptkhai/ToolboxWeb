using System.Text.Json;
using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Tests;

/// <summary>What Toolkit takes from a report of Claude Code, and what it leaves behind.</summary>
public sealed class AgentSignalTests
{
    private const string Root = @"C:\work";

    private static AgentSignal? Read(object body) => AgentSignalReader.Read(JsonSerializer.SerializeToElement(body), Root, key => key is "ABC-1" or "ABC-2");

    private static AgentSignal Tool(string name, object input, string happened = "PostToolUse") =>
        Read(new { session_id = "s", cwd = Root, hook_event_name = happened, tool_name = name, tool_input = input, tool_use_id = "t", duration_ms = 12.7, tool_response = "secret answer" })!;

    [Theory]
    [InlineData("ABC-9", "ABC-9", "1,2,3")]
    [InlineData("edu ABC-9", "ABC-9", "1,2,3")]
    [InlineData("edu,asc.web.fe ABC-9 Bước 1, 2,3", "ABC-9", "1,2,3")]
    [InlineData("  abc-9 buoc 5  ", "ABC-9", "5")]
    [InlineData("EPU01-2041 Step 2", "EPU01-2041", "2")]
    [InlineData("edu ABC-9 Bước 3 confirm", "ABC-9", "3 confirm")]
    [InlineData("ABC-9 Bước 4 APPROVE", "ABC-9", "4 approve")]
    [InlineData("edu ABC-9 Bước 1,2,3\nCâu hỏi: có đổi ABC-2 không?", "ABC-9", "1,2,3")]
    [InlineData("\n\nABC-9 Bước 1 và trả lời giúp câu này", "ABC-9", "1")]
    public void The_short_commands_of_the_workflow_name_issue_and_step(string prompt, string key, string steps) =>
        Assert.Equal(new AgentCommand(key, steps, true), AgentSignalReader.CommandOf(prompt.Normalize(System.Text.NormalizationForm.FormC), _ => false));

    [Theory]
    [InlineData("Sửa lỗi TC-02 của ABC-1 giúp tôi", "ABC-1")]
    [InlineData("ABC-1 bị lỗi gì, xem lại ABC-1", "ABC-1")]
    [InlineData("So sánh ABC-1 với ABC-2", null)]
    [InlineData("UTF-8 và SHA-256 là gì", null)]
    [InlineData("làm tiếp đi", null)]
    [InlineData("", null)]
    public void Another_text_counts_when_it_names_one_known_issue(string prompt, string? key) =>
        Assert.Equal(key is null ? null : new AgentCommand(key, null, false), AgentSignalReader.CommandOf(prompt, x => x is "ABC-1" or "ABC-2"));

    [Fact]
    public void What_the_person_typed_is_left_behind()
    {
        var signal = Read(new { session_id = "s", cwd = Root + @"\edu", hook_event_name = "UserPromptSubmit", prompt = "ABC-1 Bước 1 mật khẩu là Abc@123" })!;
        Assert.Equal(("prompt", "1", "edu", true), (signal.Kind, signal.Text, signal.Folder, signal.IsInside));
        Assert.DoesNotContain("Abc@123", JsonSerializer.Serialize(signal));
        // A background task reports in the person's place.
        Assert.Equal(string.Empty, Read(new { session_id = "s", cwd = Root, hook_event_name = "UserPromptSubmit", prompt = "<task-notification> ABC-1" })!.Kind);
    }

    [Fact]
    public void Tools_say_which_file_and_which_command_and_nothing_of_the_content()
    {
        var edit = Tool("Edit", new { file_path = @"C:\work\edu\Forms\A.cs", old_string = "secret old", new_string = "secret new" });
        Assert.Equal(("edit", @"edu\Forms\A.cs", true, 12, "t", null), (edit.Kind, edit.Text, edit.Ok, edit.DurationMs, edit.ToolUseId, edit.FolderKey));
        Assert.Equal("ABC-1", Tool("Write", new { file_path = @"C:\work\Task\issues\ABC\ABC-1\02-analysis-and-plan.md", content = "secret" }).FolderKey);
        Assert.Equal("ABC-2", Tool("Write", new { file_path = @"C:\work\TASK\ABC-2\01-requirement.md", content = "secret" }).FolderKey);
        Assert.Null(Tool("Read", new { file_path = @"C:\work\TASK\ABC-2\01-requirement.md" }).FolderKey);
        Assert.Null(Tool("Write", new { file_path = @"C:\work\TASK\ISSUE-001\01-requirement.md", content = "x" }).FolderKey);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(new[] { edit, Tool("Write", new { file_path = @"C:\work\a", content = "secret" }) }));

        var run = Tool("Bash", new { command = "sqlcmd -S db \n  \"Server=db;Database=x;User Id=sa;Password=Abc@123;\"" });
        Assert.Equal("run", run.Kind);
        Assert.DoesNotContain("Abc@123", run.Text);
        Assert.Equal(AgentSignalReader.MaxText, Tool("PowerShell", new { command = new string('x', 5000) }).Text.Length);
        Assert.Equal(("search", @"class \w+ edu\Forms"), (Tool("Grep", new { pattern = @"class \w+", path = @"C:\work\edu\Forms" }) is var grep ? (grep.Kind, grep.Text) : default));
        Assert.Equal(("web", "docs.example.com"), (Tool("WebFetch", new { url = "https://docs.example.com/a?token=1", prompt = "x" }) is var web ? (web.Kind, web.Text) : default));
        Assert.Equal(("tool", "jira: get issue"), (Tool("mcp__jira__get__issue", new { key = "ABC-1" }) is var tool ? (tool.Kind, tool.Text) : default));
    }

    [Fact]
    public void The_state_follows_the_events()
    {
        string State(string happened, object? more = null) => AgentSignalReader.Read(JsonSerializer.SerializeToElement(Merge(happened, more)), Root, _ => false)!.State;
        Assert.Equal(AgentStates.Idle, State("Stop", new { background_tasks = Array.Empty<object>() }));
        Assert.Equal(AgentStates.Background, State("Stop", new { background_tasks = new[] { new { id = "b" } } }));
        Assert.Equal(AgentStates.Failed, State("StopFailure", new { error = "rate_limit" }));
        Assert.Equal(AgentStates.Stopped, State("Interrupt", new { source = "user" }));
        Assert.Equal(AgentStates.Ended, State("SessionEnd", new { reason = "other" }));
        Assert.Null(Read(new { session_id = "s", hook_event_name = "SessionStart" }));
        Assert.Null(Read(new { hook_event_name = "Stop" }));

        var ask = Tool("AskUserQuestion", new { questions = new[] { new { question = "Chọn cách nào?", header = "Cách" }, new { question = "Trường nào?", header = "Trường" } } }, "PreToolUse");
        Assert.Equal(("ask", "start", AgentStates.Asking, "Chọn cách nào?\nTrường nào?", string.Empty), (ask.Kind, ask.Phase, ask.State, ask.Said, ask.Text));
        Assert.Equal((AgentStates.Running, null), (Tool("AskUserQuestion", new { questions = new[] { new { question = "Chọn?" } } }) is var answered ? (answered.State, answered.Said) : default));
        var wants = Tool("Bash", new { command = "git push" }, "PermissionRequest");
        Assert.Equal(("permission", AgentStates.Permission, "Bash", "git push"), (wants.Kind, wants.State, wants.Reason, wants.Said));

        var failed = Read(new { session_id = "s", cwd = Root, hook_event_name = "PostToolUseFailure", tool_name = "Bash", tool_input = new { command = "build" }, tool_use_id = "t", error = "Exit code 3\nsecret output" })!;
        Assert.Equal((false, "3", AgentStates.Running), (failed.Ok, failed.Reason, failed.State));
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(failed));
    }

    private static Dictionary<string, object?> Merge(string happened, object? more)
    {
        var body = new Dictionary<string, object?> { ["session_id"] = "s", ["cwd"] = Root, ["hook_event_name"] = happened };
        foreach (var property in more?.GetType().GetProperties() ?? [])
        {
            body[property.Name] = property.GetValue(more);
        }

        return body;
    }

    [Theory]
    [InlineData(@"C:\work", true)]
    [InlineData(@"C:\work\edu", true)]
    [InlineData(@"C:\work2\edu", false)]
    [InlineData(@"C:\work\..\other", false)]
    [InlineData("work", false)]
    [InlineData("", false)]
    public void Only_sessions_of_the_work_folder_are_inside(string cwd, bool inside) => Assert.Equal(inside, Read(new { session_id = "s", cwd, hook_event_name = "Stop" })!.IsInside);
}
