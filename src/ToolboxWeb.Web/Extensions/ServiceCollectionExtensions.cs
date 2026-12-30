using Microsoft.AspNetCore.Identity;
using ToolboxWeb.Web.Infrastructure.Agents;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Infrastructure.Ai.Cli;
using ToolboxWeb.Web.Infrastructure.Ai.Mcp;
using ToolboxWeb.Web.Infrastructure.Excel;
using ToolboxWeb.Web.Infrastructure.DacFx;
using ToolboxWeb.Web.Infrastructure.Jira;
using ToolboxWeb.Web.Infrastructure.Notes;
using ToolboxWeb.Web.Infrastructure.SqlProfiler;
using ToolboxWeb.Web.Infrastructure.SqlSchema;
using ToolboxWeb.Web.Infrastructure.Sync;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.Services.Agents;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.Services.Ai.Mcp;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddToolboxServices(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IActivityLogService, ActivityLogService>();
        // Stateless wrapper over the persisted Data Protection key ring.
        services.AddSingleton<INoteSecretProtector, NoteSecretProtector>();
        services.AddScoped<INoteService, NoteService>();
        services.AddScoped<IChecklistService, ChecklistService>();
        services.AddScoped<IQuickLinkService, QuickLinkService>();
        services.AddScoped<IQuickSearchService, QuickSearchService>();
        services.AddScoped<IPromptTemplateService, PromptTemplateService>();
        services.AddScoped<IFocusSessionService, FocusSessionService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<ITabulatorTaskService, TabulatorTaskService>();
        services.AddScoped<IUserProfileService, UserProfileService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IDataTransferService, DataTransferService>();
        // Backups and syncing with the desktop (docs/BACKUP_SYNC.md).
        services.AddScoped<ISyncRecordStore, SyncRecordStore>();
        services.AddScoped<IDataRestoreService, DataRestoreService>();
        services.AddScoped<ISyncConflictService, SyncConflictService>();
        services.AddScoped<IUserBackupService, UserBackupService>();
        services.AddOptions<BackupOptions>().BindConfiguration("Backup");
        services.AddOptions<SyncOptions>().BindConfiguration("Sync");
        services.AddScoped<ISyncDeviceService, SyncDeviceService>();
        services.AddScoped<ISyncServerService, SyncServerService>();
        services.AddSingleton<SyncGate>();
        services.AddSingleton<ISyncRemoteFactory, SyncRemoteFactory>();
        services.AddScoped<ISyncClientService, SyncClientService>();
        services.AddScoped<IExcelReportService, AsposeExcelReportService>();
        services.AddSingleton<IJiraClientFactory, JiraClientFactory>();
        services.AddSingleton<IJiraSessionStore, JiraSessionStore>();
        services.AddScoped<IJiraAuthService, JiraAuthService>();
        services.AddScoped<IJiraCatalogService, JiraCatalogService>();
        services.AddSingleton<JiraCatalogProgress>();
        services.AddScoped<IJiraStatisticsService, JiraStatisticsService>();
        services.AddSingleton<JiraStatSyncRuns>();
        services.AddScoped<IJiraWorkService, JiraWorkService>();
        services.AddScoped<IJiraSearchService, JiraSearchService>();
        services.AddScoped<IJiraIssueService, JiraIssueService>();
        services.AddScoped<IJiraRequestService, JiraRequestService>();
        services.AddScoped<IJiraTransitionService, JiraTransitionService>();
        services.AddScoped<IJiraSubtaskService, JiraSubtaskService>();
        services.AddScoped<IJiraWorklogService, JiraWorklogService>();
        services.AddScoped<IJiraScheduleService, JiraScheduleService>();
        services.AddScoped<IJiraTreeService, JiraTreeService>();
        services.AddScoped<IJiraIssueCreateService, JiraIssueCreateService>();
        services.AddScoped<IUserClaimsPrincipalFactory<Domain.ApplicationUser>, ToolboxUserClaimsPrincipalFactory>();

        // AI (docs/AI_PLAN.md): the connectors hold no state; previews and running requests outlive a page request.
        services.AddOptions<AiOptions>().BindConfiguration("Ai");
        services.AddScoped<AiAccess>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IAiSecretProtector, AiSecretProtector>();
        services.AddSingleton<AnthropicConnector>();
        services.AddSingleton<OpenAiConnector>();
        services.AddSingleton<IAiCliPrograms>(_ => new AiCliPrograms());
        services.AddSingleton<CodexCliConnector>();
        services.AddSingleton<ClaudeCliConnector>();
        services.AddSingleton<IAiConnectorFactory, AiConnectorFactory>();
        services.AddSingleton<AiPreviewStore>();
        services.AddSingleton<AiRunGate>();
        services.AddScoped<IAiConnectionService, AiConnectionService>();
        services.AddScoped<IAiTaskService, AiTaskService>();
        services.AddScoped<IAiJiraService, AiJiraService>();
        services.AddScoped<IJiraReadTools, JiraReadTools>();
        services.AddSingleton<AiAssistantStore>();
        services.AddScoped<IAiAssistantService, AiAssistantService>();
        services.AddScoped<McpCaller>();
        services.AddScoped<IMcpAccessService, McpAccessService>();
        services.AddScoped<IMcpToolHost, McpJiraTools>();

        // The AI work screen (docs/AI_WORK_PLAN.md, desktop only): what was read from the workspace outlives a page request.
        services.AddSingleton<AgentWorkspace>();
        services.AddSingleton<DossierStore>();
        services.AddSingleton<IGitReader, GitReader>();
        services.AddScoped<IAgentWorkService, AgentWorkService>();
        services.AddScoped<IAgentIssueService, AgentIssueService>();
        services.AddSingleton<AgentHookSetup>();
        services.AddSingleton<AgentLive>();
        services.AddSingleton<IAgentNotifier, AgentNotifier>();
        services.AddScoped<IAgentSessionService, AgentSessionService>();
        services.AddSingleton<AgentRunProgram>();
        services.AddSingleton<WorkspacePictures>();
        services.AddSingleton<AgentRunBackup>();
        services.AddSingleton<AgentRunWorker>();
        services.AddScoped<IAgentRunService, AgentRunService>();
        services.AddSingleton<GitWorktrees>();
        services.AddScoped<IAgentBranchService, AgentBranchService>();
        services.AddScoped<IAgentCompareService, AgentCompareService>();

        services.AddOptions<SqlSchemaOptions>().BindConfiguration("SchemaCompare");
        services.AddOptions<ToolboxWeb.Web.Infrastructure.Files.FilesOptions>().BindConfiguration("Files");
        services.AddScoped<ToolboxWeb.Web.Infrastructure.Files.FilesAccess>();
        services.AddScoped<ToolboxWeb.Web.Services.Files.IFileWorkspaceService, ToolboxWeb.Web.Services.Files.FileWorkspaceService>();
        services.AddSingleton<ToolboxWeb.Web.Services.Files.FileTrashService>();
        services.AddSingleton<ToolboxWeb.Web.Services.Files.FileWatchService>();
        services.AddSingleton<ToolboxWeb.Web.Services.Files.FileChangeFeed>();
        services.AddHostedService<ToolboxWeb.Web.Services.Files.FileTrashCleanupService>();
        services.AddScoped<ISqlConnectionStringFactory, SqlConnectionStringFactory>();
        services.AddScoped<ISqlSchemaReader, SqlSchemaReader>();
        services.AddScoped<ISchemaComparer, SchemaComparer>();
        services.AddScoped<ISyncScriptGenerator, SyncScriptGenerator>();
        services.AddSingleton<ISchemaCompareResultStore, SchemaCompareResultStore>();
        services.AddScoped<ISchemaCompareService, SchemaCompareService>();

        // DacFx engine: stateless, so a singleton. The session store outlives requests
        // because a comparison stays alive while the user ticks rows.
        services.AddSingleton<IDacFxCompareEngine, DacFxCompareEngine>();
        services.AddSingleton<ISchemaCompareSessionStore, SchemaCompareSessionStore>();
        services.AddScoped<IDacFxSchemaCompareService, DacFxSchemaCompareService>();

        // SQL profiler. The store is a singleton because a capture outlives the request that
        // started it and must be reachable to stop and clean up.
        services.AddSingleton<IXEventSessionManager, XEventSessionManager>();
        services.AddSingleton<IProcedureStatsReader, ProcedureStatsReader>();
        services.AddSingleton<ISqlProfilerSessionStore, SqlProfilerSessionStore>();
        services.AddScoped<ISqlProfilerService, SqlProfilerService>();
        services.AddHostedService<SqlProfilerJanitor>();

        return services;
    }
}
