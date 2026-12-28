# Shared by dev.ps1, e2e.ps1, backup.ps1 and ef.ps1 (dot-sourced). Windows PowerShell 5.1. Nothing here prints a secret.

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$ApiDir = Join-Path $RepoRoot 'src\BragaDesk.API'
$PwaDir = Join-Path $RepoRoot 'src\BragaDesk.PWA'
$E2eDir = Join-Path $RepoRoot 'tests\e2e'
$SslDir = Join-Path $RepoRoot 'ssl'

# A missing launchSettings.json comes back from the copy in the user's own folder. Without a copy it is made new: the first day. Never
# overwrites one that exists. The paths are parameters only for the tests.
function Restore-LaunchSettings(
    [string] $Path = (Join-Path $ApiDir 'Properties\launchSettings.json'),
    [string] $Copy = (Join-Path $env:USERPROFILE 'BragaDesk-launchSettings-copy.json')) {
    if (Test-Path -LiteralPath $Path) { return }
    if (-not (Test-Path -LiteralPath $Copy)) { New-LaunchSettings $Path $Copy; return }
    $null = New-Item -ItemType Directory -Force (Split-Path -Parent $Path)
    [IO.File]::Copy($Copy, $Path, $false) # false: refuses to overwrite, even one that appeared a moment ago
    Write-Host "launchSettings.json was missing. It was put back from your copy: $Copy" -ForegroundColor Yellow
    Write-Host 'If you changed settings after making that copy, check them.' -ForegroundColor Yellow
}

# The settings of this computer for the first time: the example file with the PostgreSQL password, a signing key of its own and a
# folder for the keys that lock mailbox passwords. Asks only for the password, and tries it before it writes anything.
function New-LaunchSettings([string] $Path, [string] $Copy) {
    $example = Join-Path (Split-Path -Parent $Path) 'launchSettings.example.json'
    if (-not (Test-Path -LiteralPath $example)) { throw "launchSettings.example.json was not found at $example." }
    $text = [IO.File]::ReadAllText($example)
    $database = Get-DatabaseSettings (Get-ConnectionString ($text | ConvertFrom-Json))
    if ($database.User -match 'CHANGE_ME') { $database.User = 'postgres' }

    Write-Host 'Welcome. This is the first start on this computer, so your settings are made now.' -ForegroundColor Green
    if (-not (Test-ServerAnswers $database)) {
        throw @"
PostgreSQL does not answer at $($database.Host):$($database.Port), so nothing was made.
  Not installed yet? README.md says where to get it.
  Installed? Press the Windows key, type "services", open it, find "postgresql" and press Start.
  Another port? Write your settings by hand: docs\SETUP.md.
"@
    }
    for ($try = 1; ; $try++) {
        $password = Read-Secret 'The password you chose when you installed PostgreSQL'
        $database.Password = $password
        if ($password -and (Read-Postgres $database 'postgres' 'SELECT 1') -eq '1') { break }
        if ($try -ge 5) { throw 'PostgreSQL did not accept the password. Nothing was made. Run this again when you have it.' }
        Write-Host 'PostgreSQL did not accept this password. Please try again.' -ForegroundColor Yellow
    }

    $database.Builder.set_Item('Username', $database.User)
    $database.Builder.set_Item('Password', $password)
    $keys = Join-Path $env:USERPROFILE 'BragaDesk-keys'
    $values = @{
        ConnectionStrings__DefaultConnection = $database.Builder.get_ConnectionString()
        Jwt__Issuer = 'bragadesk'; Jwt__Audience = 'bragadesk'; Jwt__SigningKey = New-SigningKey; DataProtection__KeysPath = $keys
    }
    foreach ($name in $values.Keys) {
        $value = ConvertTo-Json $values[$name] # with its quotes, and with what JSON wants escaped
        $text = [regex]::Replace($text, "(`"$name`"\s*:\s*)`"[^`"]*`"", { param($m) $m.Groups[1].Value + $value }.GetNewClosure())
    }

    $null = New-Item -ItemType Directory -Force $keys
    # CreateNew refuses to overwrite, even one that appeared a moment ago.
    $file = New-Object IO.FileStream $Path, ([IO.FileMode]::CreateNew)
    try { $bytes = (New-Object Text.UTF8Encoding $false).GetBytes($text); $file.Write($bytes, 0, $bytes.Length) } finally { $file.Dispose() }
    [IO.File]::Copy($Path, $Copy, $false)
    Write-Host 'Your settings are ready. They hold your password, so keep them private:'
    Write-Host "  $Path"
    Write-Host "  $Copy  (a copy: if the first one goes missing, it comes back from here)"
}

# A long random text for Jwt__SigningKey.
function New-SigningKey {
    $bytes = New-Object byte[] 48
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    [Convert]::ToBase64String($bytes)
}

# Asks without showing what is typed or pasted.
function Read-Secret([string] $Question) {
    $secret = Read-Host $Question -AsSecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

function Get-LaunchSettings {
    $path = Join-Path $ApiDir 'Properties\launchSettings.json'
    if (-not (Test-Path $path)) { throw "launchSettings.json was not found at $path." }
    Get-Content $path -Raw | ConvertFrom-Json
}

# The connection string in launchSettings: ConnectionStrings__DefaultConnection of the first profile that has one. A file written
# before that name existed has ConnectionStrings__Default instead, which is still accepted, but only when the new name is nowhere.
# With $First that profile is asked before all others.
function Get-ConnectionString($LaunchSettings, [string] $First) {
    $names = 'ConnectionStrings__DefaultConnection', 'ConnectionStrings__Default'
    if ($First) {
        $vars = $LaunchSettings.profiles.$First.environmentVariables
        foreach ($name in $names) { if ($vars -and $vars.$name) { return [string] $vars.$name } }
    }
    foreach ($name in $names) {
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

# A PostgreSQL program (psql, pg_dump...), newest version first, else the one Windows finds by itself.
function Find-PostgresTool([string] $Name) {
    $found = Get-ChildItem (Join-Path $env:ProgramFiles 'PostgreSQL') -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+(\.\d+)?$' -and (Test-Path (Join-Path $_.FullName "bin\$Name.exe")) } |
        Sort-Object { [double] $_.Name } -Descending | Select-Object -First 1
    if (-not $found) {
        $path = (Get-Command "$Name.exe" -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
        if ($path) { return $path }
        throw "$Name.exe was not found under $env:ProgramFiles\PostgreSQL. It comes with PostgreSQL."
    }
    Join-Path $found.FullName "bin\$Name.exe"
}

# Runs a PostgreSQL program. The password travels in this process's environment only, never on the command line. One with letters
# outside English would arrive there changed, so that one goes through a file that exists only meanwhile.
function Invoke-Postgres([string] $Tool, $Settings, [string[]] $Arguments) {
    $before = $env:PGPASSWORD
    $fileBefore = $env:PGPASSFILE
    $preference = $ErrorActionPreference
    $passFile = $null
    try {
        if ($Settings.Password -match '[^\x00-\x7F]') {
            $passFile = [IO.Path]::GetTempFileName()
            [IO.File]::WriteAllText($passFile, '*:*:*:*:' + ($Settings.Password -replace '([\\:])', '\$1'), (New-Object Text.UTF8Encoding $false))
            $env:PGPASSWORD = $null
            $env:PGPASSFILE = $passFile
        }
        else { $env:PGPASSWORD = $Settings.Password }
        $ErrorActionPreference = 'Continue' # a notice on stderr is not a failure; the exit code decides
        & (Find-PostgresTool $Tool) --host $Settings.Host --port $Settings.Port --username $Settings.User --no-password @Arguments
        if ($LASTEXITCODE -ne 0) { throw "$Tool failed with exit code $LASTEXITCODE (server $($Settings.Host):$($Settings.Port))." }
    }
    finally {
        $env:PGPASSWORD = $before
        $env:PGPASSFILE = $fileBefore
        if ($passFile) { Remove-Item -LiteralPath $passFile -Force }
        $ErrorActionPreference = $preference
    }
}

# The answer to one question to a database, as lines of text; $null when it could not be asked. Then $script:PostgresSaid is why.
function Read-Postgres($Settings, [string] $Database, [string] $Sql) {
    $script:PostgresSaid = ''
    $file = [IO.Path]::GetTempFileName() # in a file, because Windows PowerShell loses quotes on a command line
    try {
        [IO.File]::WriteAllText($file, $Sql, (New-Object Text.UTF8Encoding $false))
        $lines = @(Invoke-Postgres psql $Settings @("--dbname=$Database", '--no-psqlrc', '--quiet', '--tuples-only', '--no-align', '--set=ON_ERROR_STOP=1', "--file=$file") 2>&1 |
            ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { $script:PostgresSaid += "$_ " } else { "$_" } })
        return ($lines -join "`n").Trim()
    }
    catch {
        if (-not $script:PostgresSaid) { $script:PostgresSaid = $_.Exception.Message }
        return $null
    }
    finally { Remove-Item -LiteralPath $file -Force }
}

