# Shared by dev.ps1, e2e.ps1, backup.ps1 and ef.ps1 (dot-sourced). Windows PowerShell 5.1. Nothing here prints a secret.

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$ApiDir = Join-Path $RepoRoot 'src\BragaDesk.API'
$PwaDir = Join-Path $RepoRoot 'src\BragaDesk.PWA'
$E2eDir = Join-Path $RepoRoot 'tests\e2e'
$SslDir = Join-Path $RepoRoot 'ssl'

# A missing launchSettings.json comes back from the copy in the user's own folder. Never overwrites one that exists. The paths are
# parameters only for the tests.
function Restore-LaunchSettings(
    [string] $Path = (Join-Path $ApiDir 'Properties\launchSettings.json'),
    [string] $Copy = (Join-Path $env:USERPROFILE 'BragaDesk-launchSettings-copy.json')) {
    if (Test-Path -LiteralPath $Path) { return }
    if (-not (Test-Path -LiteralPath $Copy)) {
        throw @"
launchSettings.json is missing, and so is its copy.
  Expected at: $Path
  Copy looked for at: $Copy
What to do: copy launchSettings.example.json (in the same Properties folder) to launchSettings.json, and replace every CHANGE_ME
as docs/SETUP.md says. Then keep a copy at the second path above: next time it is put back for you.
"@
    }
    $null = New-Item -ItemType Directory -Force (Split-Path -Parent $Path)
    [IO.File]::Copy($Copy, $Path, $false) # false: refuses to overwrite, even one that appeared a moment ago
    Write-Host "launchSettings.json was missing. It was put back from your copy: $Copy" -ForegroundColor Yellow
    Write-Host 'If you changed settings after making that copy, check them.' -ForegroundColor Yellow
}

function Get-LaunchSettings {
    $path = Join-Path $ApiDir 'Properties\launchSettings.json'
    if (-not (Test-Path $path)) { throw "launchSettings.json was not found at $path." }
    Get-Content $path -Raw | ConvertFrom-Json
}

# The connection string in launchSettings: ConnectionStrings__DefaultConnection of the first profile that has one. A file written
# before that name existed has ConnectionStrings__Default instead, which is still accepted, but only when the new name is nowhere.
function Get-ConnectionString($LaunchSettings) {
    foreach ($name in 'ConnectionStrings__DefaultConnection', 'ConnectionStrings__Default') {
        foreach ($entry in $LaunchSettings.profiles.PSObject.Properties) {
            $vars = $entry.Value.environmentVariables
            if ($vars -and $vars.$name) { return [string] $vars.$name }
        }
    }
    throw 'ConnectionStrings__DefaultConnection is not set in any profile of launchSettings.json.'
}

# The connection string's parts: from $Text, else from launchSettings.json.
function Get-DatabaseSettings([string] $Text) {
    $source = 'The given connection string'
    if (-not $Text) {
        $source = 'The connection string in launchSettings.json'
        $Text = Get-ConnectionString (Get-LaunchSettings)
    }

    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    try { $builder.set_ConnectionString($Text) }
    catch { throw "$source could not be read." } # the cause could echo part of it

    $read = {
        param([string[]] $names, $default)
        foreach ($name in $names) { if ($builder.ContainsKey($name)) { return [string] $builder.get_Item($name) } }
        $default
    }
    [pscustomobject]@{
        Host     = & $read @('Host', 'Server') 'localhost'
        Port     = & $read @('Port') '5432'
        Database = & $read @('Database', 'DB', 'Initial Catalog') ''
        User     = & $read @('Username', 'User Name', 'User ID', 'UserId', 'UID') 'postgres'
        Password = & $read @('Password', 'Pwd', 'PSW') ''
        Builder  = $builder
    }
}

