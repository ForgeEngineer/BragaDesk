<#
.SYNOPSIS
    Backs up the BragaDesk database with pg_dump to a folder outside the repository.

.DESCRIPTION
    Reads the connection from launchSettings.json (never printed) and only reads from the database. The file is
    checked with pg_restore before it gets its final name, so a file ending in .dump is always a complete backup.

    To restore one into a NEW, empty database:
      createdb -U postgres bragadesk_restored
      pg_restore -U postgres -d bragadesk_restored "<file>.dump"

.PARAMETER Destination
    Folder for the backups. Default: Documents\BragaDesk-backups.
.PARAMETER Database
    Another database on the same server. Default: the one in launchSettings.json.
.PARAMETER LaunchProfile
    The profile of launchSettings.json to ask first. dev.ps1 says "https", because that is the one it starts.
#>
param(
    [string] $Destination = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'BragaDesk-backups'),
    [string] $Database,
    [string] $LaunchProfile
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')

$Destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$inside = ($Destination.TrimEnd('\') + '\').StartsWith($RepoRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)
if ($inside) { throw 'Choose a folder outside the repository: a backup holds real customer data.' }

$settings = Get-DatabaseSettings (Get-ConnectionString (Get-LaunchSettings) $LaunchProfile)
if (-not $Database) { $Database = $settings.Database }
if (-not $Database) { throw 'The connection string names no database.' }

New-Item -ItemType Directory -Force $Destination | Out-Null
$file = Join-Path $Destination ('{0}-{1:yyyy-MM-dd-HHmmss}.dump' -f $Database, (Get-Date))
$partial = "$file.partial"

try {
    Invoke-Postgres pg_dump $settings @('--format=custom', "--file=$partial", "--dbname=$Database")

    # pg_restore --list reads the whole table of contents; it connects to nothing.
    $entries = & (Find-PostgresTool pg_restore) --list $partial
    if ($LASTEXITCODE -ne 0 -or -not ($entries -match 'TABLE DATA')) { throw 'The backup could not be read back.' }
    Move-Item $partial $file
}
finally {
    if (Test-Path $partial) { Remove-Item $partial }
}

$size = '{0:N0} KB' -f ((Get-Item $file).Length / 1KB)
Write-Host "Backup of $Database saved ($size):" -ForegroundColor Green
Write-Host $file
