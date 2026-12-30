using System.Collections.Concurrent;
using ToolboxWeb.Web.Infrastructure.Files;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>An issue's folder with what was read from it.</summary>
/// <param name="StartedAt">When its folder was made (UTC).</param>
/// <param name="ChangedAt">When one of its files last changed (UTC).</param>
/// <param name="Stamp">Changes with any of its files.</param>
/// <param name="Versions">Content hashes of the files that were read, by name: an answer is written only into the file the page showed.</param>
public sealed record DossierEntry(string Folder, DateTime StartedAt, DateTime ChangedAt, long Stamp, Dossier Dossier, IReadOnlyDictionary<string, string> Versions);

/// <param name="Stamp">Changes when any dossier does, so a page can ask whether there is something new.</param>
/// <param name="Skipped">Issue folders without one of the workflow's files.</param>
public sealed record AgentWorkspaceContent(string Stamp, IReadOnlyList<DossierEntry> Entries, int Skipped);

/// <param name="State">"ok", "part" or "missing".</param>
/// <param name="Names">What is missing or cannot be read; for repositories, the ones found.</param>
/// <param name="Unread">For the issues: why each of those names is there.</param>
public sealed record WorkspaceCheckItem(string Name, string State, int Count, IReadOnlyList<string> Names, IReadOnlyList<UnreadDossier>? Unread = null);

/// <param name="Problems">AgentWork.Problem.*</param>
/// <param name="Steps">The steps whose status is not clear, with what the log says of them.</param>
public sealed record UnreadDossier(string Key, IReadOnlyList<string> Problems, IReadOnlyList<UnreadStep> Steps);

public sealed record UnreadStep(int Number, string Text);

/// <summary>
/// The folder the person works in with an AI agent (D:\Gitlab): repositories next to each other and
/// TASK with one folder per issue (docs/AI_WORK_PLAN.md). Everything here only reads; what the
/// person answers is written by <see cref="DossierStore"/>. A dossier is
/// read again only when one of its files changed, so the page can ask every few seconds.
/// </summary>
public sealed class AgentWorkspace
{
    public const string TaskFolder = "TASK";
    public const string IssuesFolder = "issues";

    private static readonly string[] Files = [DossierReader.RequirementFile, DossierReader.PlanFile, DossierReader.LogFile, DossierReader.TestsFile, DossierReader.SubtasksFile];
    private static readonly string[] Watched = [.. Files, DossierReader.HandoverFile];
    private const int MaxFileBytes = 4_000_000;

    private readonly ConcurrentDictionary<string, DossierEntry> _read = new(FilePathGuard.PathComparer);

    /// <summary>The workspace a picked folder means: TASK itself stands for the folder around it. Null when it cannot be one.</summary>
    public static string? Normalize(string? path)
    {
        var text = (path ?? string.Empty).Trim().Trim('"');
        if (text.Length is 0 or > 400 || !Path.IsPathFullyQualified(text) || !Directory.Exists(text))
        {
            return null;
        }

        var root = FilePathGuard.NormalizeRoot(text);
        if (Path.GetFileName(root).Equals(TaskFolder, StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(root) is { } parent)
        {
            root = parent;
        }

        // A whole drive is not a workspace.
        return Path.GetDirectoryName(root) is null ? null : root;
    }

    public static DossierPlaces PlacesOf(string root) => new(root, Repositories(root));

    /// <summary>The workflows whose prompts are all there, by id.</summary>
    public static IReadOnlyList<string> WorkflowsOf(string root)
    {
        var missing = AgentTemplates.Missing(root).Select(x => x.Group).ToHashSet(StringComparer.Ordinal);
        return new[] { (Id: AgentWorkflow.DocsId, Needs: new[] { "agents", "prompts", "template" }), (Id: AgentWorkflow.SixId, Needs: ["six", "roles"]), (Id: AgentWorkflow.ThreeId, Needs: ["three", "six", "roles"]) }.Where(x => !x.Needs.Any(missing.Contains)).Select(x => x.Id).ToList();
    }

    /// <summary>What the workflows need and what is there. Nothing is written.</summary>
    public IReadOnlyList<WorkspaceCheckItem> Check(string root)
    {
        var content = Read(root);
        var unread = content.Entries.Where(x => x.Dossier.Problems.Count > 0).Select(x => Unread(x.Dossier)).ToList();
        var repos = Repositories(root);
        var gone = AgentTemplates.Missing(root);
        // A folder made for issues that has none yet is ready for the first one.
        var isEmpty = content.Entries.Count == 0 && !Directory.Exists(Path.Combine(root, TaskFolder, IssuesFolder));
        return
        [
            Item("agents"),
            Item("prompts"),
            Item("template"),
            Item("six"),
            Item("three"),
            Item("roles"),
            new WorkspaceCheckItem("issues", isEmpty ? "missing" : unread.Count > 0 ? "part" : "ok", content.Entries.Count, unread.Select(x => x.Key).ToList(), unread),
            new WorkspaceCheckItem("repos", repos.Count == 0 ? "missing" : "ok", repos.Count, repos)
        ];

        WorkspaceCheckItem Item(string group)
        {
            var all = AgentTemplates.All.Count(x => x.Group == group);
            var missing = gone.Where(x => x.Group == group).Select(x => Path.GetFileName(x.Path)).ToList();
            return new WorkspaceCheckItem(group, missing.Count == 0 ? "ok" : missing.Count == all ? "missing" : "part", all - missing.Count, missing);
        }
    }

    private static UnreadDossier Unread(Dossier dossier) =>
        new(dossier.Key, dossier.Problems, dossier.Steps.Where(x => x.State == DossierStates.Unknown).Select(x => new UnreadStep(x.Number, x.Text)).ToList());

    public AgentWorkspaceContent Read(string root)
    {
        var tasks = Path.Combine(root, TaskFolder);
        if (!Directory.Exists(tasks))
        {
            return new AgentWorkspaceContent("0", [], 0);
        }

        var places = PlacesOf(root);
        // Older issues stand right under TASK, newer ones under issues\PROJECT.
        var folders = Folders(tasks).Concat(Folders(Path.Combine(tasks, IssuesFolder)).SelectMany(Folders)).Where(x => DossierReader.IsKey(Path.GetFileName(x))).ToList();
        var entries = folders.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount, 1, 4)).Select(x => ReadFolder(x, places)).ToList();
        var found = entries.OfType<DossierEntry>().OrderBy(x => x.Dossier.Key, StringComparer.Ordinal).ThenBy(x => x.Folder, StringComparer.Ordinal).ToList();
        var stamp = new HashCode();
        foreach (var entry in found)
        {
            stamp.Add(entry.Folder);
            stamp.Add(entry.Stamp);
        }