# A PostgreSQL program (psql, pg_dump...), newest version first.
function Find-PostgresTool([string] $Name) {
    $found = Get-ChildItem (Join-Path $env:ProgramFiles 'PostgreSQL') -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+(\.\d+)?$' -and (Test-Path (Join-Path $_.FullName "bin\$Name.exe")) } |
        Sort-Object { [double] $_.Name } -Descending | Select-Object -First 1
    if (-not $found) { throw "$Name.exe was not found under $env:ProgramFiles\PostgreSQL." }
    Join-Path $found.FullName "bin\$Name.exe"
}

# Runs a PostgreSQL program. The password travels in this process's environment only, never on the command line.
function Invoke-Postgres([string] $Tool, $Settings, [string[]] $Arguments) {
    $before = $env:PGPASSWORD
    $preference = $ErrorActionPreference
    $env:PGPASSWORD = $Settings.Password
    try {
        $ErrorActionPreference = 'Continue' # a notice on stderr is not a failure; the exit code decides
        & (Find-PostgresTool $Tool) --host $Settings.Host --port $Settings.Port --username $Settings.User --no-password @Arguments
        if ($LASTEXITCODE -ne 0) { throw "$Tool failed with exit code $LASTEXITCODE (server $($Settings.Host):$($Settings.Port))." }
    }
    finally {
        $env:PGPASSWORD = $before
        $ErrorActionPreference = $preference
    }
}

# ssl\localhost.pem + localhost-key.pem for https on localhost. mkcert when installed, else the ASP.NET Core dev certificate.
function Initialize-Certificate {
    $cert = Join-Path $SslDir 'localhost.pem'
    $key = Join-Path $SslDir 'localhost-key.pem'
    if ((Test-Path $cert) -and (Test-Path $key)) {
        $current = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cert)
        if ($current.NotAfter -gt (Get-Date).AddDays(7)) { return }
    }

    New-Item -ItemType Directory -Force $SslDir | Out-Null
    $preference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue' # both tools write normal messages to stderr
    if (Get-Command mkcert -ErrorAction SilentlyContinue) {
        Write-Host 'Creating the https certificate with mkcert...'
        & mkcert -cert-file $cert -key-file $key localhost 127.0.0.1 ::1 2>&1 | Out-Null
    }
    else {
        Write-Host 'mkcert is not installed: exporting the ASP.NET Core dev certificate...'
        & dotnet dev-certs https --export-path $cert --format Pem --no-password 2>&1 | Out-Null
        Move-Item -Force (Join-Path $SslDir 'localhost.key') $key -ErrorAction SilentlyContinue
    }
    $ErrorActionPreference = $preference
    if (-not ((Test-Path $cert) -and (Test-Path $key))) { throw "The https certificate could not be created in $SslDir." }
}

function Test-PortInUse([int] $Port) {
    [bool] (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
}

# The npm packages of a folder, the first time it is used here.
function Install-NpmPackages([string] $Folder, [string] $What) {
    if (Test-Path (Join-Path $Folder 'node_modules')) { return }
    Write-Host "Installing $What (first run only)..."
    $preference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue' # npm writes notices to stderr; the exit code decides
    Push-Location $Folder
    try {
        & npm.cmd ci --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
    }
    finally { Pop-Location; $ErrorActionPreference = $preference }
}

# Waits until the URL answers 200. Stops early when one of the given processes has ended.
function Wait-ForUrl([string] $Url, [string] $What, $Processes, [int] $Seconds = 120) {
    $until = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $until) {
        foreach ($p in $Processes) { if ($p.HasExited) { throw "$What did not start: its process ended. See the messages above." } }
        $status = & curl.exe --silent --insecure --max-time 5 --output NUL --write-out '%{http_code}' $Url
        if ($status -eq '200') { return }
        Start-Sleep -Milliseconds 400
    }
    throw "$What did not answer at $Url within $Seconds seconds (last status: $status)."
}

# Stops a process this script started, with everything it started itself.
function Stop-Tree($Process) {
    if ($Process -and -not $Process.HasExited) {
        & cmd.exe /c "taskkill /T /F /PID $($Process.Id) >NUL 2>&1"
        $Process.WaitForExit(5000) | Out-Null
    }
}
