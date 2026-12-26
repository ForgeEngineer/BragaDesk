<#
.SYNOPSIS
    Starts BragaDesk for daily use: the API (https profile) and the PWA. Opens the browser when both answer.
    Ctrl+C stops both. If launchSettings.json is missing, it is put back from BragaDesk-launchSettings-copy.json in your user
    folder; an existing file is never overwritten.

.PARAMETER NoBrowser
    Don't open the browser.
#>
param([switch] $NoBrowser)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')

Restore-LaunchSettings
$launchProfile = (Get-LaunchSettings).profiles.https
if (-not $launchProfile) { throw 'launchSettings.json has no "https" profile.' }
$apiUrls = $launchProfile.applicationUrl -split ';'
$apiUrl = ($apiUrls | Where-Object { $_ -like 'http://*' } | Select-Object -First 1)
if (-not $apiUrl) { $apiUrl = $apiUrls[0] }
$pwaUrl = $launchProfile.environmentVariables.Client__Origin.TrimEnd('/')
$pwaPort = ([Uri] $pwaUrl).Port

foreach ($port in @($apiUrls | ForEach-Object { ([Uri] $_).Port }) + $pwaPort) {
    if (Test-PortInUse $port) {
        throw "Port $port is already in use. BragaDesk may be running in another window; close it first, then run this again."
    }
}

Initialize-Certificate
Install-NpmPackages $PwaDir 'the PWA packages'

$api = $null
$pwa = $null
$previousTarget = $env:BD_API_URL
$previousShell = $env:SHELL
try {
    $env:BD_API_URL = $apiUrl
    $env:SHELL = $null # set in Git Bash: Angular would stop to ask about autocompletion and never start
    Write-Host 'Starting the API and the app...'
    $api = Start-Process dotnet -ArgumentList 'run', '--launch-profile', 'https' -WorkingDirectory $ApiDir -NoNewWindow -PassThru
    $pwa = Start-Process npm.cmd -ArgumentList 'start', '--', '--port', $pwaPort -WorkingDirectory $PwaDir -NoNewWindow -PassThru
    $null = $api.Handle, $pwa.Handle # keeps HasExited reliable in Windows PowerShell

    Wait-ForUrl "$($apiUrl.TrimEnd('/'))/health" 'The API' @($api, $pwa)
    Wait-ForUrl $pwaUrl 'The app' @($api, $pwa)

    Write-Host ''
    Write-Host "Ready: $pwaUrl   (Ctrl+C stops everything)" -ForegroundColor Green
    if (-not $NoBrowser) { Start-Process $pwaUrl }

    while (-not $api.HasExited -and -not $pwa.HasExited) { Start-Sleep -Milliseconds 500 }
    Write-Host 'One of the two stopped, so both are being stopped.' -ForegroundColor Yellow
}
finally {
    Stop-Tree $pwa
    Stop-Tree $api
    $env:BD_API_URL = $previousTarget
    $env:SHELL = $previousShell
    Write-Host 'Stopped.'
}
