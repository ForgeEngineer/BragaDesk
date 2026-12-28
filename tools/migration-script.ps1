<#
.SYNOPSIS
    Writes one SQL file that creates or updates the tables, to run in pgAdmin. Only for whoever wants to do this by hand.

.DESCRIPTION
    Normally nobody needs it: the app makes and updates its tables when it starts. With Database__UpdateAtStart=false it doesn't, and
    then this file does it.

    The same file is for an empty database and for one of any older version: it looks at what was done already and does only the
    rest, so running it twice changes nothing. Each step is done completely or not at all. This script connects to no database.
    Make a backup before you run the file (docs\DEPLOY.md).

.PARAMETER Output
    Another place for the file. Normally: publish\database-{version}.sql, which git ignores.

.EXAMPLE
    .\tools\migration-script.ps1
#>
param([string] $Output)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')

if ((Get-Content (Join-Path $PwaDir 'src\app\app-info.ts') -Raw) -notmatch "APP_VERSION = '([^']+)'") { throw 'The version was not found in app-info.ts.' }
$version = $Matches[1]
if (-not $Output) { $Output = Join-Path $RepoRoot "publish\database-$version.sql" }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$null = New-Item -ItemType Directory -Force (Split-Path -Parent $Output)

$project = Join-Path $RepoRoot 'src\BragaDesk.Infrastructure\BragaDesk.Infrastructure.csproj'
$made = Join-Path ([IO.Path]::GetTempPath()) "bd-migrations-$([Guid]::NewGuid().ToString('N')).sql"
$before = $env:ConnectionStrings__DefaultConnection
# The tool wants a connection string, but writing the file connects to nothing. This one leads nowhere, to be sure.
$env:ConnectionStrings__DefaultConnection = 'Host=localhost;Port=1;Database=nowhere;Username=nobody;Password=none'
try {
    Write-Host 'Writing the file...'
    $ErrorActionPreference = 'Continue' # warnings on stderr are not failures; the exit code decides
    $lines = & dotnet ef migrations script --idempotent --output $made --project $project --startup-project $project --context AppDbContext 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { $lines | Write-Host; throw 'The file could not be made. If the tool dotnet-ef is missing, install it: dotnet tool install --global dotnet-ef --version "10.0.*"' }
    $ErrorActionPreference = 'Stop'

    $head = @"
-- The tables of BragaDesk $version, made by tools/migration-script.ps1.
-- Make a backup first. Then open this file in the Query Tool of pgAdmin, on the right database, and press Execute (F5).
-- For an empty database and for one of any older version. Running it again changes nothing.
-- If it stops with an error, everything before that step is done and stays: run ROLLBACK; and then this file again.


"@
    $foot = @'

-- What pgAdmin shows at the end: the newest step. It must be the last one of this file.
SELECT "MigrationId" AS "Newest step", 'The tables are ready.' AS "Result" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;
'@
    # Hand-written SQL in a migration may end without a ";". Alone that is fine, but not inside the blocks of this file. On a line of
    # its own, in case the last line is a comment.
    $sql = [regex]::Replace([IO.File]::ReadAllText($made).Trim(), '([^;\s])\s*\n(\s*END IF;)', "`$1`r`n    ;`r`n`$2")

    # Without the invisible mark at the start that some programs take for part of the first word.
    [IO.File]::WriteAllText($Output, $head + $sql + "`r`n" + $foot, (New-Object Text.UTF8Encoding $false))
}
finally {
    $env:ConnectionStrings__DefaultConnection = $before
    Remove-Item -LiteralPath $made -ErrorAction SilentlyContinue
}

Write-Host "Ready for version ${version}:" -ForegroundColor Green
Write-Host $Output
