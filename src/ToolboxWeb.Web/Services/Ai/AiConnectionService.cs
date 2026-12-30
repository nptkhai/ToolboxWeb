using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Data;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Files;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Ai;

namespace ToolboxWeb.Web.Services.Ai;

/// <summary>The signed-in person's AI connections and rules (Catalogs > "AI connections").</summary>
public interface IAiConnectionService
{
    Task<AiState> GetStateAsync(CancellationToken cancellationToken = default);

    /// <summary>What the other screens show of AI.</summary>
    Task<AiReady> GetReadyAsync(CancellationToken cancellationToken = default);

    Task<AiRules> GetRulesAsync(CancellationToken cancellationToken = default);

    Task SaveRulesAsync(AiRules rules, CancellationToken cancellationToken = default);

    /// <summary>Saves what the person changed in the form; the switches, the estimate check, the assistant, MCP and the AI work folder are not in it.</summary>
    Task ChangeRulesAsync(AiRules rules, CancellationToken cancellationToken = default);

    /// <summary>The agent CLIs on this computer, and how to sign in to them.</summary>
    Task<IReadOnlyList<AiCliView>> GetProgramsAsync(CancellationToken cancellationToken = default);

    /// <summary>Windows' folder dialog; null when cancelled.</summary>
    Task<string?> PickSourceFolderAsync(string? startFolder);

    /// <summary>Turns AI on or off, leaving the other rules as they are.</summary>
    Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Adds or changes a connection and returns its id.</summary>
    Task<int> SaveAsync(AiConnectionInput input, CancellationToken cancellationToken = default);

    /// <summary>Asks the service for its models with the form's values, saving nothing. Sends no work text and costs nothing.</summary>
    Task<AiCheckView> TryAsync(AiConnectionInput input, CancellationToken cancellationToken = default);

    /// <summary>The same for a saved connection, and remembers what was found.</summary>
    Task<AiCheckView> CheckAsync(int id, CancellationToken cancellationToken = default);

    Task SetConnectionEnabledAsync(int id, bool enabled, CancellationToken cancellationToken = default);

    Task ReorderAsync(IReadOnlyList<int> ids, CancellationToken cancellationToken = default);

    Task DeleteAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>The enabled connections in order.</summary>
    Task<IReadOnlyList<AiConnection>> GetEnabledAsync(CancellationToken cancellationToken = default);

    /// <summary>Where a request over this connection goes, with the key decrypted.</summary>
    AiTarget TargetOf(AiConnection connection);

    string MessageOf(AiErrorKind kind);

    /// <summary>What an agent CLI sends besides Toolkit's text; null for the other kinds.</summary>
    string? AddsOf(string kind);
}

