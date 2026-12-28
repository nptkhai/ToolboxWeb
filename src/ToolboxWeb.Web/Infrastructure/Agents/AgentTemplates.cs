using System.Text;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <param name="Path">From the work folder on, with \.</param>
/// <param name="Group">What the check of the folder calls it: "agents", "prompts", "template" or "eight".</param>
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
        [_, AgentWorkflow.EightFolder, ..] => "eight",
        [_, DossierReader.TemplateKey, ..] => "template",
        _ => "prompts"
    };
}