# Whether anything listens where the database should be.
function Test-ServerAnswers($Settings) {
    $client = New-Object Net.Sockets.TcpClient
    try { return $client.ConnectAsync($Settings.Host, [int] $Settings.Port).Wait(5000) } catch { return $false } finally { $client.Dispose() }
}

# The steps of the tables this version of the project knows: the names of the files in Migrations.
function Get-KnownMigrations {
    Get-ChildItem (Join-Path $RepoRoot 'src\BragaDesk.Infrastructure\Persistence\Migrations') -Filter '*.cs' |
        Where-Object { $_.Name -match '^\d{14}_\w+\.cs$' } | ForEach-Object { $_.BaseName } | Sort-Object
}

# Whether the app will change tables that hold data when it starts now. Only looks.
function Test-UpdateNeedsBackup($Settings) {
    $name = $Settings.Database -replace "'", "''"
    # Whoever may not open "postgres" gets no answer here; then the database itself is asked.
    if ((Read-Postgres $Settings 'postgres' "SELECT count(*) FROM pg_database WHERE datname = '$name'") -eq '0') { return $false }
    $list = Read-Postgres $Settings $Settings.Database "SELECT to_regclass('`"__EFMigrationsHistory`"') IS NOT NULL"
    if ($list -eq 'f') { return $false } # nothing of ours in it
    $applied = if ($list -eq 't') { Read-Postgres $Settings $Settings.Database 'SELECT "MigrationId" FROM "__EFMigrationsHistory"' }
    if ($null -eq $applied) {
        throw @"
The database could not be asked, so nothing was started and nothing was changed.
  $($script:PostgresSaid.Trim())
Is PostgreSQL running? Press the Windows key, type "services", open it, find "postgresql" and press Start.
Is the password in launchSettings.json the one of PostgreSQL?
"@
    }
    $applied = @($applied -split '\s+' | Where-Object { $_ })
    $known = @(Get-KnownMigrations)
    if (-not @($known | Where-Object { $_ -notin $applied }).Count) { return $false }
    if (@($applied | Where-Object { $_ -notin $known }).Count) { return $false } # newer than the project: the app never changes it
    # Everything people write belongs to an account. No clear answer counts as yes.
    (Read-Postgres $Settings $Settings.Database 'SELECT EXISTS (SELECT 1 FROM "Accounts")') -ne 'f'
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
