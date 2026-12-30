using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Files;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.Services.Files;
using ToolboxWeb.Web.ViewModels.Agents;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services.Agents;

/// <summary>
/// The AI work screen: the issues an AI agent works on in the person's workspace, read from the
/// files of the workflow (docs/AI_WORK_PLAN.md). It writes only what the person says
/// on the screen: their answer to a decision and the result of a test they ran, each into its own
/// cells and after a copy of the file (<see cref="DossierStore"/>). Which folder the workspace is
/// stands in the person's own AI rules.
/// </summary>
public interface IAgentWorkService
{
    Task<string?> GetWorkspaceAsync(CancellationToken cancellationToken = default);

    /// <summary>What a folder has of what the workflow needs. Writes nothing.</summary>
    AgentWorkCheck Check(string? path);

    Task<AgentWorkCheck> SaveWorkspaceAsync(string? path, CancellationToken cancellationToken = default);

    Task<string?> PickFolderAsync(string? startFolder);

    /// <summary>The files a folder lacks of what the workflows need, with their texts. Writes nothing.</summary>
    IReadOnlyList<AgentTemplate> GetMissing(string? path);

    /// <summary>Writes the missing files of the picked groups; what is there stays as it is.</summary>
    AgentWorkCheck CreateMissing(AgentWorkCreateRequest? request);

    /// <param name="stamp">What the page has: the rows come only when something changed since.</param>
    Task<AgentWorkList> ListAsync(string? stamp, CancellationToken cancellationToken = default);

    Task<AgentWorkDetail> GetAsync(string? key, CancellationToken cancellationToken = default);

    Task<AgentWorkText> ReadFileAsync(string? key, string? name, CancellationToken cancellationToken = default);

    /// <summary>What git has of the issue in each of its repositories: open changes in its files and its commits.</summary>
    Task<IReadOnlyList<AgentWorkRepo>> GetChangesAsync(string? key, CancellationToken cancellationToken = default);

    /// <summary>Puts files of the person (results of a script, pictures) into the issue's attachments folder.</summary>
    /// <returns>The names they got.</returns>
    Task<IReadOnlyList<string>> AttachAsync(string? key, IReadOnlyList<IFormFile> files, CancellationToken cancellationToken = default);

    /// <summary>The full path of a picture in the attachments folder.</summary>
    Task<string> PictureAsync(string? key, string? name, CancellationToken cancellationToken = default);

    /// <summary>Writes the answers into the decisions of an issue, all or none.</summary>
    /// <param name="write">False only tells which lines would change.</param>
    Task<IReadOnlyList<DossierEdit>> AnswerAsync(AgentWorkAnswersRequest? request, bool write, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DossierEdit>> SaveResultAsync(AgentWorkResultRequest? request, CancellationToken cancellationToken = default);

    /// <summary>Whether Claude Code reports to this copy, and what connecting would add to its settings.</summary>
    Task<AgentWorkHook> GetHookAsync(CancellationToken cancellationToken = default);

    Task<AgentWorkHook> ChangeHookAsync(AgentWorkHookRequest? request, CancellationToken cancellationToken = default);

    Task<AgentWorkHook> SetNotifyAsync(bool on, CancellationToken cancellationToken = default);

    /// <summary>Puts back a file as it was before Toolkit wrote into it.</summary>
    Task RestoreAsync(AgentWorkRestoreRequest? request, CancellationToken cancellationToken = default);
}

public sealed class AgentWorkService(
    IAiConnectionService rules,
    AiAccess access,
    AgentWorkspace workspace,
    DossierStore store,
    AgentHookSetup hooks,
    IGitReader git,
    IStringLocalizer<SharedResource> localizer) : IAgentWorkService
{
    public const string AttachmentsFolder = "attachments";
    public const int MaxAttachment = 25_000_000;
    public const int MaxAttachments = 10;

    // Nothing that runs with a double click: the folder is for results and pictures.
    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".com", ".scr", ".msi", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".jse", ".wsf", ".hta", ".lnk", ".reg", ".jar" };

