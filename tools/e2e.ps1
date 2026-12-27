<#
.SYNOPSIS
    Runs all Playwright tests, headless, with one command.

.DESCRIPTION
    Creates a throwaway bd_test_ database, publishes the API and builds the PWA, starts both on free ports, runs the
    tests, then stops both and drops the database, also after a failure or Ctrl+C. It never uses the database in
    launchSettings.json: only that server's host, user and password (or those in BRAGADESK_TEST_PG, like the integration
    tests). Prints what failed and one summary line; the full
    report is tests\e2e\report\index.html. "npm run smoke" in tests\e2e is the same command.

.PARAMETER Grep
    Only tests whose name matches this text.
.PARAMETER Repeat
    Runs each test this many times, one after the other: to see whether a test that failed once can fail again.
.PARAMETER Screenshots
    Also saves a picture of every screen in tests\e2e\screenshots.
.PARAMETER Pictures
    Makes the pictures of the introduction (src\BragaDesk.PWA\public\help) and of the README (docs\images) again, from
    made-up data, and runs no other test. Look at them afterwards.
.PARAMETER DatabaseName
    Only to choose the name of the throwaway database. Anything but bd_test_ + 32 hex digits is refused.

.EXAMPLE
    .\tools\e2e.ps1
.EXAMPLE
    .\tools\e2e.ps1 -Grep "follow-up"
