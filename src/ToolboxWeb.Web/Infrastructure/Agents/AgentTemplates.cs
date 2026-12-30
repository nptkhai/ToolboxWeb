using System.Text;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <param name="Path">From the work folder on, with \.</param>
/// <param name="Group">What the check of the folder calls it: "agents", "prompts", "template", "six", "three" or "roles".</param>
public sealed record AgentTemplate(string Path, string Group, string Text);

/// <summary>
/// The files a workflow needs, for a work folder that does not have them (docs/AI_WORK_PLAN.md,
/// stage 4). Only files that are not there are written: what the person has is never replaced,
/// changed or completed. The texts are in Templates and general; a company's own rules go into the
/// AGENTS.md of the folder.
/// </summary>
public static class AgentTemplates
{
    private const string Resources = "agent-templates/";

    // The agents' own name for it would make them read the template as a rule of this repository.
    private const string AgentsTemplate = "AGENTS.template.md";

    public static IReadOnlyList<AgentTemplate> All { get; } = Load();

    public static IReadOnlyList<AgentTemplate> Missing(string root) => All.Where(x => !File.Exists(Path.Combine(root, x.Path))).ToList();

    /// <summary>Writes the missing files of these groups, and the folder for the issues.</summary>
    /// <returns>The paths that were written.</returns>
    public static IReadOnlyList<string> Create(string root, IReadOnlyCollection<string> groups)
    {
        var written = new List<string>();
        foreach (var file in Missing(root).Where(x => groups.Contains(x.Group)))
        {
            var path = Path.Combine(root, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // CreateNew: a file somebody made in the meantime stays as it is.
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            writer.Write(file.Text);
            written.Add(file.Path);
        }

        if (written.Count > 0)
        {
            Directory.CreateDirectory(Path.Combine(root, AgentWorkspace.TaskFolder, AgentWorkspace.IssuesFolder));
        }

        return written;
    }

    /// <summary>A file of the work folder; the text Toolkit brings when it is not there.</summary>
    public static string TextOf(string root, string path)
    {
        var own = Path.Combine(root, path);
        return File.Exists(own) ? File.ReadAllText(own) : All.Single(x => x.Path == path).Text;
    }

    /// <summary>Makes the files an issue begins with, from the workflow's own templates. Files that are there stay.</summary>
    /// <param name="repos">The repositories the person picked; empty lets Step 1 propose them.</param>
    public static void StartIssue(string root, string folder, AgentWorkflow flow, string key, IReadOnlyList<string> repos)
    {
        if (flow.Folder.Length == 0)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        foreach (var name in new[] { DossierReader.RequirementFile, DossierReader.PlanFile, DossierReader.LogFile })
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path))
            {
                continue;
            }

            var text = TextOf(root, $@"{AgentWorkspace.TaskFolder}\{flow.Folder}\mau\{name}").Replace("{{KEY}}", key, StringComparison.Ordinal).Replace("{{REPOS}}", repos.Count == 0 ? "AUTO" : string.Join(',', repos), StringComparison.Ordinal);
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            writer.Write(text.ReplaceLineEndings("\r\n"));
        }
    }

    private static List<AgentTemplate> Load()
    {
        var assembly = typeof(AgentTemplates).Assembly;
        return assembly.GetManifestResourceNames().Where(x => x.StartsWith(Resources, StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(name =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!, Encoding.UTF8);
            var path = name[Resources.Length..].Replace('/', '\\');
            path = path == AgentsTemplate ? "AGENTS.md" : path;
            // The workflow asks for CRLF, whatever git made of the file here.
            return new AgentTemplate(path, GroupOf(path), reader.ReadToEnd().ReplaceLineEndings("\r\n"));
        }).ToList();
    }

    private static string GroupOf(string path) => path.Split('\\') switch
    {
        [_] => "agents",
        [_, AgentRoles.Folder, ..] => "roles",
        [_, var folder, ..] when AgentWorkflow.All.FirstOrDefault(x => x.Folder == folder) is { } flow => flow.Id,
        [_, DossierReader.TemplateKey, ..] => "template",
        _ => "prompts"
    };
}