    /// <summary>The most issues asked from Jira in one query.</summary>
    internal const int JiraPage = 100;

    private const int MaxTextBytes = 2_000_000;
    private const int MaxPaths = 150;
    private const int MaxAnswers = 200;
    private const int MaxNote = 4000;

    /// <summary>What the workflow looks for in a note that says a decision does not apply (03-planning.md).</summary>
    private const string NotApplicable = "Không áp dụng: ";

    public async Task<string?> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
        access.IsLocalAllowed && (await rules.GetRulesAsync(cancellationToken)).AgentWorkspace is { } path && Directory.Exists(path) ? path : null;

    public AgentWorkCheck Check(string? path)
    {
        var root = access.IsLocalAllowed ? AgentWorkspace.Normalize(path) : null;
        return root is null ? throw Fail("AgentWork.Error.Folder") : new AgentWorkCheck(root, workspace.Check(root));
    }

    public async Task<AgentWorkCheck> SaveWorkspaceAsync(string? path, CancellationToken cancellationToken = default)
    {
        var check = Check(path);
        if (check.Items.First(x => x.Name == "issues").State == "missing")
        {
            throw Fail("AgentWork.Error.NoIssues");
        }

        var saved = await rules.GetRulesAsync(cancellationToken);
        saved.AgentWorkspace = check.Workspace;
        await rules.SaveRulesAsync(saved, cancellationToken);
        return check;
    }

    public async Task<string?> PickFolderAsync(string? startFolder) =>
        access.IsLocalAllowed && OperatingSystem.IsWindows() ? await WindowsShell.PickFolderAsync(localizer["AgentWork.Setup.Pick"].Value, startFolder) : null;

    public IReadOnlyList<AgentTemplate> GetMissing(string? path) => AgentTemplates.Missing(Check(path).Workspace);

    public AgentWorkCheck CreateMissing(AgentWorkCreateRequest? request)
    {
        var root = Check(request?.Path).Workspace;
        AgentTemplates.Create(root, request?.Groups ?? []);
        return Check(root);
    }

    public async Task<AgentWorkList> ListAsync(string? stamp, CancellationToken cancellationToken = default)
    {
        var content = workspace.Read(await RootAsync(cancellationToken));
        return new AgentWorkList(content.Stamp, content.Stamp == stamp ? null : content.Entries.Select(Row).ToList(), content.Skipped);
    }

    public async Task<AgentWorkDetail> GetAsync(string? key, CancellationToken cancellationToken = default)
    {
        var (root, entry, content) = await FindAsync(key, cancellationToken);
        var files = new DirectoryInfo(entry.Folder).EnumerateFiles()
            .Where(x => !x.Attributes.HasFlag(FileAttributes.Hidden))
            .OrderBy(x => x.Name, NaturalComparer.Instance)
            .Select(x => new AgentWorkFile(x.Name, x.Length, x.LastWriteTimeUtc, x.Length <= MaxTextBytes && IsText(x.Name)))
            .ToList();
        var attachments = new DirectoryInfo(Path.Combine(entry.Folder, AttachmentsFolder));
        var checks = files.Where(x => x.Readable && SqlScriptCheck.IsCheck(x.Name)).Select(x => new AgentWorkScript(x.Name, SqlScriptCheck.Writes(TextFileCodec.Decode(File.ReadAllBytes(Path.Combine(entry.Folder, x.Name))).Text))).ToList();
        return new AgentWorkDetail(Row(entry), entry.Folder, Path.GetRelativePath(root, entry.Folder), entry.Dossier, files, Shared(entry, content), entry.Versions, store.List(entry.Folder, entry.Versions),
            attachments.Exists ? attachments.EnumerateFiles().OrderByDescending(x => x.LastWriteTimeUtc).Select(x => new AgentWorkFile(x.Name, x.Length, x.LastWriteTimeUtc, IsPicture(x.Name))).ToList() : [], checks);
    }

