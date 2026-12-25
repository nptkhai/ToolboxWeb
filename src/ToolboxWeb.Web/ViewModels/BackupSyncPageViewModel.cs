using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services.Backup;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Web.ViewModels;

/// <summary>The page "Backup and sync" (/backup-sync.html), on the IIS site and on a desktop.</summary>
public sealed class BackupSyncPageViewModel
{
    public bool IsDesktop { get; init; }

    /// <summary>An ended desktop license: backups can be made and downloaded, nothing is written.</summary>
    public bool IsReadOnly { get; init; }

    public IReadOnlyList<UserBackupInfo> Backups { get; init; } = [];
    public IReadOnlyList<SyncConflictView> Conflicts { get; init; } = [];

    /// <summary>Site only: the desktops linked to this account.</summary>
    public IReadOnlyList<SyncDeviceView> Devices { get; init; } = [];

    /// <summary>Desktop only: the site this computer is linked to.</summary>
    public DeviceSyncSettings? Link { get; init; }

    /// <summary>A <see cref="SyncErrors"/> code of the form that was just sent.</summary>
    public string? LinkError { get; init; }
}