        // HashCode differs from one run of Toolkit to the next: a page left open then simply reads once more.
        return new AgentWorkspaceContent(stamp.ToHashCode().ToString("x8", System.Globalization.CultureInfo.InvariantCulture), OneFolderPerIssue(found), entries.Count - found.Count);
    }

    /// <summary>Names of the repositories next to TASK.</summary>
    private static List<string> Repositories(string root) =>
        Folders(root).Where(x => Directory.Exists(Path.Combine(x, ".git")) || File.Exists(Path.Combine(x, ".git"))).Select(x => Path.GetFileName(x)).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private DossierEntry? ReadFolder(string folder, DossierPlaces places)
    {
        var files = Watched.Select(x => new FileInfo(Path.Combine(folder, x))).Where(x => x.Exists).ToList();
        if (files.All(x => x.Name.Equals(DossierReader.HandoverFile, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var hash = new HashCode();
        foreach (var file in files)
        {
            hash.Add(file.Name);
            hash.Add(file.Length);
            hash.Add(file.LastWriteTimeUtc.Ticks);
        }

        foreach (var repo in places.Repos)
        {
            // A repository that came or went changes how paths are read.
            hash.Add(repo);
        }

        var stamp = hash.ToHashCode();
        if (_read.TryGetValue(folder, out var known) && known.Stamp == stamp)
        {
            return known;
        }

        var texts = Files.Select(x => Text(Path.Combine(folder, x))).ToList();
        var versions = Files.Zip(texts).Where(x => x.Second is not null).ToDictionary(x => x.First, x => x.Second!.Value.Version, StringComparer.Ordinal);
        var dossier = DossierReader.Read(Path.GetFileName(folder), new DossierFiles(texts[0]?.Text, texts[1]?.Text, texts[2]?.Text, texts[3]?.Text, texts[4]?.Text), places);
        var entry = new DossierEntry(folder, Directory.GetCreationTimeUtc(folder), files.Max(x => x.LastWriteTimeUtc), stamp, dossier, versions);
        return _read[folder] = entry;
    }

    // The workflow keeps an issue in one place and stops when there are two; so the older one is shown, marked.
    private static List<DossierEntry> OneFolderPerIssue(List<DossierEntry> entries) =>
        entries.GroupBy(x => x.Dossier.Key, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Count() == 1 ? x.First() : Marked(x.OrderBy(y => y.Folder.Length).First()))
            .ToList();

    private static DossierEntry Marked(DossierEntry entry) => entry with { Dossier = entry.Dossier with { Problems = [.. entry.Dossier.Problems, "twoFolders"] } };

    private static (string Text, string Version)? Text(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxFileBytes)
            {
                return null;
            }

            // The agent may be writing it right now: share everything, and read it again at the next change.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var bytes = memory.ToArray();
            return (TextFileCodec.Decode(bytes).Text, TextFileCodec.Hash(bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string[] Folders(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
