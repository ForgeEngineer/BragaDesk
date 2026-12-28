<#
.SYNOPSIS
    Makes one folder that is ready to upload to your server: the API and the app, with its web.config.

.DESCRIPTION
    Builds the app for the browser and the API (Release), puts both together, and writes web.config with the settings of your
    server. Then it looks through the folder and stops if there is anything in it that must not leave this computer: a test tool,
    launchSettings.json, development settings, sample data, or a secret of yours. It uploads nothing and changes no database.
    With Demo__Enabled in the settings file it is the public demo (step 12 of docs\DEPLOY.md), and the script says so.
    Prints the version and the size. docs\DEPLOY.md has all the steps.

    The folder is in "publish", which git ignores. After you gave it settings it holds passwords: don't send it to anybody.

.PARAMETER Settings
    The file with the settings of your server, made from docs\server-settings.example.json and kept OUTSIDE this repository. Its
    values go into web.config and are never printed. Without it web.config says CHANGE_ME, and the script says where.
.PARAMETER Output
    Another folder for the result. It must be new or empty.

.EXAMPLE
    .\tools\publish.ps1 -Settings C:\private\server-settings.json
#>
param(
    [string] $Settings,
    [string] $Output
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')
. (Join-Path $PSScriptRoot 'lib\server-settings.ps1')

$values = @{}
if ($Settings) { $values = Read-ServerSettings $Settings } # first, so a mistake shows before the long part

if ((Get-Content (Join-Path $PwaDir 'src\app\app-info.ts') -Raw) -notmatch "APP_VERSION = '([^']+)'") { throw 'The version was not found in app-info.ts.' }
$version = $Matches[1]
if (-not $Output) { $Output = Join-Path $RepoRoot ('publish\bragadesk-{0}-{1:yyyyMMdd-HHmmss}' -f $version, (Get-Date)) }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ((Test-Path -LiteralPath $Output) -and (Get-ChildItem -LiteralPath $Output -Force)) { throw "The folder is not empty: $Output" }

function Invoke-Step([string] $What, [scriptblock] $Command) {
    Write-Host "$What..."
    $preference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue' # warnings on stderr are not failures; the exit code decides
    try { $lines = & $Command 2>&1 | ForEach-Object { "$_" } } finally { $ErrorActionPreference = $preference }
    if ($LASTEXITCODE -ne 0) { $lines | Write-Host; throw "$What failed (exit code $LASTEXITCODE)." }
}

$done = $false
try {
    Install-NpmPackages $PwaDir 'the PWA packages'
    Push-Location $PwaDir
    try { Invoke-Step 'Building the app for the browser' { npm.cmd run build } } finally { Pop-Location }

    # Without a program file of its own, so it runs on a 32-bit and on a 64-bit application pool. The paths of this computer stay out of it.
    Invoke-Step 'Building the API' {
        dotnet publish $ApiDir -c Release -o $Output --nologo -v q -p:UseAppHost=false -p:ContinuousIntegrationBuild=true "-p:PathMap=$RepoRoot=/_"
    }

    $site = Join-Path $Output 'wwwroot'
    $built = Join-Path $PwaDir 'dist\bragadesk-pwa'
    $null = New-Item -ItemType Directory -Force $site, (Join-Path $Output 'logs')
    Copy-Item (Join-Path $built 'browser\*') $site -Recurse -Force
    foreach ($file in 'index.html', 'ngsw.json', 'ngsw-worker.js') { if (-not (Test-Path (Join-Path $site $file))) { throw "The app for the browser is not complete: $file is missing." } }
    Copy-Item (Join-Path $RepoRoot 'LICENSE.md'), (Join-Path $RepoRoot 'THIRD-PARTY-NOTICES.md'), (Join-Path $built '3rdpartylicenses.txt') $Output
    Copy-Item (Join-Path $PSScriptRoot 'server\logs-readme.txt') (Join-Path $Output 'logs\readme.txt')
    $missing = Write-WebConfig (Join-Path $PSScriptRoot 'server\web.config') (Join-Path $Output 'web.config') $values

    $problems = Find-PublishProblems $Output (Get-LocalSecrets)
    if ($problems.Count) {
        Write-Host 'STOPPED. This must not go to a server:' -ForegroundColor Red
        $problems | ForEach-Object { Write-Host "  $_" }
        throw 'Nothing was made.'
    }
    $done = $true
}
finally {
    # Half a folder, or one with something private in it, must not be uploaded by mistake.
    if (-not $done -and (Test-Path -LiteralPath $Output)) { Remove-Item -LiteralPath $Output -Recurse -Force }
}

# Not part of the app: uploaded for the minutes of an update, see docs\DEPLOY.md.
Copy-Item (Join-Path $PSScriptRoot 'server\app_offline.htm') (Split-Path -Parent $Output) -Force

$files = @(Get-ChildItem -LiteralPath $Output -Recurse -File)
Write-Host ''
Write-Host ('BragaDesk {0} is ready: {1} files, {2:N1} MB' -f $version, $files.Count, (($files | Measure-Object Length -Sum).Sum / 1MB)) -ForegroundColor Green
Write-Host $Output
if (Test-DemoSettings $values) {
    Write-Host ''
    Write-Host 'This is the PUBLIC DEMO. It works only with a database of its own, which is empty at the first start. It deletes accounts by itself.' -ForegroundColor Yellow
    $unused = @(Get-UnusedDemoSettings $values)
    if ($unused.Count) { Write-Host "Left out of web.config, because the demo never uses them: $($unused -join ', ')" -ForegroundColor Yellow }
}
if ($missing.Count) {
    Write-Host ''
    Write-Host 'Still to fill in, in web.config or in your settings file. The app does not start before:' -ForegroundColor Yellow
    $missing | ForEach-Object { Write-Host "  $_" }
}
if (-not $values['Proxy__Networks']) { Write-Host 'Proxy__Networks is not set. Behind Cloudflare it is needed, see docs\DEPLOY.md.' -ForegroundColor Yellow }
