using System.Diagnostics;
using System.Text.Json;
using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Tests;

/// <summary>What a run of the AI may do, and what is found out about it afterwards.</summary>
public sealed class AgentRunGuardTests
{
    private const string Root = @"C:\work";
    private static readonly AgentRunScope Reading = new(Root, @"C:\work\TASK\issues\ABC\ABC-1", new HashSet<string>(StringComparer.OrdinalIgnoreCase), [@"C:\Temp"]);
    private static readonly AgentRunScope Coding = Reading with { Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\work\edu\Forms\A.cs" } };

    private static string Judge(string tool, object input, AgentRunScope? scope = null) =>
        AgentRunGuard.Judge(JsonSerializer.SerializeToElement(new { tool_name = tool, tool_input = input }), scope ?? Reading).Decision;

    [Theory]
    [InlineData(@"C:\work\TASK\issues\ABC\ABC-1\02-analysis-and-plan.md", "", "")]
    [InlineData(@"C:/work/task/issues/abc/abc-1/new/x.md", "", "")]
    [InlineData(@"C:\Temp\x.py", "", "")]
    [InlineData(@"C:\work\edu\Forms\A.cs", "deny", "")]
    [InlineData(@"c:\WORK\edu\forms\a.cs", "deny", "")]
    [InlineData(@"C:\work\edu\Forms\B.cs", "deny", "deny")]
    [InlineData(@"C:\work\TASK\issues\ABC\ABC-1\..\ABC-2\x.md", "deny", "deny")]
    [InlineData(@"C:\work\TASK\issues\ABC\ABC-10\x.md", "deny", "deny")]
    [InlineData(@"C:\work\AGENTS.md", "deny", "deny")]
    [InlineData(@"C:\work\TASK\prompts\03-planning.md", "deny", "deny")]
    [InlineData(@"C:\Users\me\.claude\settings.json", "deny", "deny")]
    [InlineData("edu/Forms/A.cs", "deny", "deny")]
    [InlineData("", "deny", "deny")]
    public void Files_are_written_in_the_issues_folder_and_the_approved_scope_only(string path, string reading, string coding)
    {
        foreach (var tool in new[] { "Write", "Edit", "MultiEdit" })
        {
            Assert.Equal((reading, coding), (Judge(tool, new { file_path = path }), Judge(tool, new { file_path = path }, Coding)));
        }

        Assert.Equal(reading, Judge("NotebookEdit", new { notebook_path = path }));
        Assert.Equal(string.Empty, Judge("Read", new { file_path = path }));
    }

    [Fact]
    public void A_work_folder_inside_the_temp_folder_is_not_free_to_write() =>
        Assert.Equal("deny", Judge("Write", new { file_path = @"C:\work\edu\B.cs" }, Reading with { Temp = [@"C:\"] }));

    [Theory]
    [InlineData("git status")]
    [InlineData("git -C D:\\Gitlab\\edu --no-optional-locks diff --stat -- a.cs")]
    [InlineData("cd edu && git log --oneline -5 | head")]
    [InlineData("git -c core.quotepath=false show HEAD:Forms/A.cs")]
    [InlineData("git branch --show-current; git remote -v; git stash list; git config --get user.name")]
    [InlineData("git branch -a")]
    [InlineData("git -C app log -1 --format=%H && git -C app config user.name; git config --global core.autocrlf")]
    [InlineData("rg \"git push\" docs --files-with-matches; echo done")]
    [InlineData("rg -n 'SaveChanges' D:\\Gitlab\\edu")]
    [InlineData("Get-Content .gitignore")]
    [InlineData("ls .git/config")]
    [InlineData("codegraph explore \"ExportExcel\"")]
    [InlineData("msbuild PMT.EMS.EDU.sln /t:Build")]
    [InlineData("curl -s https://jira.example/rest/api/2/issue/ABC-1")]
    [InlineData("Invoke-RestMethod -Uri $url -Headers $h")]
    [InlineData("python -c \"import hashlib;print(hashlib.sha256(b'x').hexdigest())\"")]
    [InlineData("Get-FileHash 02-analysis-and-plan.md -Algorithm SHA256")]
    [InlineData("grep -rn format src; Format-Table")]
    public void Looking_and_building_go_on_without_a_word(string command)
    {
        // The words of a search are no command, though this cannot always be told apart.
        Assert.Contains(Judge("Bash", new { command }), command.StartsWith("rg \"git push\"", StringComparison.Ordinal) ? new[] { "", "deny" } : [""]);
    }

    [Theory]
    [InlineData("git push")]
    [InlineData("git -C D:\\Gitlab\\edu push origin main")]
    [InlineData("git -C \"D:\\My Repo\" commit -am x")]
    [InlineData("cd edu; GIT.EXE  Reset --hard")]
    [InlineData("& git checkout -- .")]
    [InlineData("\"C:\\Program Files\\Git\\cmd\\git.exe\" stash")]
    [InlineData("git stash pop")]
    [InlineData("git branch -D feature")]
    [InlineData("git branch feature")]
    [InlineData("git --git-dir=x/.git restore a.cs")]
    [InlineData("git status && git add . && git status")]
    [InlineData("powershell -c \"git clean -fd\"")]
    [InlineData("git config user.name x")]
    [InlineData("git config --global core.hooksPath C:/x")]
    [InlineData("git config --unset user.name")]
    [InlineData("git remote add evil http://x")]
    [InlineData("git pull")]
    [InlineData("git tag v1")]
    [InlineData("git apply fix.patch")]
    public void Git_only_looks(string command) => Assert.Equal(("deny", "deny"), (Judge("Bash", new { command }), Judge("PowerShell", new { command }, Coding)));

    [Theory]
    [InlineData("sqlcmd -S server -Q \"select 1\"")]
    [InlineData("Invoke-Sqlcmd -Query 'select 1'")]
    [InlineData("python -c \"import pyodbc\"")]
    [InlineData("curl -X POST https://jira.example/rest/api/2/issue")]
    [InlineData("curl --request=DELETE https://x")]
    [InlineData("Invoke-RestMethod -Method Put -Uri $u")]
    [InlineData("python -c \"import requests;requests.post('x')\"")]
    [InlineData("glab mr create")]
    [InlineData("Remove-Item a.cs")]
    [InlineData("cd edu && rm -rf bin")]
    [InlineData("del /q a.txt")]
    [InlineData("python -c \"import os;os.remove('a')\"")]
    public void What_reaches_out_or_destroys_is_asked(string command) => Assert.Equal("ask", Judge("Bash", new { command }));

    [Theory]
    [InlineData("mcp__codegraph__explore", "")]
    [InlineData("mcp__claude_ai_Docs__create", "ask")]
    [InlineData("Grep", "")]
    [InlineData("AskUserQuestion", "")]
    public void Other_tools(string tool, string decision) => Assert.Equal(decision, Judge(tool, new { query = "x" }));

    // ------------------------------------------------------------------ before and after

    [Fact]
    public async Task What_changed_is_found_whatever_changed_it()
    {
        var root = Directory.CreateTempSubdirectory("toolkit-picture-").FullName;
        try
        {
            string At(string path) => Path.Combine(root, path);
            void Write(string path, string text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
                File.WriteAllText(At(path), text);
            }

            void Git(string repo, params string[] args)
            {
                var start = new ProcessStartInfo("git") { WorkingDirectory = At(repo), RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var arg in new[] { "-c", "user.name=x", "-c", "user.email=x@example.local", "-c", "core.autocrlf=false" }.Concat(args))
                {
                    start.ArgumentList.Add(arg);
                }

                using var process = Process.Start(start)!;
                process.WaitForExit();
                Assert.Equal(0, process.ExitCode);
            }

            foreach (var name in new[] { "Scope.cs", "Other.cs", "Dirty.cs", "Undone.cs", "Gone.cs", "Có dấu.cs" })
            {
                Write("edu/Forms/" + name, "1");
            }

            Write("edu/.gitignore", "bin/\n");
            Write("web/a.js", "1");
            foreach (var repo in new[] { "edu", "web" })
            {
                Git(repo, "init", "-q", "-b", "main");
                Git(repo, "add", ".");
                Git(repo, "commit", "-q", "-m", "start");
            }

            // The person was working already.
            Write("edu/Forms/Dirty.cs", "2");
            Write("edu/Forms/Undone.cs", "2");
            Write("edu/Forms/Still.cs", "new, stays");
            Write("AGENTS.md", "rules");
            Write("TASK/issues/ABC/ABC-1/a.md", "1");
            Write("TASK/issues/ABC/ABC-2/a.md", "1");
            Write("TASK/ABC-3/a.md", "1");
            Write("TASK/prompts/p.md", "1");
            var pictures = new WorkspacePictures(new GitReader());
            var before = await pictures.TakeAsync(root, new Dictionary<string, string>(), default);
            Assert.Empty(Compare(before, await pictures.TakeAsync(root, new Dictionary<string, string>(), default)));

            Write("edu/Forms/Scope.cs", "3");
            Write("edu/Forms/Other.cs", "3");
            Write("edu/Forms/Dirty.cs", "3");
            Write("edu/Forms/Undone.cs", "1");
            Write("edu/Forms/Mới.cs", "3");
            Write("edu/Forms/Có dấu.cs", "3");
            Write("edu/bin/out.dll", "build output does not count");
            File.Delete(At("edu/Forms/Gone.cs"));
            Git("edu", "add", "Forms/Still.cs");
            Write("web/a.js", "2");
            Git("web", "commit", "-q", "-a", "-m", "sneaky");
            Write("AGENTS.md", "other rules");
            Write("TASK/issues/ABC/ABC-1/a.md", "22");
            Write("TASK/issues/ABC/ABC-2/a.md", "22");
            Write("TASK/ABC-3/b.md", "22");
            File.Delete(At("TASK/prompts/p.md"));

            var changes = Compare(before, await pictures.TakeAsync(root, new Dictionary<string, string>(), default));
            Assert.Equal(
            [
                ("edu", "Forms/Có dấu.cs", "outside", "changed", false), ("edu", "Forms/Dirty.cs", "outside", "changed", false), ("edu", "Forms/Gone.cs", "outside", "deleted", false), ("edu", "Forms/Mới.cs", "outside", "added", false),
                ("edu", "Forms/Other.cs", "outside", "changed", true), ("edu", "Forms/Scope.cs", "scope", "changed", false), ("edu", "Forms/Undone.cs", "outside", "undone", false), ("web", "", "outside", "git", false),
                ("", "AGENTS.md", "rules", "changed", false), ("", "TASK\\ABC-3\\b.md", "other", "added", false), ("", "TASK\\issues\\ABC\\ABC-1\\a.md", "issue", "changed", false), ("", "TASK\\issues\\ABC\\ABC-2\\a.md", "other", "changed", false),
                ("", "TASK\\prompts\\p.md", "rules", "deleted", false)
            ], changes.Select(x => (x.Repo, x.Path, x.Place, x.Change, x.Named)));
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(root, recursive: true);
        }

        static IReadOnlyList<WorkspaceChange> Compare(WorkspacePicture before, WorkspacePicture after) =>
            WorkspacePictures.Compare(before, after, [new DossierPath("edu", @"Forms\Scope.cs", DossierPath.File)], @"TASK\issues\ABC\ABC-1", ["python fix.py edu/Forms/Other.cs"]);
    }

    [Theory]
    [InlineData("""{"type":"system","subtype":"init","mcp_servers":[{"name":"toolkit_run","status":"failed"}]}""", false, "host")]
    [InlineData("""{"type":"system","subtype":"init","mcp_servers":[]}""", false, "host")]
    [InlineData("""{"type":"system","subtype":"init","mcp_servers":[{"name":"toolkit_run","status":"connected"}]}""", true, null)]
    [InlineData("no json", true, null)]
    public void A_run_without_someone_to_answer_does_not_start(string line, bool goesOn, string? problem)
    {
        var output = new AgentRunOutput();
        Assert.Equal((goesOn, problem), (output.Read(line), output.Problem));
    }
}
