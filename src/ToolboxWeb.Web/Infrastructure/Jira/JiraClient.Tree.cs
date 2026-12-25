using System.Globalization;
using System.Text.Json;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// The Project tree screen: a whole project in few reads, one branch in full, and creating an issue
// in a branch. BigPicture's own REST answers 500 to a token (docs/JIRA_API.md), so the tree comes
// from what Jira knows: subtask parents, Epic Links and "is parent of" links.
public sealed partial class JiraClient
{
    private const string EpicLinkSchema = "com.pyxis.greenhopper.jira:gh-epic-link";
    private const string RankSchema = "com.pyxis.greenhopper.jira:gh-lexo-rank";
    private const string ParentOf = "is parent of";
    private const string RowFields = WorkFields + ",created,aggregatetimeoriginalestimate,aggregatetimespent,aggregatetimeestimate";
    private const int MaxParentLinks = 1000;
    private const int FormReadsAtOnce = 4;

    // Ids that differ per Jira server; read once per client. A failed read is tried again next time.
    private Task<(string Epic, bool Rank)>? _treeFields;
    private Task<string>? _parentLinkType;

    private Task<(string Epic, bool Rank)> TreeFieldsAsync()
    {
        if (_treeFields is null || _treeFields.IsFaulted || _treeFields.IsCanceled)
        {
            _treeFields = ReadAsync();
        }

        return _treeFields;

        async Task<(string, bool)> ReadAsync()
        {
            var fields = await GetFieldsAsync();
            return (fields.FirstOrDefault(x => x.SchemaCustom == EpicLinkSchema)?.Id ?? string.Empty, fields.Any(x => x.SchemaCustom == RankSchema));
        }
    }

    // The id of the link type whose outward side reads "is parent of"; empty when there is none.
    private Task<string> ParentLinkTypeAsync()
    {
        if (_parentLinkType is null || _parentLinkType.IsFaulted || _parentLinkType.IsCanceled)
        {
            _parentLinkType = ReadAsync();
        }

        return _parentLinkType;

        async Task<string> ReadAsync()
        {
            using var doc = JsonDocument.Parse(await GetStringAsync("/rest/api/2/issueLinkType", CancellationToken.None));
            return Items(doc.RootElement, "issueLinkTypes")
                .Where(x => string.Equals(ReadString(x, "outward")?.Trim(), ParentOf, StringComparison.OrdinalIgnoreCase))
                .Select(x => ReadString(x, "id"))
                .FirstOrDefault() ?? string.Empty;
        }
    }

    public async Task<JiraTreePage> GetTreePageAsync(string project, bool subtasks, int startAt, int maxResults, CancellationToken cancellationToken = default)
    {
        var (epicField, hasRank) = await TreeFieldsAsync();
        var jql = $"project = \"{project}\" AND issuetype in {(subtasks ? "subTaskIssueTypes()" : "standardIssueTypes()")} ORDER BY "
            + (subtasks || !hasRank ? "key ASC" : "Rank ASC");
        var fields = "summary,status,issuetype," + (subtasks ? "parent" : epicField);
        using var doc = JsonDocument.Parse(await PostSearchAsync(jql, startAt, maxResults, fields.TrimEnd(','), strict: false, cancellationToken));
        return new JiraTreePage(
            Items(doc.RootElement, "issues").Select(x => MapTreeIssue(x, epicField)).ToList(),
            doc.RootElement.TryGetProperty("total", out var total) && total.TryGetInt32(out var n) ? n : 0);
    }

    private static JiraTreeIssue MapTreeIssue(JsonElement item, string epicField)
    {
        var issue = MapWorkIssue(item);
        return new JiraTreeIssue
        {
            Key = issue.Key,
            Summary = issue.Summary,
            TypeId = issue.IssueTypeId,
            Type = issue.IssueType,
            Subtask = issue.Subtask,
            StatusId = issue.StatusId,
            Status = issue.Status,
            Category = issue.StatusCategory,
            Parent = issue.Parent,
            Epic = issue.Subtask ? string.Empty : EpicOf(item, epicField)
        };
    }

    private static string EpicOf(JsonElement item, string epicField) =>
        epicField.Length > 0 && item.TryGetProperty("fields", out var fields) ? ReadString(fields, epicField) ?? string.Empty : string.Empty;

