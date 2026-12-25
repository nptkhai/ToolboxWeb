<#
.SYNOPSIS
    Puts the data of the IIS site back from a backup made by Toolkit (docs/BACKUP_SYNC.md).

.DESCRIPTION
    The backup is one of the files toolkit-server-<time>.zip in <data folder>\backups\system. It holds the
    database, the uploaded pictures and the Data Protection keys.

    Stop the site AND its application pool first: the script refuses to run while the database is open.
    What is there now is not deleted. It is moved to <data folder>\before-restore-<time>, so the restore
    can be undone by moving it back.

.EXAMPLE
    .\restore-server.ps1 -Backup D:\WEBSITE\TOOLBOX_DATA\backups\system\toolkit-server-20261225-020000.zip -DataFolder D:\WEBSITE\TOOLBOX_DATA
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Backup,
    [Parameter(Mandatory = $true)][string]$DataFolder,
    # Only when Storage:* in appsettings.Production.json names other places.
    [string]$DatabaseFile = (Join-Path $DataFolder 'app.db'),
    [string]$UploadsFolder = (Join-Path $DataFolder 'uploads'),
    [string]$KeysFolder = (Join-Path $DataFolder 'DataProtectionKeys'),
    # Do not ask before changing anything.
    [switch]$Yes
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not (Test-Path -LiteralPath $Backup -PathType Leaf)) { throw "The backup '$Backup' does not exist." }
if (-not (Test-Path -LiteralPath $DataFolder -PathType Container)) { throw "The data folder '$DataFolder' does not exist." }
$Backup = (Resolve-Path -LiteralPath $Backup).Path
$DataFolder = (Resolve-Path -LiteralPath $DataFolder).Path

# A running site would go on writing into the old files.
foreach ($file in $DatabaseFile, "$DatabaseFile-wal") {
    if (Test-Path -LiteralPath $file) {
        try { [System.IO.File]::Open($file, 'Open', 'ReadWrite', 'None').Dispose() }
        catch { throw "'$file' is in use. Stop the site and its application pool in IIS, then run this again." }
    }
}

$time = Get-Date -Format 'yyyyMMdd-HHmmss'
$new = Join-Path $DataFolder "restore-$time"
$old = Join-Path $DataFolder "before-restore-$time"
$moved = New-Object System.Collections.ArrayList

try {
    # Unpacked and checked before anything in use is touched.
    [System.IO.Compression.ZipFile]::ExtractToDirectory($Backup, $new)
    $about = Join-Path $new 'backup.json'
    if (-not (Test-Path -LiteralPath $about)) { throw "'$Backup' is not a backup of a Toolkit site." }
    $info = Get-Content -LiteralPath $about -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($info.format -ne 'toolkit.server-backup' -or $info.version -ne 1) { throw "'$Backup' is not a backup this script knows." }
    if (-not (Test-Path -LiteralPath (Join-Path $new 'app.db'))) { throw "'$Backup' has no database in it." }

    Write-Host "Backup made (UTC): $($info.createdAtUtc), Toolkit $($info.appVersion)"
    Write-Host "Database:          $DatabaseFile"
    Write-Host "Pictures:          $UploadsFolder"
    Write-Host "Keys:              $KeysFolder"
    Write-Host "The data there now is moved to $old"
    if (-not $Yes) {
        $answer = Read-Host 'Everybody''s changes since that backup will be gone from the site. Type YES to go on'
        if ($answer -cne 'YES') { Write-Host 'Nothing was changed.'; return }
    }

    New-Item -ItemType Directory -Path $old | Out-Null
    foreach ($pair in @(
            @{ From = $DatabaseFile; Name = 'app.db'; Source = 'app.db' },
            @{ From = "$DatabaseFile-wal"; Name = 'app.db-wal' },
            @{ From = "$DatabaseFile-shm"; Name = 'app.db-shm' },
            @{ From = $UploadsFolder; Name = 'uploads'; Source = 'uploads' },
            @{ From = $KeysFolder; Name = 'DataProtectionKeys'; Source = 'keys' })) {
        if (Test-Path -LiteralPath $pair.From) {
            $aside = Join-Path $old $pair.Name
            Move-Item -LiteralPath $pair.From -Destination $aside
            [void]$moved.Add(@{ From = $pair.From; Aside = $aside })
        }
        if ($pair.Source -and (Test-Path -LiteralPath (Join-Path $new $pair.Source))) {
            Move-Item -LiteralPath (Join-Path $new $pair.Source) -Destination $pair.From
        }
    }

    Write-Host "Done. Start the application pool and the site. Linked desktops notice it: their next sync is shown before it runs."
    Write-Host "Once everything is in order, '$old' can be deleted. It holds personal data and keys."
}
catch {
    # Back to how it was.
    foreach ($item in $moved) {
        if (Test-Path -LiteralPath $item.From) { Remove-Item -LiteralPath $item.From -Recurse -Force }
        Move-Item -LiteralPath $item.Aside -Destination $item.From
    }
    if ((Test-Path -LiteralPath $old) -and -not (Get-ChildItem -LiteralPath $old -Force)) { Remove-Item -LiteralPath $old }
    throw
}
finally {
    if (Test-Path -LiteralPath $new) { Remove-Item -LiteralPath $new -Recurse -Force }
}