    public async Task<AgentWorkText> ReadFileAsync(string? key, string? name, CancellationToken cancellationToken = default)
    {
        var (_, entry, _) = await FindAsync(key, cancellationToken);
        // Files right in the issue's folder only.
        if (!FilePathGuard.IsValidName(name) || !IsText(name!) || FilePathGuard.Resolve(entry.Folder, name) is not { } path || !File.Exists(path) || new FileInfo(path).Length > MaxTextBytes)
        {
            throw Fail("AgentWork.Error.File");
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, cancellationToken);
        return new AgentWorkText(name!, TextFileCodec.Decode(memory.ToArray()).Text);
    }

    public async Task<IReadOnlyList<string>> AttachAsync(string? key, IReadOnlyList<IFormFile> files, CancellationToken cancellationToken = default)
    {
        var entry = await WritableAsync(key, cancellationToken);
        if (files.Count is 0 or > MaxAttachments || files.Any(x => x.Length is 0 or > MaxAttachment || !FilePathGuard.IsValidName(Path.GetFileName(x.FileName)) || Programs.Contains(Path.GetExtension(x.FileName))))
        {
            throw Fail("AgentWork.Error.Attach", MaxAttachments, MaxAttachment / 1_000_000);
        }

        var folder = Directory.CreateDirectory(Path.Combine(entry.Folder, AttachmentsFolder)).FullName;
        var written = new List<string>();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file.FileName);
            for (var n = 2; File.Exists(Path.Combine(folder, name)); n++)
            {
                name = $"{Path.GetFileNameWithoutExtension(file.FileName)} ({n}){Path.GetExtension(file.FileName)}";
            }

