using System.Text;
using System.Text.Json;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Creating subtasks (Services/JiraSubtaskService.cs). The reads here ask for the issue itself, not
// a search: Jira's search index can be behind, and "is it there already?" must not be.
public sealed partial class JiraClient
{
    // What the dialog fills in, or Jira fills in by itself.
    private static readonly HashSet<string> KnownCreateFields = new(StringComparer.Ordinal)
    {
        "project", "issuetype", "parent", "summary", "reporter", "assignee", "priority", "duedate", "timetracking", "description"
    };

    private string? _myName;

    public async Task<string> GetMyNameAsync(CancellationToken cancellationToken = default)
    {
        if (_myName is null)
        {
            using var doc = JsonDocument.Parse(await GetStringAsync("/rest/api/2/myself", cancellationToken));
            _myName = ReadString(doc.RootElement, "name");
        }

        return _myName ?? Username;
    }

    public async Task<JiraWorkIssue?> GetWorkIssueAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, Url("/rest/api/2/issue/" + Uri.EscapeDataString(issueKey) + "?fields=" + WorkFields + ",created,creator")),
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        using var doc = JsonDocument.Parse(await ReadSuccessAsync(response));
        return MapWorkIssue(doc.RootElement);
    }

    public async Task<List<JiraSubtaskRef>> GetSubtasksOfAsync(string parentKey, CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(await GetStringAsync(
            "/rest/api/2/issue/" + Uri.EscapeDataString(parentKey) + "?fields=subtasks", cancellationToken));
        return ReadSubtasks(doc.RootElement.GetProperty("fields"));
    }

    public async Task<JiraSubtaskForm> GetSubtaskFormAsync(string parentKey, CancellationToken cancellationToken = default)
    {
        using var parentDoc = JsonDocument.Parse(await GetStringAsync(
            "/rest/api/2/issue/" + Uri.EscapeDataString(parentKey) + "?fields=summary,status,issuetype,priority,duedate,project,description,subtasks",
            cancellationToken));
        var parent = parentDoc.RootElement.GetProperty("fields");
        var issue = MapWorkIssue(parentDoc.RootElement);
        var createMeta = "/rest/api/2/issue/createmeta/" + Uri.EscapeDataString(issue.Project) + "/issuetypes";

        var typeId = string.Empty;
        using (var types = JsonDocument.Parse(await GetStringAsync(createMeta + "?maxResults=200", cancellationToken)))
        {
            // Only the types this account may create are listed.
            typeId = Values(types.RootElement)
                .Where(x => x.TryGetProperty("subtask", out var sub) && sub.ValueKind == JsonValueKind.True)
                .Select(x => ReadString(x, "id"))
                .FirstOrDefault() ?? string.Empty;
        }

        var fields = new List<string>();
        var otherRequired = new List<string>();
        var typeOptions = new List<JiraCatalogItem>();
        var priorities = new List<JiraCatalogItem>();
        var defaultPriority = string.Empty;
        var typeField = string.Empty;
        if (typeId.Length > 0)
        {
            using var meta = JsonDocument.Parse(await GetStringAsync(createMeta + "/" + Uri.EscapeDataString(typeId) + "?maxResults=500", cancellationToken));
            foreach (var field in Values(meta.RootElement))
            {
                var id = ReadString(field, "fieldId") ?? string.Empty;
                var name = (ReadString(field, "name") ?? id).Trim();
                fields.Add(id);
                if (string.Equals(name, SubTaskTypeFieldName, StringComparison.OrdinalIgnoreCase))
                {
                    typeField = id;
                    typeOptions = Allowed(field, "value");
                }
                else if (id == "priority")
                {
                    priorities = Allowed(field, "name");
                    defaultPriority = field.TryGetProperty("defaultValue", out var value) ? ReadString(value, "id") ?? string.Empty : string.Empty;
                }
                else if (!KnownCreateFields.Contains(id) && IsTrue(field, "required") && !IsTrue(field, "hasDefaultValue"))
                {
                    otherRequired.Add(name);
                }
            }
        }

        return new JiraSubtaskForm
        {
            ParentKey = issue.Key,
            ParentSummary = issue.Summary,
            ParentStatus = issue.Status,
            ParentStatusCategory = issue.StatusCategory,
            ParentDueDate = issue.DueDate,
            ParentIsSubtask = issue.Subtask,
            ParentPriorityId = parent.TryGetProperty("priority", out var priority) ? ReadString(priority, "id") ?? string.Empty : string.Empty,
            ParentDescription = ReadString(parent, "description") ?? string.Empty,
            Project = issue.Project,
            Subtasks = ReadSubtasks(parent),
            IssueTypeId = typeId,
            Fields = fields,
            TypeField = typeField,
            Types = typeOptions,
            Priorities = priorities,
            DefaultPriorityId = defaultPriority,
            OtherRequired = otherRequired
        };

        static IEnumerable<JsonElement> Values(JsonElement root) =>
            root.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array ? values.EnumerateArray() : [];

        static bool IsTrue(JsonElement element, string key) => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

        static List<JiraCatalogItem> Allowed(JsonElement field, string nameKey) =>
            field.TryGetProperty("allowedValues", out var allowed) && allowed.ValueKind == JsonValueKind.Array
                ? allowed.EnumerateArray()
                    .Where(x => !IsTrue(x, "disabled"))
                    .Select(x => new JiraCatalogItem(ReadString(x, "id") ?? string.Empty, (ReadString(x, nameKey) ?? string.Empty).Trim()))
                    .Where(x => x.Id.Length > 0 && x.Name.Length > 0)
                    .ToList()
                : [];
    }

    public async Task<string> CreateSubtaskAsync(JiraNewSubtask subtask, CancellationToken cancellationToken = default)
    {
        var fields = new Dictionary<string, object>
        {
            ["project"] = new Dictionary<string, string> { ["key"] = subtask.Project },
            ["parent"] = new Dictionary<string, string> { ["key"] = subtask.ParentKey },
            ["issuetype"] = new Dictionary<string, string> { ["id"] = subtask.IssueTypeId },
            ["summary"] = subtask.Summary
        };
        if (subtask.TypeField.Length > 0 && subtask.TypeId.Length > 0)
        {
            fields[subtask.TypeField] = new Dictionary<string, string> { ["id"] = subtask.TypeId };
        }

        if (subtask.PriorityId.Length > 0)
        {
            fields["priority"] = new Dictionary<string, string> { ["id"] = subtask.PriorityId };
        }

        if (subtask.Estimate.Length > 0)
        {
            fields["timetracking"] = new Dictionary<string, string> { ["originalEstimate"] = subtask.Estimate };
        }

        if (subtask.DueDate.Length > 0)
        {
            fields["duedate"] = subtask.DueDate;
        }

        if (subtask.Description.Length > 0)
        {
            fields["description"] = subtask.Description;
        }

        if (subtask.AssignToMe)
        {
            fields["assignee"] = new Dictionary<string, string> { ["name"] = await GetMyNameAsync(cancellationToken) };
        }

        return await PostIssueAsync(fields, cancellationToken);
    }

    // One POST /rest/api/2/issue; the key of what was made.
    private async Task<string> PostIssueAsync(Dictionary<string, object> fields, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["fields"] = fields });
        var body = await ReadSuccessAsync(await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url("/rest/api/2/issue"))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Atlassian-Token", "no-check");
            return request;
        }, cancellationToken));
        using var doc = JsonDocument.Parse(body);
        return ReadString(doc.RootElement, "key") is { Length: > 0 } key
            ? key
            : throw new JsonException("Jira answered without the key of the new issue.");
    }

    private static List<JiraSubtaskRef> ReadSubtasks(JsonElement fields) =>
        fields.TryGetProperty("subtasks", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray()
                .Select(x =>
                {
                    var own = x.TryGetProperty("fields", out var f) ? f : default;
                    var status = own.ValueKind == JsonValueKind.Object && own.TryGetProperty("status", out var s) ? ReadString(s, "name") : null;
                    return new JiraSubtaskRef(ReadString(x, "key") ?? string.Empty, ReadString(own, "summary") ?? string.Empty, status ?? string.Empty);
                })
                .Where(x => x.Key.Length > 0)
                .ToList()
            : [];
}
