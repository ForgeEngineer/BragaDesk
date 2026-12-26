<#
.SYNOPSIS
    Asks the real AI 37 made-up "What happened?" texts and 5 drafts, and shows expected and actual for each.

.DESCRIPTION
    Uses the app's own prompts and checks with your Anthropic key and models from launchSettings.json (or from the
    environment variables Anthropic__ApiKey, Anthropic__CaptureModel and Anthropic__DraftModel). Shows the estimated cost
    and asks Y/N before anything is sent. Prints a pass count, the time and the real cost. Every name is invented, no
    database is used, the API need not be running, and the key is never printed. Run it again after a change of prompt,
    schema or model. Ends with a summary: money, do-not-contact, direction and other mistakes. This cost is not counted in the app's limits.

.PARAMETER Repeat
    Asks every "What happened?" text this many times (1 to 5) and shows the ones whose answer changes between runs. The
    drafts are asked once: their wording is different every time anyway. The estimate and the stop limit grow with it.
.PARAMETER Pretend
    Sends nothing: perfect answers come from this tool itself. Only to check the tool.

.EXAMPLE
    .\tools\ai-check.ps1
.EXAMPLE
    .\tools\ai-check.ps1 -Repeat 3
#>
param(
    [ValidateRange(1, 5)] [int] $Repeat = 1,
    [switch] $Pretend
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\common.ps1')

$names = 'Anthropic__ApiKey', 'Anthropic__CaptureModel', 'Anthropic__DraftModel'
$before = @{}
foreach ($name in $names) { $before[$name] = [Environment]::GetEnvironmentVariable($name) }
$code = 2
try {
    if ($Pretend) {
        $env:Anthropic__ApiKey = $null
        $env:Anthropic__CaptureModel = 'claude-haiku-5-5'
        $env:Anthropic__DraftModel = 'claude-sonnet-5-6'
    }
    else {
        # The key travels in this process's environment only, never on a command line.
        $profiles = (Get-LaunchSettings).profiles.PSObject.Properties
        foreach ($name in $names) {
            if ([Environment]::GetEnvironmentVariable($name)) { continue }
            foreach ($entry in $profiles) {
                $value = if ($entry.Value.environmentVariables) { $entry.Value.environmentVariables.$name }
                if ($value) { [Environment]::SetEnvironmentVariable($name, $value); break }
            }
        }
    }

    $project = Join-Path $PSScriptRoot 'ai-check\BragaDesk.AiCheck.csproj'
    Write-Host 'Building...'
    $ErrorActionPreference = 'Continue' # warnings on stderr are not failures; the exit code decides
    $output = dotnet build $project -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { $output | Write-Host; throw 'The build failed.' }
    & dotnet (Join-Path $PSScriptRoot 'ai-check\bin\Release\net10.0\BragaDesk.AiCheck.dll') --repeat $Repeat $(if ($Pretend) { '--pretend' })
    $code = $LASTEXITCODE
}
finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $before[$name]) }
}
exit $code
