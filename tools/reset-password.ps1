<#
.SYNOPSIS
    Makes a link to choose a new password, for somebody no manager can help: above all the only manager of an account.

.DESCRIPTION
    Prints only the link. It works once, for 1 hour. Give it to that person yourself: whoever has it can choose the password. The
    script never asks for a password and never shows one, and the old password works until the link is used. Then every other
    device is signed out. Making another link ends the one before.

    For a member, a manager can do this in the app: Settings, Team.

.PARAMETER Email
    The email address they sign in with.
.PARAMETER Settings
    The file with the settings of your server, the same one that publish.ps1 takes. Without it: your own computer, with the
    settings in launchSettings.json.

.EXAMPLE
    .\tools\reset-password.ps1 -Email pat@shop.example
.EXAMPLE
    .\tools\reset-password.ps1 -Email pat@shop.example -Settings C:\private\server-settings.json
#>
param(
    [Parameter(Mandatory = $true)] [string] $Email,
    [string] $Settings
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')
. (Join-Path $PSScriptRoot 'lib\server-settings.ps1')

$names = 'ConnectionStrings__DefaultConnection', 'Client__Origin'
if ($Settings) {
    $values = Read-ServerSettings $Settings
    foreach ($name in $names) {
        if (-not $values[$name] -or $values[$name] -match 'CHANGE_ME') { throw "$name is missing in the settings file." }
    }
    $connection, $origin = $values[$names[0]], $values[$names[1]]
}
else {
    $launch = Get-LaunchSettings
    $connection = Get-ConnectionString $launch
    $origin = $launch.profiles.PSObject.Properties | ForEach-Object { $_.Value.environmentVariables.Client__Origin } | Where-Object { $_ } | Select-Object -First 1
    if (-not $origin) { throw 'Client__Origin is not set in any profile of launchSettings.json.' }
}

$variables = @{ ConnectionStrings__DefaultConnection = $connection; Client__Origin = $origin; BD_RESET_EMAIL = $Email }
$before = @{}
foreach ($name in $variables.Keys) { $before[$name] = [Environment]::GetEnvironmentVariable($name) }
$code = 1
try {
    $project = Join-Path $PSScriptRoot 'reset-password\BragaDesk.ResetPassword.csproj'
    $ErrorActionPreference = 'Continue' # warnings on stderr are not failures; the exit code decides
    $output = dotnet build $project -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { $output | Write-Host; throw 'The build failed.' }
    # Only this program gets the settings, and not on its command line.
    foreach ($name in $variables.Keys) { [Environment]::SetEnvironmentVariable($name, $variables[$name]) }
    & dotnet (Join-Path $PSScriptRoot 'reset-password\bin\Release\net10.0\BragaDesk.ResetPassword.dll')
    $code = $LASTEXITCODE
}
finally {
    foreach ($name in $before.Keys) { [Environment]::SetEnvironmentVariable($name, $before[$name]) }
}
exit $code