    public async Task<List<JiraTreeLink>> GetParentLinksAsync(string project, CancellationToken cancellationToken = default)
    {
        var type = await ParentLinkTypeAsync();
        if (type.Length == 0)
        {
            return [];
        }

        using var doc = JsonDocument.Parse(await PostSearchAsync(
            $"project = \"{project}\" AND issueLinkType = \"{ParentOf}\" ORDER BY key ASC", 0, MaxParentLinks, "issuelinks", strict: false, cancellationToken));
        return Items(doc.RootElement, "issues")
            .SelectMany(issue => Items(issue.TryGetProperty("fields", out var fields) ? fields : default, "issuelinks")
                .Where(link => link.TryGetProperty("type", out var t) && ReadString(t, "id") == type && link.TryGetProperty("outwardIssue", out _))
                .Select(link => new JiraTreeLink(ReadString(issue, "key") ?? string.Empty, ReadString(link.GetProperty("outwardIssue"), "key") ?? string.Empty)))
            .ToList();
    }

    public async Task<JiraBranch> GetBranchAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var (epicField, _) = await TreeFieldsAsync();
        var fieldList = (RowFields + ",creator,description,issuelinks," + epicField).TrimEnd(',');
        using var doc = JsonDocument.Parse(await GetStringAsync(
            "/rest/api/2/issue/" + Uri.EscapeDataString(issueKey) + "?expand=renderedFields&fields=" + fieldList, cancellationToken));
        var root = doc.RootElement;
        var fields = root.GetProperty("fields");
        var rendered = root.TryGetProperty("renderedFields", out var r) ? ReadString(r, "description") : null;
        return new JiraBranch
        {
            Row = MapTreeRow(root),
            Creator = fields.TryGetProperty("creator", out var creator) ? ReadString(creator, "displayName") ?? string.Empty : string.Empty,
            DescriptionHtml = rendered ?? System.Net.WebUtility.HtmlEncode(ReadString(fields, "description") ?? string.Empty),
            Epic = EpicOf(root, epicField),
            Links = Items(fields, "issuelinks").Select(MapLink).Where(x => x.Key.Length > 0).ToList()
        };
    }

    private static JiraIssueLink MapLink(JsonElement link)
    {
        var outward = link.TryGetProperty("outwardIssue", out var other);
        if (!outward && !link.TryGetProperty("inwardIssue", out other))
        {
            return new JiraIssueLink(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
        }

        var issue = MapWorkIssue(other);
        var relation = link.TryGetProperty("type", out var type) ? ReadString(type, outward ? "outward" : "inward") : null;
        return new JiraIssueLink(relation ?? string.Empty, issue.Key, issue.Summary, issue.IssueType, issue.Status, issue.StatusCategory);
    }

    public async Task<List<JiraTreeRow>> GetTreeRowsAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(await PostSearchAsync(
            "key in (" + string.Join(", ", issueKeys) + ")", 0, issueKeys.Count, RowFields, strict: false, cancellationToken));
        return Items(doc.RootElement, "issues").Select(MapTreeRow).ToList();
    }

    private static JiraTreeRow MapTreeRow(JsonElement item)
    {
        var fields = item.TryGetProperty("fields", out var f) ? f : default;
        return new JiraTreeRow
        {
            Issue = MapWorkIssue(item),
            EstimateSeconds = Seconds("aggregatetimeoriginalestimate"),
            SpentSeconds = Seconds("aggregatetimespent"),
            LeftSeconds = Seconds("aggregatetimeestimate")
        };

        // Null, not left out, while nothing was estimated or logged.
        long Seconds(string name) =>
            fields.ValueKind == JsonValueKind.Object && fields.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;
    }

    public async Task<JiraIssueForm> GetIssueFormAsync(string project, CancellationToken cancellationToken = default)
    {
        var (epicField, _) = await TreeFieldsAsync();
        var createMeta = "/rest/api/2/issue/createmeta/" + Uri.EscapeDataString(project) + "/issuetypes";
        using var doc = JsonDocument.Parse(await GetStringAsync(createMeta + "?maxResults=200", cancellationToken));
        var types = Items(doc.RootElement, "values")
            .Select(x => (Id: ReadString(x, "id") ?? string.Empty, Name: (ReadString(x, "name") ?? string.Empty).Trim(), Subtask: Is(x, "subtask")))
            .Where(x => x.Id.Length > 0)
            .ToList();

        using var gate = new SemaphoreSlim(FormReadsAtOnce);
        var forms = await Task.WhenAll(types.Where(x => !x.Subtask && !IsEpic(x.Name)).Select(async type =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return ReadTypeForm(type.Id, type.Name, epicField, await GetStringAsync(createMeta + "/" + Uri.EscapeDataString(type.Id) + "?maxResults=500", cancellationToken));
            }
            finally
            {
                gate.Release();
            }
        }));
        return new JiraIssueForm { Project = project, Types = forms.ToList(), Subtask = types.Any(x => x.Subtask) };
    }

    /// <summary>Jira's own name of the type an Epic Link points at.</summary>
    public static bool IsEpic(string typeName) => string.Equals(typeName.Trim(), "Epic", StringComparison.OrdinalIgnoreCase);

    private static JiraIssueTypeForm ReadTypeForm(string id, string name, string epicField, string json)
    {
        using var meta = JsonDocument.Parse(json);
        var fields = new List<string>();
        var otherRequired = new List<string>();
        var priorities = new List<JiraCatalogItem>();
        var defaultPriority = string.Empty;
        foreach (var field in Items(meta.RootElement, "values"))
        {
            var fieldId = ReadString(field, "fieldId") ?? string.Empty;
            fields.Add(fieldId);
            if (fieldId == "priority")
            {
                priorities = Items(field, "allowedValues")
                    .Select(x => new JiraCatalogItem(ReadString(x, "id") ?? string.Empty, (ReadString(x, "name") ?? string.Empty).Trim()))
                    .Where(x => x.Id.Length > 0 && x.Name.Length > 0)
                    .ToList();
                defaultPriority = field.TryGetProperty("defaultValue", out var value) ? ReadString(value, "id") ?? string.Empty : string.Empty;
            }
            else if (fieldId != epicField && !KnownCreateFields.Contains(fieldId) && Is(field, "required") && !Is(field, "hasDefaultValue"))
            {
                otherRequired.Add((ReadString(field, "name") ?? fieldId).Trim());
            }
        }

        return new JiraIssueTypeForm
        {
            Id = id,
            Name = name,
            Fields = fields,
            TakesEpic = epicField.Length > 0 && fields.Contains(epicField),
            Priorities = priorities,
            DefaultPriorityId = defaultPriority,
            OtherRequired = otherRequired
        };
    }

    public async Task<int> GetLastNumberAsync(string project, CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(await PostSearchAsync($"project = \"{project}\" ORDER BY key DESC", 0, 1, "status", strict: false, cancellationToken));
        var key = Items(doc.RootElement, "issues").Select(x => ReadString(x, "key")).FirstOrDefault() ?? string.Empty;
        return int.TryParse(key[(key.LastIndexOf('-') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
    }

    public async Task<string> CreateIssueAsync(JiraNewIssue issue, CancellationToken cancellationToken = default)
    {
        var fields = new Dictionary<string, object>
        {
            ["project"] = new Dictionary<string, string> { ["key"] = issue.Project },
            ["issuetype"] = new Dictionary<string, string> { ["id"] = issue.IssueTypeId },
            ["summary"] = issue.Summary
        };
        if (issue.EpicKey.Length > 0)
        {
            var (epicField, _) = await TreeFieldsAsync();
            fields[epicField] = issue.EpicKey;
        }

        if (issue.PriorityId.Length > 0)
        {
            fields["priority"] = new Dictionary<string, string> { ["id"] = issue.PriorityId };
        }

        if (issue.Estimate.Length > 0)
        {
            fields["timetracking"] = new Dictionary<string, string> { ["originalEstimate"] = issue.Estimate };
        }

        if (issue.DueDate.Length > 0)
        {
            fields["duedate"] = issue.DueDate;
        }

        if (issue.Description.Length > 0)
        {
            fields["description"] = issue.Description;
        }

        if (issue.AssigneeName.Length > 0)
        {
            fields["assignee"] = new Dictionary<string, string> { ["name"] = issue.AssigneeName };
        }

        return await PostIssueAsync(fields, cancellationToken);
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static bool Is(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
