using System.Collections.Concurrent;
using System.Text.Json;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Services;

/// <summary>
/// Reads the Workflow catalog from Jira, GET only, through the project administration API that the
/// project settings pages use (/rest/projectconfig/1/...; not part of Jira's public API, so a Jira
/// upgrade may change it):
/// <list type="number">
/// <item>every project's workflow scheme (<c>workflowscheme/{key}</c>). Jira shows it only for a
/// project this account administers and answers 404 for the others. A project Jira lists as sharing
/// a scheme already read is not asked again, so one administered project covers its whole scheme.</item>
/// <item>each workflow named by a scheme, once, through a project that uses it (<c>workflow</c>).</item>
/// </list>
/// Requests run a few at a time; <c>progress(done, total)</c> follows the projects.
/// </summary>
public static class JiraWorkflowReader
{
    private const int RequestsAtOnce = 4;

    /// <summary>Thrown when no project's scheme could be read: the account administers none.</summary>
    public sealed class NoSchemeException() : InvalidOperationException("No workflow scheme could be read.");

    public static async Task<JiraWorkflowCatalog> ReadAsync(IJiraClient client, Action<int, int>? progress, CancellationToken cancellationToken)
    {
        var issueTypes = await client.GetIssueTypesAsync(cancellationToken);
        var projects = (await client.GetProjectsAsync(cancellationToken)).Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var projectScheme = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var schemes = new ConcurrentDictionary<string, (JiraWorkflowSchemeInfo Info, ConcurrentDictionary<string, byte> Projects)>(StringComparer.Ordinal);
        var workflowProject = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var read = 0;
        var done = 0;
        Exception? firstError = null;
        progress?.Invoke(0, projects.Count);

        using (var gate = new SemaphoreSlim(RequestsAtOnce))
        {
            var tasks = projects.Select(async key =>
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    // Listed by a scheme read meanwhile: nothing more to learn from this project.
                    if (!projectScheme.ContainsKey(key))
                    {
                        JiraWorkflowSchemeInfo? info = null;
                        try
                        {
                            info = await ReadSchemeAsync(client, key, cancellationToken);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // One project Jira fails on does not stop the others.
                            Interlocked.CompareExchange(ref firstError, ex, null);
                        }

                        if (info is not null)
                        {
                            Interlocked.Increment(ref read);
                            var entry = schemes.GetOrAdd(info.Id, _ => (info, new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase)));
                            entry.Projects[key] = 0;
                            projectScheme[key] = info.Id;
                            foreach (var shared in info.SharedProjects)
                            {
                                entry.Projects[shared] = 0;
                                projectScheme.TryAdd(shared, info.Id);
                            }

                            foreach (var mapping in info.Mappings)
                            {
                                // The project administration API answers only through a project the account administers.
                                workflowProject.TryAdd(mapping.Workflow, key);
                            }
                        }
                    }
                }
                finally
                {
                    gate.Release();
                    progress?.Invoke(Interlocked.Increment(ref done), projects.Count);
                }
            });
            await Task.WhenAll(tasks);
        }

        if (schemes.IsEmpty)
        {
            // Every project failed for another reason than "not shown" (Jira down, session gone): say that instead.
            if (firstError is not null)
            {
                throw firstError;
            }

            throw new NoSchemeException();
        }

        var workflows = new ConcurrentDictionary<string, JiraWorkflowInfo>(StringComparer.Ordinal);
        var missing = new ConcurrentBag<string>();
        using (var gate = new SemaphoreSlim(RequestsAtOnce))
        {
            await Task.WhenAll(workflowProject.Select(async pair =>
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    var info = await ReadWorkflowAsync(client, pair.Key, pair.Value, cancellationToken);
                    if (info is null)
                    {
                        missing.Add(pair.Key);
                    }
                    else
                    {
                        workflows[pair.Key] = info;
                    }
                }
                finally
                {
                    gate.Release();
                }
            }));
        }

        return Build(issueTypes, projects.Count, read, schemes.Values.Select(x => (x.Info, x.Projects.Keys.ToList())).ToList(), workflows.Values.ToList(), missing.ToList());
    }

    /// <summary>The catalog from what was read (kept apart from the requests so it can be checked on its own).</summary>
    public static JiraWorkflowCatalog Build(
        IReadOnlyList<JiraCatalogIssueType> issueTypes,
        int projectsTotal,
        int projectsRead,
        IReadOnlyList<(JiraWorkflowSchemeInfo Info, List<string> Projects)> schemes,
        IReadOnlyList<JiraWorkflowInfo> workflows,
        IReadOnlyList<string> missing)
    {
        var catalogSchemes = schemes
            .OrderBy(x => x.Info.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(x =>
            {
                var mapped = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var mapping in x.Info.Mappings)
                {
                    foreach (var type in mapping.IssueTypes)
                    {
                        mapped.TryAdd(type, mapping.Workflow);
                    }
                }

                return new JiraWorkflowScheme(
                    x.Info.Id,
                    x.Info.Name,
                    x.Info.TotalProjects,
                    x.Info.Mappings.FirstOrDefault(m => m.Default)?.Workflow,
                    mapped,
                    x.Projects.Order(StringComparer.OrdinalIgnoreCase).ToList());
            })
            .ToList();

        var projectMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scheme in catalogSchemes)
        {
            foreach (var project in scheme.Projects)
            {
                projectMap.TryAdd(project, scheme.Id);
            }
        }

        var statuses = new Dictionary<string, JiraCatalogStatus>(StringComparer.Ordinal);
        foreach (var status in workflows.SelectMany(w => w.Statuses))
        {
            statuses.TryAdd(status.Id, status);
        }

        return new JiraWorkflowCatalog
        {
            Schemes = catalogSchemes,
            Projects = projectMap,
            Workflows = workflows
                .OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(w => new JiraWorkflow(w.Name, w.Id, w.DisplayName, w.Description, w.Statuses.Select(s => s.Id).ToList(), w.Transitions))
                .ToList(),
            Statuses = statuses.Values.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            IssueTypes = issueTypes.Select(t => t with { Name = t.Name.Trim() }).ToList(),
            ProjectsTotal = projectsTotal,
            ProjectsRead = projectsRead,
            Missing = missing.Order(StringComparer.Ordinal).ToList()
        };
    }

    // A page that is not JSON (a proxy's sign-in page, an old Jira without the API) is treated as not shown.
    private static async Task<JiraWorkflowSchemeInfo?> ReadSchemeAsync(IJiraClient client, string key, CancellationToken ct)
    {
        try
        {
            return await client.GetWorkflowSchemeAsync(key, ct);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<JiraWorkflowInfo?> ReadWorkflowAsync(IJiraClient client, string name, string project, CancellationToken ct)
    {
        try
        {
            return await client.GetWorkflowAsync(name, project, ct);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
