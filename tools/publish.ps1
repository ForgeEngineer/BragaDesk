<#
.SYNOPSIS
    Makes one folder that is ready to upload to your server: the API and the app, with its web.config.

.DESCRIPTION
    Builds the app for the browser and the API (Release), puts both together, and writes web.config with the settings of your
    server. The first time it asks for them and keeps them in a file in your user folder, outside this repository; after that it asks
    nothing. Then it looks through the folder and stops if there is anything in it that must not leave this computer: a test tool,
    launchSettings.json, development settings, sample data, or a secret of yours. It uploads nothing and changes no database.
    At the end it says what to do next. docs\DEPLOY.md has all the steps.

    The folder is in "publish", which git ignores. It holds the passwords of your server: don't send it to anybody.

.PARAMETER Demo
    The public demo instead of a normal installation: with settings of its own and a database of its own. It deletes accounts by itself.
.PARAMETER Settings
    Asks nothing and uses this file, made from docs\server-settings.example.json and kept OUTSIDE this repository. Its values go into
    web.config and are never printed. What still says CHANGE_ME is named at the end. Here a demo may have its database on localhost, for
    a server that runs PostgreSQL itself.
.PARAMETER Output
    Another folder for the result. It must be new or empty.

.EXAMPLE
    .\tools\publish.ps1
.EXAMPLE
    .\tools\publish.ps1 -Demo
.EXAMPLE
    .\tools\publish.ps1 -Settings C:\private\server-settings.json
#>
param(
    [switch] $Demo,
    [string] $Settings,
    [string] $Output
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')
. (Join-Path $PSScriptRoot 'lib\server-settings.ps1')

# First, so a mistake shows before the long part.
$isFirst = $false
$file = $Settings
if (-not $file) {
    $file = Get-ServerSettingsPath $Demo
    if (-not (Test-Path -LiteralPath $file)) { New-ServerSettings $file $Demo; $isFirst = $true }
}
$values = Read-ServerSettings $file
$isDemo = Test-DemoSettings $values
if ($Demo -and -not $isDemo) { throw "These are not the settings of a demo: Demo__Enabled is not true in $file" }
if (-not $Settings -and $isDemo -and -not $Demo) { throw "Demo__Enabled is true in $file. For the public demo use -Demo, which has a file of its own." }
$connection = "$($values['ConnectionStrings__DefaultConnection'])"
if (-not $Settings -or ($connection -and $connection -notmatch 'CHANGE_ME')) {
    $wrong = Get-ConnectionProblem $connection $isDemo ([bool] $Settings)
    if ($wrong) { throw "$wrong Correct ConnectionStrings__DefaultConnection in $file" }
}
$unused = @(Get-UnusedDemoSettings $values)
if ($unused.Count) { Write-Host "Left out of web.config, because the demo never uses them: $($unused -join ', ')" -ForegroundColor Yellow }
if (-not $values['Proxy__Networks']) { Write-Host 'Proxy__Networks is not set. Behind Cloudflare it is needed, see docs\DEPLOY.md.' -ForegroundColor Yellow }

if ((Get-Content (Join-Path $PwaDir 'src\app\app-info.ts') -Raw) -notmatch "APP_VERSION = '([^']+)'") { throw 'The version was not found in app-info.ts.' }
$version = $Matches[1]
if (-not $Output) { $Output = Join-Path $RepoRoot ('publish\bragadesk-{0}{1}-{2:yyyyMMdd-HHmmss}' -f $(if ($isDemo) { 'demo-' }), $version, (Get-Date)) }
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

# Only what to do next, in three lines at most.
$site = "$($values['Client__Origin'])".TrimEnd('/')
Write-Host ''
if ($missing.Count) {
    Write-Host "1. Fill in $($missing -join ', '), in your settings file, and run this again." -ForegroundColor Yellow
    Write-Host "2. Then upload what is inside the new folder. This one is not complete: $Output"
}
elseif ($isFirst) {
    Write-Host "1. Upload what is inside this folder to the website folder of your hosting: $Output"
    if ($isDemo) { Write-Host "2. Open $site and press Look around. The first start makes the tables, which can take a minute." }
    else {
        Write-Host "2. Open $site and press Create an account. The first start makes the tables, which can take a minute."
        Write-Host "3. Write false for Auth__AllowRegistration, in web.config on the server and in $file"
    }
}
elseif ($Settings) {
    Write-Host "1. An update? $(if (-not $isDemo) { 'Make a backup of the database, and upload' } else { 'Upload' }) app_offline.htm from $(Split-Path -Parent $Output) first."
    Write-Host "2. Upload what is inside this folder to the website folder of your hosting: $Output"
    Write-Host "3. Delete app_offline.htm on the server, if it is there, and open $site. The app makes or updates its tables by itself."
}
else {
    Write-Host "1. $(if (-not $isDemo) { 'Make a backup of the database. ' })Upload app_offline.htm from $(Split-Path -Parent $Output) to the website folder."
    Write-Host "2. Upload what is inside this folder over the old files: $Output"
    Write-Host "3. Delete app_offline.htm on the server and open $site. The app updates its tables by itself."
}