public sealed partial class AiConnectionService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IAiSecretProtector secrets,
    IAiConnectorFactory connectors,
    IAiCliPrograms programs,
    AiAccess access,
    IActivityLogService activityLog,
    IStringLocalizer<SharedResource> localizer) : IAiConnectionService
{
    public const int MaxConnections = 20;
    public const int MaxNameLength = 120;
    public const int MaxModelLength = 120;
    public const int UsageDays = 30;

    private static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(20);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AiState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var rows = await Mine().AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var rules = await GetRulesAsync(cancellationToken);
        return new AiState(
            ReadyOf(rules, rows.Where(x => x.IsEnabled).ToList()),
            rules,
            rows.Select(View).ToList(),
            await GetUsageAsync(cancellationToken),
            await CountTodayAsync(db, currentUser.UserId, cancellationToken));
    }

    public async Task<AiReady> GetReadyAsync(CancellationToken cancellationToken = default)
    {
        var rules = await GetRulesAsync(cancellationToken);
        return ReadyOf(rules, rules.Enabled ? await GetEnabledAsync(cancellationToken) : []);
    }

    /// <summary>The connection picked for a feature while it is on, else the first one that is.</summary>
    /// <param name="enabled">The enabled connections in order.</param>
    internal static AiConnection? ConnectionFor(string feature, AiRules rules, IReadOnlyList<AiConnection> enabled)
    {
        var key = feature == AiFeatures.EstimateTrial ? AiFeatures.Estimate : feature;
        return (rules.FeatureConnections.TryGetValue(key, out var id) ? enabled.FirstOrDefault(x => x.Id == id) : null) ?? enabled.FirstOrDefault();
    }

    // The estimate check says something about the model it was done with, not about another one.
    private static AiReady ReadyOf(AiRules rules, IReadOnlyList<AiConnection> enabled)
    {
        var estimate = ConnectionFor(AiFeatures.Estimate, rules, enabled);
        var ready = rules.Enabled && estimate is not null;
        return new AiReady(ready, ready && rules.EstimateTrial is { Passed: true } trial && trial.ConnectionId == estimate!.Id && trial.Model == estimate.Model, rules.MaxParallel);
    }

    public async Task<AiRules> GetRulesAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var data = await db.AiSettings.AsNoTracking().Where(x => x.UserId == userId).Select(x => x.Data).FirstOrDefaultAsync(cancellationToken);
        if (data is null)
        {
            return new AiRules();
        }

        try
        {
            return Clean(JsonSerializer.Deserialize<AiRules>(data, Json) ?? new AiRules(), access.IsLocalAllowed);
        }
        catch (JsonException)
        {
            // A damaged row: the defaults, which are off.
            return new AiRules();
        }
    }

    public async Task SaveRulesAsync(AiRules rules, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var data = JsonSerializer.Serialize(Clean(rules, access.IsLocalAllowed), Json);
        var now = DateTime.UtcNow;
        // One statement: two pages of the same person can save at once (see JiraCatalogService.SaveRowAsync).
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "AiSettings" ("UserId", "Data", "UpdatedAt") VALUES ({userId}, {data}, {now})
            ON CONFLICT ("UserId") DO UPDATE SET "Data" = excluded."Data", "UpdatedAt" = excluded."UpdatedAt"
            """, cancellationToken);
    }

    public async Task ChangeRulesAsync(AiRules rules, CancellationToken cancellationToken = default)
    {
        if (!access.IsLocalAllowed)
        {
            // A folder of the server is not this person's to read.
            rules.SourceEnabled = false;
            rules.SourceFolder = null;
        }

        rules.SourceFolder = string.IsNullOrWhiteSpace(rules.SourceFolder) ? null : rules.SourceFolder.Trim().Trim('"');
        if (rules.SourceFolder is { } folder && !IsSourceFolder(folder))
        {
            throw Fail("Ai.Validation.SourceFolder");
        }

        if (rules.SourceEnabled && rules.SourceFolder is null)
        {
            throw Fail("Ai.Validation.SourceNone");
        }

        var saved = await GetRulesAsync(cancellationToken);
        rules.Enabled = saved.Enabled;
        rules.EstimateTrial = saved.EstimateTrial;
        rules.Mcp = saved.Mcp;
        rules.AssistantAuto = saved.AssistantAuto;
        rules.AgentWorkspace = saved.AgentWorkspace;
        rules.AgentNotify = saved.AgentNotify;
        rules.AgentParallel = saved.AgentParallel;
        rules.AgentSplit = saved.AgentSplit;
        await SaveRulesAsync(rules, cancellationToken);
    }

    // A whole drive holds far more than source code.
    private static bool IsSourceFolder(string folder) =>
        folder.Length <= 400 && Path.IsPathFullyQualified(folder) && Directory.Exists(folder)
        && Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) != Path.TrimEndingDirectorySeparator(Path.GetPathRoot(Path.GetFullPath(folder)) ?? string.Empty);

    public async Task<IReadOnlyList<AiCliView>> GetProgramsAsync(CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(CheckLimit);
        try
        {
            return (await programs.GetStatusAsync(limit.Token)).Select(x => new AiCliView(x.Kind, x.Path, x.Version, x.SignedIn, x.Path is null || x.SignedIn
                ? null
                : $"& \"{x.Path}\" {(x.Kind == AiConnectionKinds.CodexCli ? "login" : "auth login")}")).ToList();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Fail("Ai.Cli.Timeout");
        }
    }

    public async Task<string?> PickSourceFolderAsync(string? startFolder) =>
        OperatingSystem.IsWindows() ? await WindowsShell.PickFolderAsync(localizer["Ai.Rules.SourcePick"].Value, startFolder) : null;

    public async Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var rules = await GetRulesAsync(cancellationToken);
        if (rules.Enabled == enabled)
        {
            return;
        }

        rules.Enabled = enabled;
        await SaveRulesAsync(rules, cancellationToken);
        await activityLog.LogAsync(currentUser.UserId, ActivityActionType.Update, ActivityEntityType.AiConnection, null,
            localizer[enabled ? "ActivityLog.AiEnabled" : "ActivityLog.AiDisabled"].Value);
    }

    public async Task<int> SaveAsync(AiConnectionInput input, CancellationToken cancellationToken = default)
    {
        var saved = input.Id is { } id ? await FindAsync(id, cancellationToken) : null;
        var form = Read(input, saved, needsModel: true);
        var now = DateTime.UtcNow;
        var row = saved;
        if (row is null)
        {
            var orders = await Mine().Select(x => x.SortOrder).ToListAsync(cancellationToken);
            if (orders.Count >= MaxConnections)
            {
                throw Fail("Ai.Validation.TooMany", MaxConnections);
            }

            row = new AiConnection { UserId = currentUser.UserId, CreatedAt = now, SortOrder = orders.Count == 0 ? 0 : orders.Max() + 1 };
            db.AiConnections.Add(row);
        }

        row.Name = form.Name;
        row.Kind = form.Target.Kind;
        row.BaseUrl = form.Target.BaseUrl;
        row.Model = form.Target.Model;
        row.Effort = form.Target.Effort;
        row.ProtectedSecret = string.IsNullOrEmpty(form.Target.Secret) ? null : secrets.Protect(currentUser.UserId, form.Target.Secret);
        // What the last check found belongs to the old values.
        row.CheckedAt = null;
        row.CheckResult = null;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        await activityLog.LogAsync(currentUser.UserId, saved is null ? ActivityActionType.Create : ActivityActionType.Update, ActivityEntityType.AiConnection, row.Id.ToString(),
            localizer[saved is null ? "ActivityLog.AiConnectionAdded" : "ActivityLog.AiConnectionChanged", row.Name, row.Model].Value);
        return row.Id;
    }

    public async Task<AiCheckView> TryAsync(AiConnectionInput input, CancellationToken cancellationToken = default)
    {
        var saved = input.Id is { } id ? await FindAsync(id, cancellationToken) : null;
        return (await AskAsync(Read(input, saved, needsModel: false).Target, cancellationToken)).View;
    }

    public async Task<AiCheckView> CheckAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await FindAsync(id, cancellationToken);
        var (view, result) = await AskAsync(TargetOf(row), cancellationToken);
        row.CheckedAt = DateTime.UtcNow;
        row.CheckResult = result;
        await db.SaveChangesAsync(cancellationToken);
        return view;
    }

    public async Task SetConnectionEnabledAsync(int id, bool enabled, CancellationToken cancellationToken = default)
    {
        var row = await FindAsync(id, cancellationToken);
        row.IsEnabled = enabled;
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ReorderAsync(IReadOnlyList<int> ids, CancellationToken cancellationToken = default)
    {
        var rows = await Mine().OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        // Ids that are not this person's are ignored; a connection the page did not know yet goes last.
        var order = ids.Distinct().Select(id => rows.FirstOrDefault(x => x.Id == id)).OfType<AiConnection>().ToList();
        order.AddRange(rows.Except(order));
        for (var i = 0; i < order.Count; i++)
        {
            order[i].SortOrder = i;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await FindAsync(id, cancellationToken);
        db.AiConnections.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        await activityLog.LogAsync(currentUser.UserId, ActivityActionType.Delete, ActivityEntityType.AiConnection, id.ToString(),
            localizer["ActivityLog.AiConnectionDeleted", row.Name].Value);
    }

    public async Task<IReadOnlyList<AiConnection>> GetEnabledAsync(CancellationToken cancellationToken = default) =>
        await Mine().AsNoTracking().Where(x => x.IsEnabled).OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync(cancellationToken);

    public AiTarget TargetOf(AiConnection connection)
    {
        // Asked again: the server's list may have become shorter since the connection was saved.
        if (!access.IsTargetAllowed(connection.Kind, connection.BaseUrl))
        {
            throw Fail("Ai.TargetNotAllowed");
        }

        string? secret = null;
        if (connection.ProtectedSecret is { } value)
        {
            secret = secrets.Unprotect(connection.UserId, value) ?? throw Fail("Ai.SecretUnreadable");
        }

        return new AiTarget(connection.Kind, connection.BaseUrl, connection.Model, connection.Effort, secret);
    }

    public string MessageOf(AiErrorKind kind) => localizer[$"Ai.Error.{kind}"].Value;

    public string? AddsOf(string kind) => AiConnectionKinds.IsCli(kind) ? localizer[$"Ai.Adds.{kind}"].Value : null;

    /// <summary>Requests since midnight in the app's time zone, whatever became of them.</summary>
    internal static Task<int> CountTodayAsync(ApplicationDbContext db, string userId, CancellationToken cancellationToken)
    {
        var midnight = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(AppClock.Today, DateTimeKind.Unspecified), AppClock.TimeZone);
        return db.AiRuns.CountAsync(x => x.UserId == userId && x.CreatedAt >= midnight, cancellationToken);
    }

    private async Task<IReadOnlyList<AiUsageRow>> GetUsageAsync(CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        var from = DateTime.UtcNow.AddDays(-UsageDays);
        var groups = await db.AiRuns.AsNoTracking()
            .Where(x => x.UserId == userId && x.CreatedAt >= from)
            .GroupBy(x => new { x.ConnectionName, x.ConnectionKind, x.Model })
            .Select(g => new
            {
                g.Key.ConnectionName,
                g.Key.ConnectionKind,
                g.Key.Model,
                Runs = g.Count(),
                Failed = g.Count(x => x.Outcome != AiTaskService.OutcomeOk),
                Input = g.Sum(x => x.InputTokens),
                Output = g.Sum(x => x.OutputTokens),
                Time = g.Average(x => (double)x.DurationMs)
            })
            .ToListAsync(cancellationToken);
        return groups
            .OrderByDescending(x => x.Runs)
            .Select(x => new AiUsageRow(x.ConnectionName, x.Model, x.Runs, x.Failed, x.Input, x.Output, (long)x.Time, AiPricing.Estimate(x.ConnectionKind, x.Model, x.Input, x.Output), AiConnectionKinds.IsCli(x.ConnectionKind)))
            .ToList();
    }

    private async Task<(AiCheckView View, string Result)> AskAsync(AiTarget target, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(CheckLimit);
        IReadOnlyList<AiModelInfo> models;
        try
        {
            models = await connectors.Get(target.Kind).GetModelsAsync(target, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (new AiCheckView(false, MessageOf(AiErrorKind.Timeout), []), nameof(AiErrorKind.Timeout));
        }
        catch (AiException ex)
        {
            // No list of models at this address: the address is wrong, not the model.
            var message = ex.Kind == AiErrorKind.ModelNotFound ? localizer["Ai.Error.WrongAddress"].Value : MessageOf(ex.Kind);
            return (new AiCheckView(false, message, []), ex.Kind.ToString());
        }

        var views = models.Select(x => new AiModelView(x.Id, x.Name)).ToList();
        if (target.Model.Length == 0)
        {
            return (new AiCheckView(true, localizer["Ai.Check.KeyOk", views.Count].Value, views), AiTaskService.OutcomeOk);
        }

        // Some servers list "models/name" for a model that is called "name".
        var known = views.Count == 0 || views.Any(x => x.Id == target.Model || x.Id.EndsWith("/" + target.Model, StringComparison.Ordinal));
        return known
            ? (new AiCheckView(true, localizer["Ai.Check.Ok", target.Model].Value, views), AiTaskService.OutcomeOk)
            : (new AiCheckView(false, localizer["Ai.Error.ModelNotListed", target.Model].Value, views), nameof(AiErrorKind.ModelNotFound));
    }

    // Checks the form. An empty key keeps the saved one only while the service it belongs to is the
    // same: a key must not go to another address because someone edited the address.
    private (string Name, AiTarget Target) Read(AiConnectionInput input, AiConnection? saved, bool needsModel)
    {
        if (!AiConnectionKinds.IsKnown(input.Kind) || !access.Kinds.Contains(input.Kind))
        {
            throw Fail("Ai.Validation.Kind");
        }

        var name = (input.Name ?? string.Empty).Trim();
        if (needsModel && name.Length is 0 or > MaxNameLength)
        {
            throw Fail("Ai.Validation.Name", MaxNameLength);
        }

        string? baseUrl = null;
        if (input.Kind == AiConnectionKinds.OpenAi && !string.IsNullOrWhiteSpace(input.BaseUrl))
        {
            baseUrl = AiEndpoint.Normalize(input.BaseUrl);
            if (baseUrl is null or { Length: > 300 })
            {
                throw Fail("Ai.Validation.BaseUrl");
            }

            if (!access.IsTargetAllowed(input.Kind, baseUrl))
            {
                throw Fail("Ai.TargetNotAllowed");
            }
        }

        var model = (input.Model ?? string.Empty).Trim();
        if ((needsModel && model.Length == 0) || model.Length > MaxModelLength)
        {
            throw Fail("Ai.Validation.Model");
        }

        var effort = string.IsNullOrWhiteSpace(input.Effort) ? null : input.Effort.Trim();
        if (effort is not null && !AiEfforts.IsKnown(effort))
        {
            throw Fail("Ai.Validation.Effort");
        }

        if (AiConnectionKinds.IsCli(input.Kind))
        {
            // It becomes an argument of the program: it must not read as an option.
            return model.Length == 0 || ModelName().IsMatch(model)
                ? (name, new AiTarget(input.Kind!, null, model, effort, null))
                : throw Fail("Ai.Validation.Model");
        }

        var secret = input.Secret?.Trim();
        if (string.IsNullOrEmpty(secret) && saved?.ProtectedSecret is { } kept && saved.Kind == input.Kind && saved.BaseUrl == baseUrl)
        {
            secret = secrets.Unprotect(currentUser.UserId, kept) ?? throw Fail("Ai.SecretUnreadable");
        }

        if (string.IsNullOrEmpty(secret))
        {
            secret = baseUrl is null ? throw Fail("Ai.Validation.Secret") : null;
        }
        else if (secret.Length > 500 || secret.Any(x => char.IsControl(x) || char.IsWhiteSpace(x) || x > 126))
        {
            throw Fail("Ai.Validation.SecretForm");
        }

        return (name, new AiTarget(input.Kind!, baseUrl, model, effort, secret));
    }

    /// <param name="local">False on the IIS site: nothing there may touch the server's own files or open its MCP address, whatever is stored.</param>
    private static AiRules Clean(AiRules rules, bool local) => new()
    {
        Enabled = rules.Enabled,
        BlockedProjects = (rules.BlockedProjects ?? [])
            .Select(x => (x ?? string.Empty).Trim().ToUpperInvariant())
            .Where(x => x.Length is > 0 and <= 40)
            .Distinct(StringComparer.Ordinal)
            .Take(200)
            .ToList(),
        DailyLimit = Math.Clamp(rules.DailyLimit, 1, AiRules.MaxDailyLimit),
        MaxParallel = Math.Clamp(rules.MaxParallel, 1, AiRules.MaxParallelLimit),
        FeatureConnections = (rules.FeatureConnections ?? []).Where(x => AiFeatures.Selectable.Contains(x.Key) && x.Value > 0).ToDictionary(),
        SourceEnabled = local && rules.SourceEnabled && !string.IsNullOrEmpty(rules.SourceFolder),
        SourceFolder = local ? rules.SourceFolder : null,
        EstimateTrial = rules.EstimateTrial,
        AssistantAuto = rules.AssistantAuto,
        AgentWorkspace = local ? rules.AgentWorkspace : null,
        AgentNotify = rules.AgentNotify,
        AgentParallel = Math.Clamp(rules.AgentParallel, 1, AiRules.MaxAgentParallel),
        AgentSplit = (rules.AgentSplit ?? []).Where(x => x.Key.Length is > 0 and <= 100).Take(200).ToDictionary(),
        Mcp = new McpRules { Enabled = local && rules.Mcp?.Enabled == true, ToolsOff = (rules.Mcp?.ToolsOff ?? []).Where(McpTools.IsKnown).Distinct(StringComparer.Ordinal).ToList() }
    };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/\[\]-]*\z")]
    private static partial Regex ModelName();

    private AiConnectionView View(AiConnection x) => new(
        x.Id, x.Name, x.Kind, x.BaseUrl, x.Model, x.Effort, x.ProtectedSecret is not null, x.IsEnabled,
        x.CheckedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null,
        x.CheckResult,
        Enum.TryParse<AiErrorKind>(x.CheckResult, out var kind) ? MessageOf(kind) : null);

    private IQueryable<AiConnection> Mine()
    {
        var userId = currentUser.UserId;
        return db.AiConnections.Where(x => x.UserId == userId);
    }

    private async Task<AiConnection> FindAsync(int id, CancellationToken cancellationToken) =>
        await Mine().FirstOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw Fail("Ai.NotFound");

    private AiUserException Fail(string key, params object[] args) => new(localizer[key, args].Value);
}
