using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Enums;

namespace ToolboxWeb.Web.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Note> Notes => Set<Note>();
    public DbSet<ChecklistItem> ChecklistItems => Set<ChecklistItem>();
    public DbSet<FocusSession> FocusSessions => Set<FocusSession>();
    public DbSet<QuickLink> QuickLinks => Set<QuickLink>();
    public DbSet<PromptTemplate> PromptTemplates => Set<PromptTemplate>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<TabulatorTask> TabulatorTasks => Set<TabulatorTask>();
    public DbSet<JiraCatalog> JiraCatalogs => Set<JiraCatalog>();
    public DbSet<JiraStatSnapshot> JiraStatSnapshots => Set<JiraStatSnapshot>();
    public DbSet<FileRoot> FileRoots => Set<FileRoot>();
    public DbSet<AiConnection> AiConnections => Set<AiConnection>();
    public DbSet<AiSettings> AiSettings => Set<AiSettings>();
    public DbSet<AiRun> AiRuns => Set<AiRun>();
    public DbSet<AiMcpClient> AiMcpClients => Set<AiMcpClient>();
    public DbSet<AgentSession> AgentSessions => Set<AgentSession>();
    public DbSet<AgentEvent> AgentEvents => Set<AgentEvent>();
    public DbSet<AgentIssue> AgentIssues => Set<AgentIssue>();
    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();
    public DbSet<SyncDevice> SyncDevices => Set<SyncDevice>();
    public DbSet<SyncRequest> SyncRequests => Set<SyncRequest>();
    public DbSet<SyncBaseItem> SyncBaseItems => Set<SyncBaseItem>();
    public DbSet<SyncConflict> SyncConflicts => Set<SyncConflict>();

    /// <summary>
    /// On while items from another copy or a backup are written (SyncRecordStore): they keep the
    /// change time they come with.
    /// </summary>
    internal bool KeepChangeTimes { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Counting a use is not a change of the item: it would win over a real edit on the other side.
    private static readonly HashSet<string> Counters =
        [nameof(QuickLink.OpenCount), nameof(QuickLink.LastOpenedAt), nameof(PromptTemplate.UseCount), nameof(PromptTemplate.LastUsedAt)];

    private void StampChanges()
    {
        if (KeepChangeTimes)
        {
            return;
        }

        ChangeTracker.DetectChanges();
        var now = DateTime.UtcNow;
        // New rows already carry the time they were made.
        foreach (var entry in ChangeTracker.Entries<ISyncItem>().ToList())
        {
            var changed = entry.State == EntityState.Modified && entry.Properties.Any(x => x.IsModified && !Counters.Contains(x.Metadata.Name))
                // The server fields of a note are an owned entry of their own.
                || entry.State is EntityState.Modified or EntityState.Unchanged
                    && entry.References.Any(x => x.TargetEntry is { State: EntityState.Modified or EntityState.Added } target && target.Metadata.IsOwned());
            if (changed)
            {
                entry.Entity.ChangedAtUtc = now;
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Note>(entity =>
        {
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Content).IsRequired();
            entity.Property(x => x.Tags).HasMaxLength(250);

            // Rows that existed before formats were introduced become Text. The sentinel says
            // "Text means use the column default", which is also Text, so inserts are unaffected
            // and EF does not warn that the CLR default (0) is not a real format.
            entity.Property(x => x.Format)
                .HasDefaultValue(NoteFormat.Text)
                .HasSentinel(NoteFormat.Text);

            entity.HasIndex(x => new { x.UserId, x.IsPinned, x.UpdatedAt });
            entity.HasIndex(x => new { x.UserId, x.ParentId });

            // Deleting a group deletes its sub-notes with it.
            entity.HasOne(x => x.Parent)
                .WithMany(x => x.Children)
                .HasForeignKey(x => x.ParentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.OwnsOne(x => x.Server, server =>
            {
                server.Property(x => x.Host).HasMaxLength(200);
                server.Property(x => x.Username).HasMaxLength(128);
                server.Property(x => x.Database).HasMaxLength(128);
            });

            // Always materialised (possibly empty), so callers never have to null-check it.
            entity.Navigation(x => x.Server).IsRequired();
        });

        builder.Entity<ChecklistItem>(entity =>
        {
            entity.Property(x => x.Title).HasMaxLength(180).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.Priority).HasConversion<int>();
            entity.HasIndex(x => new { x.UserId, x.Status, x.DueDate });
        });

        builder.Entity<JiraCatalog>(entity =>
        {
            entity.Property(x => x.BaseUrl).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Kind).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Data).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.BaseUrl, x.Kind }).IsUnique();
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<JiraStatSnapshot>(entity =>
        {
            entity.Property(x => x.BaseUrl).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Data).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.BaseUrl, x.Year }).IsUnique();
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<FileRoot>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Path).HasMaxLength(1024).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.SortOrder });
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AiConnection>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.BaseUrl).HasMaxLength(300);
            entity.Property(x => x.Model).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Effort).HasMaxLength(20);
            entity.Property(x => x.CheckResult).HasMaxLength(40);
            entity.HasIndex(x => new { x.UserId, x.SortOrder });
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AiSettings>(entity =>
        {
            entity.Property(x => x.Data).IsRequired();
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AiRun>(entity =>
        {
            entity.Property(x => x.Feature).HasMaxLength(40).IsRequired();
            entity.Property(x => x.ConnectionName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.ConnectionKind).HasMaxLength(20);
            entity.Property(x => x.Model).HasMaxLength(120).IsRequired();
            entity.Property(x => x.IssueKey).HasMaxLength(60);
            entity.Property(x => x.Outcome).HasMaxLength(40).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AiMcpClient>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.App).HasMaxLength(20).IsRequired();
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.LastTool).HasMaxLength(40);
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AgentSession>(entity =>
        {
            entity.Property(x => x.SessionId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Folder).HasMaxLength(400).IsRequired();
            entity.Property(x => x.IssueKey).HasMaxLength(60);
            entity.Property(x => x.LinkedBy).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Steps).HasMaxLength(40);
            entity.Property(x => x.State).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(80);
            entity.HasIndex(x => new { x.UserId, x.SessionId }).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.LastAt });
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AgentEvent>(entity =>
        {
            entity.Property(x => x.IssueKey).HasMaxLength(60);
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Text).HasMaxLength(400).IsRequired();
            entity.Property(x => x.ToolUseId).HasMaxLength(80);
            entity.HasIndex(x => new { x.AgentSessionId, x.Id });
            entity.HasIndex(x => new { x.IssueKey, x.Id });
            entity.HasOne(x => x.Session).WithMany().HasForeignKey(x => x.AgentSessionId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AgentRun>(entity =>
        {
            entity.Property(x => x.IssueKey).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Workflow).HasMaxLength(20).IsRequired().HasDefaultValue(Infrastructure.Agents.AgentWorkflow.DocsId);
            entity.Property(x => x.Steps).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Command).HasMaxLength(400).IsRequired();
            entity.Property(x => x.State).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(80);
            entity.Property(x => x.SessionId).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.QueuedAt });
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // Of this computer, like the runs: it names repositories and prompts of its work folder.
        builder.Entity<AgentIssue>(entity =>
        {
            entity.Property(x => x.IssueKey).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Workflow).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Sources).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.IssueKey }).IsUnique();
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // Each of these names the same item in every copy of Toolkit (docs/BACKUP_SYNC.md).
        builder.Entity<Note>().HasIndex(x => new { x.UserId, x.SyncId }).IsUnique();
        builder.Entity<ChecklistItem>().HasIndex(x => new { x.UserId, x.SyncId }).IsUnique();
        builder.Entity<FocusSession>().HasIndex(x => new { x.UserId, x.SyncId }).IsUnique();
        builder.Entity<QuickLink>().HasIndex(x => new { x.UserId, x.SyncId }).IsUnique();
        builder.Entity<PromptTemplate>().HasIndex(x => new { x.UserId, x.SyncId }).IsUnique();
        builder.Entity<ActivityLog>().HasIndex(x => new { x.UserId, x.SyncId }).IsUnique();

        builder.Entity<SyncDevice>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.DeviceId).HasMaxLength(80);
            entity.Property(x => x.AppVersion).HasMaxLength(40);
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SyncRequest>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.BackupId).HasMaxLength(80);
            entity.Property(x => x.Outcome).HasMaxLength(20);
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasOne(x => x.SyncDevice).WithMany().HasForeignKey(x => x.SyncDeviceId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SyncBaseItem>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Key).HasMaxLength(300).IsRequired();
            entity.Property(x => x.LocalHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.RemoteHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.Kind, x.Key }).IsUnique();
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SyncConflict>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Key).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Data).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<FocusSession>(entity =>
        {
            entity.Property(x => x.Note).HasMaxLength(500);
            entity.HasIndex(x => new { x.UserId, x.CompletedAt });
            entity.HasOne(x => x.ChecklistItem)
                .WithMany()
                .HasForeignKey(x => x.ChecklistItemId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<QuickLink>(entity =>
        {
            entity.Property(x => x.Title).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Url).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.GroupName).HasMaxLength(80);
            entity.HasIndex(x => new { x.UserId, x.GroupName, x.SortOrder });
        });

        builder.Entity<PromptTemplate>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(140).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(500);
            entity.Property(x => x.InputVariables).HasMaxLength(1000);
            entity.Property(x => x.OutputFormat).HasMaxLength(1000);
            entity.Property(x => x.Content).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.Category, x.UpdatedAt });
        });

        builder.Entity<ActivityLog>(entity =>
        {
            entity.Property(x => x.EntityId).HasMaxLength(80);
            entity.Property(x => x.Summary).HasMaxLength(300).IsRequired();
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
        });

        builder.Entity<TabulatorTask>(entity =>
        {
            entity.Property(x => x.Title).HasMaxLength(180).IsRequired();
            entity.Property(x => x.Note).HasMaxLength(1000);
            entity.Property(x => x.Budget).HasColumnType("decimal(18,2)");
            entity.HasIndex(x => new { x.UserId, x.Status, x.DueDate });
        });
    }
}