            // What is there stays, also when two arrive at once.
            await using var target = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await file.CopyToAsync(target, cancellationToken);
            written.Add(name);
        }

        return written;
    }

    public async Task<string> PictureAsync(string? key, string? name, CancellationToken cancellationToken = default)
    {
        var (_, entry, _) = await FindAsync(key, cancellationToken);
        return FilePathGuard.IsValidName(name) && IsPicture(name!) && FilePathGuard.Resolve(Path.Combine(entry.Folder, AttachmentsFolder), name) is { } path && File.Exists(path) ? path : throw Fail("AgentWork.Error.File");
    }

    public async Task<IReadOnlyList<AgentWorkRepo>> GetChangesAsync(string? key, CancellationToken cancellationToken = default)
    {
        var (root, entry, content) = await FindAsync(key, cancellationToken);
        var dossier = entry.Dossier;
        var named = dossier.Scope.Concat(dossier.Changed).Where(x => x.Kind == DossierPath.File).ToList();
        var here = AgentWorkspace.PlacesOf(root).Repos;
        var repos = dossier.Sources.Concat(named.Select(x => x.Repo).Where(x => x.Length > 0)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var shared = Shared(entry, content);
        try
        {
            return await Task.WhenAll(repos.Select(async name =>
            {
                if (here.FirstOrDefault(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } repo)
                {
                    return new AgentWorkRepo(name, null, [], []);
                }

                // A path without a repository may be in any of them; git leaves out what it does not know.
                var files = named.Where(x => x.Repo.Length == 0 || x.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase)).Select(x => x.Path).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxPaths).ToList();
                // What is open is in the issue's own copy while there is one; what is committed is in the person's.
                var isOwn = GitWorktrees.Exists(root, dossier.Key, repo);
                var changes = await git.ReadAsync(Path.Combine(root, repo), isOwn ? [] : files, dossier.Key, cancellationToken);
                if (isOwn)
                {
                    changes = changes with { Files = (await git.ReadAsync(GitWorktrees.FolderOf(root, dossier.Key, repo), files, dossier.Key, cancellationToken)).Files };
                }

                AgentWorkChange Change(GitFile file) => new(file, dossier.Scope.Count == 0 ? null : dossier.Scope.Any(x => IsSame(x, repo, file.Path)), shared.FirstOrDefault(x => IsSame(new DossierPath(x.Repo, x.Path, DossierPath.File), repo, file.Path))?.Keys ?? []);
                return new AgentWorkRepo(repo, changes.Branch, changes.Files.Select(Change).ToList(), changes.Commits.Select(x => new AgentWorkCommit(x.Hash, x.At, x.Subject, x.Files.Select(Change).ToList())).ToList(), isOwn);
            }));
        }
        catch (AiException)
        {
            throw Fail("AgentWork.Error.Git");
        }
    }

    public async Task<IReadOnlyList<DossierEdit>> AnswerAsync(AgentWorkAnswersRequest? request, bool write, CancellationToken cancellationToken = default)
    {
        if (request?.Answers is not { Count: > 0 and <= MaxAnswers } given)
        {
            throw Fail("AgentWork.Error.Write.Changed");
        }

        var answers = given.Select(AnswerOf).ToList();
        return await WriteAsync(request.Key, DossierReader.PlanFile, request.Version, write, text => DossierWriter.Answer(text, answers), cancellationToken);
    }

    public async Task<IReadOnlyList<DossierEdit>> SaveResultAsync(AgentWorkResultRequest? request, CancellationToken cancellationToken = default)
    {
        var id = request?.Id ?? string.Empty;
        var note = NoteOf(request?.Note, id);
        if (request is not { Passed: true } && note.Length == 0)
        {
            throw Fail("AgentWork.Error.Write.Reason", id);
        }

        var result = new DossierResult(id, request!.Line, request.Passed, note);
        return await WriteAsync(request.Key, DossierReader.TestsFile, request.Version, write: true, text => DossierWriter.Result(text, result, DateTime.Now), cancellationToken);
    }

    public async Task RestoreAsync(AgentWorkRestoreRequest? request, CancellationToken cancellationToken = default)
    {
        var entry = await WritableAsync(request?.Key, cancellationToken);
        try
        {
            await store.RestoreAsync(entry.Folder, request?.Name ?? string.Empty, request?.Version, cancellationToken);
        }
        catch (DossierWriteException ex)
        {
            throw Fail("AgentWork.Error.Write." + ex.Problem, ex.Id);
        }
    }

    public async Task<AgentWorkHook> GetHookAsync(CancellationToken cancellationToken = default)
    {
        await RootAsync(cancellationToken);
        return new AgentWorkHook(hooks.Read(), (await rules.GetRulesAsync(cancellationToken)).AgentNotify);
    }

    public async Task<AgentWorkHook> ChangeHookAsync(AgentWorkHookRequest? request, CancellationToken cancellationToken = default)
    {
        await RootAsync(cancellationToken);
        return hooks.Change(request?.Connect == true, request?.Version) ? await GetHookAsync(cancellationToken) : throw Fail("AgentWork.Error.Hook");
    }

    public async Task<AgentWorkHook> SetNotifyAsync(bool on, CancellationToken cancellationToken = default)
    {
        var saved = await rules.GetRulesAsync(cancellationToken);
        saved.AgentNotify = on;
        await rules.SaveRulesAsync(saved, cancellationToken);
        return await GetHookAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<DossierEdit>> WriteAsync(string? key, string file, string? version, bool write, Func<string, (string Text, IReadOnlyList<DossierEdit> Edits)> change, CancellationToken cancellationToken)
    {
        var entry = await WritableAsync(key, cancellationToken);
        IReadOnlyList<DossierEdit> edits = [];
        try
        {
            await store.ChangeAsync(entry.Folder, file, version, text =>
            {
                (var changed, edits) = change(text);
                return write ? changed : text;
            }, cancellationToken);
            return edits;
        }
        catch (DossierWriteException ex)
        {
            throw Fail("AgentWork.Error.Write." + ex.Problem, ex.Id);
        }
    }

    // The workflow stops when an issue has two folders: which one is right is for the person to say first.
    private async Task<DossierEntry> WritableAsync(string? key, CancellationToken cancellationToken)
    {
        var (_, entry, _) = await FindAsync(key, cancellationToken);
        return entry.Dossier.Problems.Contains("twoFolders") ? throw Fail("AgentWork.Error.Write.TwoFolders") : entry;
    }

    private DossierAnswer AnswerOf(AgentWorkAnswer answer)
    {
        var id = answer.Id ?? string.Empty;
        var note = NoteOf(answer.Note, id);
        return answer.Choice switch
        {
            "yes" => new DossierAnswer(id, answer.Line, true, string.Empty),
            null or "" => new DossierAnswer(id, answer.Line, false, string.Empty),
            "add" or "other" or "na" when note.Length == 0 => throw Fail("AgentWork.Error.Write.Note", id),
            "add" => new DossierAnswer(id, answer.Line, true, note),
            "other" => new DossierAnswer(id, answer.Line, false, note),
            "na" => new DossierAnswer(id, answer.Line, false, NotApplicable + note),
            _ => throw Fail("AgentWork.Error.Write.Form", id)
        };
    }

    private string NoteOf(string? note, string id)
    {
        var text = (note ?? string.Empty).Trim();
        return text.Length <= MaxNote ? text : throw Fail("AgentWork.Error.Write.Long", id, MaxNote);
    }

    internal static AgentWorkRow Row(DossierEntry entry)
    {
        var d = entry.Dossier;
        var mine = d.Tests.Where(x => x.Who == "user" && x.State != DossierStates.Skipped).ToList();
        return new AgentWorkRow(
            d.Key, d.Title, d.Workflow, d.Sources, entry.ChangedAt, Enumerable.Range(0, d.Flow.Last + 1).Select(d.StateOf).ToList(),
            d.Decisions.Count, d.Decisions.Count(x => !x.IsAnswered), d.Decisions.Count(x => !x.IsSettled),
            mine.Count, mine.Count(x => x.State == DossierStates.Passed), mine.Count(x => x.State == DossierStates.Failed),
            d.Criteria.Count, d.Scope.Count, d.IsLocked, d.Commands.LastOrDefault()?.State == DossierStates.Failed, d.Problems);
    }

    // Two issues with the same file in their scope end up in one working copy: worth saying before a commit.
    private static List<AgentWorkShared> Shared(DossierEntry entry, AgentWorkspaceContent content)
    {
        var others = content.Entries.Where(x => x.Folder != entry.Folder && x.Dossier.StateOf(x.Dossier.Flow.Checked) != DossierStates.Done).ToList();
        return entry.Dossier.Scope.Where(x => x.Kind == DossierPath.File && x.Repo.Length > 0)
            .Select(x => new AgentWorkShared(x.Repo, x.Path, others.Where(y => y.Dossier.Scope.Any(z => z.Repo.Length > 0 && IsSame(z, x.Repo, x.Path))).Select(y => y.Dossier.Key).ToList()))
            .Where(x => x.Keys.Count > 0)
            .ToList();
    }

    private static bool IsSame(DossierPath path, string repo, string file) =>
        (path.Repo.Length == 0 || path.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase)) && path.Path.Replace('\\', '/').Equals(file.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static bool IsPicture(string name) => Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp";

    private static bool IsText(string name) => Path.GetExtension(name).ToLowerInvariant() is ".md" or ".sql" or ".txt" or ".csv" or ".json" or ".xml" or ".log" or ".ps1";

    private async Task<string> RootAsync(CancellationToken cancellationToken) => await GetWorkspaceAsync(cancellationToken) ?? throw Fail("AgentWork.Error.NoFolder");

    private async Task<(string Root, DossierEntry Entry, AgentWorkspaceContent Content)> FindAsync(string? key, CancellationToken cancellationToken)
    {
        var root = await RootAsync(cancellationToken);
        var content = workspace.Read(root);
        return (root, content.Entries.FirstOrDefault(x => x.Dossier.Key == key) ?? throw Fail("AgentWork.Error.NotFound"), content);
    }

    private AiUserException Fail(string key, params object[] values) => new(values.Length == 0 ? localizer[key].Value : localizer[key, values].Value);
}
