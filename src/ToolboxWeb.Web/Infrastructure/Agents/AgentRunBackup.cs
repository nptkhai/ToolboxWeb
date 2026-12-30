using System.Globalization;
using ToolboxWeb.Web.Infrastructure.Files;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// Copies what a run could harm before it starts: the issue's files, the rules every issue shares,
/// and, for the approval, the approved source files with their changes that are not committed. In
/// the app's own data, next to the copies of <see cref="DossierStore"/>.
/// </summary>
public sealed class AgentRunBackup(DossierStore store)
{
    internal const int Kept = 20;
    private const long MaxFile = 50_000_000;
    private const string Prefix = "run-";

    /// <returns>The folder with the copies.</returns>
    public string Take(AgentRunOrder order)
    {
        var parent = store.StoreOf(order.Folder);
        var target = Path.Combine(parent, Prefix + order.Id.ToString("D6", CultureInfo.InvariantCulture));
        CopyFolder(order.Folder, Path.Combine(target, "issue"));
        var tasks = Path.Combine(order.Root, AgentWorkspace.TaskFolder);
        CopyFiles(order.Root, Path.Combine(target, "rules"), "*.md");
        CopyFiles(tasks, Path.Combine(target, "rules", AgentWorkspace.TaskFolder), "*.md");
        foreach (var name in AgentWorkflow.All.Select(x => x.Folder).Where(x => x.Length > 0).Concat(["prompts", AgentRoles.Folder, DossierReader.TemplateKey]))
        {
            CopyFolder(Path.Combine(tasks, name), Path.Combine(target, "rules", AgentWorkspace.TaskFolder, name));
        }

        foreach (var file in order.Scope.Where(x => x.Repo.Length > 0))
        {
            var repo = order.Copies.GetValueOrDefault(file.Repo) ?? Path.Combine(order.Root, file.Repo);
            var source = Path.GetFullPath(Path.Combine(repo, file.Path));
            if (FilePathGuard.IsInside(repo, source) && File.Exists(source))
            {
                Copy(new FileInfo(source), Path.Combine(target, "source", file.Repo, Path.GetRelativePath(repo, source)));
            }
        }

        foreach (var old in new DirectoryInfo(parent).EnumerateDirectories(Prefix + "*").Where(x => int.TryParse(x.Name[Prefix.Length..], out _)).OrderByDescending(x => x.Name, StringComparer.Ordinal).Skip(Kept).ToList())
        {
            old.Delete(recursive: true);
        }

        return target;
    }

    private static void CopyFolder(string folder, string target)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            Copy(file, Path.Combine(target, Path.GetRelativePath(folder, file.FullName)));
        }
    }

    private static void CopyFiles(string folder, string target, string pattern)
    {
        foreach (var file in Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles(pattern) : [])
        {
            Copy(file, Path.Combine(target, file.Name));
        }
    }

    private static void Copy(FileInfo file, string target)
    {
        if (file.Length <= MaxFile)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            file.CopyTo(target, overwrite: true);
        }
    }
}