#>
param(
    [string] $Grep,
    [ValidateRange(1, 200)] [int] $Repeat = 1,
    [switch] $Screenshots,
    [switch] $Pictures,
    [string] $DatabaseName
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')

# The same name shape as the integration tests (a version 7 guid), so their 24-hour cleanup also covers a crash here.
if (-not $DatabaseName) {
    $time = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds().ToString('x12')
    $random = [Guid]::NewGuid().ToString('N')
    $DatabaseName = "bd_test_$($time)7$($random.Substring(13))"
}

function Assert-TestDatabase([string] $Name) {
    if ($Name -cnotmatch '^bd_test_[0-9a-f]{32}$') { throw "Refusing to run: '$Name' is not a throwaway bd_test_ database." }
}
Assert-TestDatabase $DatabaseName

function Get-FreePort {
    $listener = New-Object System.Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}

function Invoke-Checked([string] $What, [scriptblock] $Command) {
    Write-Host "$What..."
    $preference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue' # warnings on stderr are not failures; the exit code decides
    try { $output = & $Command 2>&1 | ForEach-Object { "$_" } } finally { $ErrorActionPreference = $preference }
    if ($LASTEXITCODE -ne 0) {
        $output | Write-Host
        throw "$What failed (exit code $LASTEXITCODE)."
    }
}

$settings = Get-DatabaseSettings $env:BRAGADESK_TEST_PG
$settings.Builder.set_Item('Database', $DatabaseName)
$connectionString = $settings.Builder.get_ConnectionString()

$work = Join-Path ([IO.Path]::GetTempPath()) "bd-e2e-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
New-Item -ItemType Directory $work | Out-Null
$apiPort = Get-FreePort
$pwaPort = Get-FreePort
$origin = "https://localhost:$pwaPort"

# For the programs started here only; put back at the end.
$variables = @{
    ConnectionStrings__DefaultConnection   = $connectionString
    ASPNETCORE_ENVIRONMENT                 = 'E2E'
    ASPNETCORE_URLS                        = "http://127.0.0.1:$apiPort"
    Jwt__Issuer                            = 'bragadesk-e2e'
    Jwt__Audience                          = 'bragadesk-e2e'
    Jwt__SigningKey                        = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
    Client__Origin                         = $origin
    Auth__AllowRegistration                = 'true'
    # Every test signs in from this one computer. The real limits stay as they are in the code.
    RateLimiting__CredentialsPermitLimit   = '100000'
    RateLimiting__RefreshPermitLimit       = '100000'
    RateLimiting__AiPermitLimit            = '100000'
    RateLimiting__MailPermitLimit          = '100000'
    # The made-up AI: only a Debug build has it, so the API is built that way here. No test ever reaches the real one.
    Dev__FakeAi                            = 'true'
    Anthropic__ApiKey                      = $null
    Anthropic__CaptureModel                = 'claude-haiku-5-5'
    Anthropic__DraftModel                  = 'claude-sonnet-5-6'
    # The made-up mail server, also only in a Debug build: no test ever reaches a real one.
    Dev__FakeMail                          = 'true'
    DataProtection__KeysPath               = (Join-Path $work 'keys')
    BD_E2E_DATABASE                        = $DatabaseName
    BD_E2E_ORIGIN                          = $origin
    BD_E2E_API                             = "http://127.0.0.1:$apiPort"
    BD_E2E_SCREENSHOTS                     = $(if ($Screenshots) { '1' } else { $null })
    BD_E2E_PICTURES                        = $(if ($Pictures) { '1' } else { $null })
    # psql, for what no screen can do yet: a second user in an account. In the throwaway database only.
    BD_E2E_PSQL                            = (Find-PostgresTool psql)
    PGHOST                                 = $settings.Host
    PGPORT                                 = $settings.Port
    PGUSER                                 = $settings.User
    PGPASSWORD                             = $settings.Password
    PGDATABASE                             = $DatabaseName
}
$before = @{}
foreach ($name in $variables.Keys) { $before[$name] = [Environment]::GetEnvironmentVariable($name) }

$build = $null
$api = $null
$pwa = $null
$created = $false
$code = 1
try {
    foreach ($name in $variables.Keys) { [Environment]::SetEnvironmentVariable($name, $variables[$name]) }

    Initialize-Certificate
    Install-NpmPackages $PwaDir 'the PWA packages'
    Install-NpmPackages $E2eDir 'the end-to-end test packages'
    # The two builds don't depend on each other, so they run at the same time.
    Write-Host 'Building the API and the PWA...'
    $build = Start-Process dotnet -ArgumentList 'publish', "`"$ApiDir`"", '-c', 'Debug', '-o', "`"$work\api`"", '--nologo', '-v', 'q' `
        -WindowStyle Hidden -PassThru -RedirectStandardOutput "$work\build.log"
    $null = $build.Handle
    Push-Location $PwaDir
    try {
        Invoke-Checked 'PWA build' { npm.cmd run build }
        Set-Location $E2eDir
        Invoke-Checked 'Test browser check' { npx.cmd playwright install chromium }
    }
    finally {
        Pop-Location
        $build.WaitForExit()
    }
    if ($build.ExitCode -ne 0) {
        Get-Content "$work\build.log" | Write-Host
        throw 'The API build failed.'
    }

    Write-Host "Creating $DatabaseName..."
    Assert-TestDatabase $DatabaseName
    Invoke-Postgres psql $settings @('--dbname=postgres', '--quiet', '--set=ON_ERROR_STOP=1', "--command=CREATE DATABASE `"$DatabaseName`"")
    $created = $true
    $infrastructure = Join-Path $RepoRoot 'src\BragaDesk.Infrastructure'
    Invoke-Checked 'Applying the migrations to it' {
        dotnet ef database update --no-build --configuration Debug --project $infrastructure --startup-project $infrastructure --context AppDbContext
    }

    $api = Start-Process dotnet -ArgumentList 'BragaDesk.API.dll' -WorkingDirectory "$work\api" -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput "$work\api.log" -RedirectStandardError "$work\api-errors.log"
    $pwa = Start-Process node -ArgumentList 'serve.mjs' -WorkingDirectory $E2eDir -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput "$work\pwa.log" -RedirectStandardError "$work\pwa-errors.log"
    $null = $api.Handle, $pwa.Handle
    try {
        Wait-ForUrl "http://127.0.0.1:$apiPort/health" 'The API' @($api) 60
        Wait-ForUrl $origin 'The PWA' @($pwa) 30
    }
    catch {
        Get-Content "$work\*.log" -Tail 30 | Write-Host
        throw
    }

    Write-Host 'Running the tests...'
    $arguments = @('playwright', 'test')
    if ($Grep) { $arguments += @('--grep', "`"$Grep`"") }
    if ($Repeat -gt 1) { $arguments += @("--repeat-each=$Repeat", '--workers=1') }
    Push-Location $E2eDir
    try {
        $ErrorActionPreference = 'Continue'
        & npx.cmd @arguments
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = 'Stop'
        Pop-Location
    }

    if ($code -ne 0) {
        $problems = Select-String -Path "$work\api.log" -Pattern '^fail:|^crit:' -Context 0, 6 | Select-Object -First 5
        if ($problems) { Write-Host 'From the API log:'; $problems | ForEach-Object { Write-Host $_ } }
    }
}
finally {
    Stop-Tree $pwa
    Stop-Tree $api
    Stop-Tree $build
    if ($created) {
        Assert-TestDatabase $DatabaseName
        try {
            Invoke-Postgres psql $settings @('--dbname=postgres', '--quiet', '--set=ON_ERROR_STOP=1', "--command=DROP DATABASE IF EXISTS `"$DatabaseName`" WITH (FORCE)")
            Write-Host "Dropped $DatabaseName."
        }
        catch { Write-Host "Could not drop ${DatabaseName}: $($_.Exception.Message)" -ForegroundColor Red; $code = 1 }
    }
    foreach ($name in $before.Keys) { [Environment]::SetEnvironmentVariable($name, $before[$name]) }
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
exit $code
