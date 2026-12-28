<#
.SYNOPSIS
    Runs `dotnet ef` for BragaDesk, for whoever changes the tables in the code. To use the app you never need it: the app updates
    its database by itself when it starts.

.DESCRIPTION
    `dotnet ef` does not read launchSettings.json, and the design-time DbContext factory has no
    fallback connection string. This script reads ConnectionStrings__DefaultConnection from
    src/BragaDesk.API/Properties/launchSettings.json (first profile that defines it), puts it in an
    environment variable for this process only, and runs `dotnet ef` against the Infrastructure project.
    The connection string is never printed.

.EXAMPLE
    ./tools/ef.ps1 migrations add AddPeople
.EXAMPLE
    ./tools/ef.ps1 migrations list
#>
param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $EfArgs
)

$ErrorActionPreference = 'Stop'

if (-not $EfArgs -or $EfArgs.Count -eq 0) {
    Write-Host 'Usage: ./tools/ef.ps1 <dotnet ef arguments>   e.g. ./tools/ef.ps1 migrations add AddPeople'
    exit 1
}

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/BragaDesk.Infrastructure/BragaDesk.Infrastructure.csproj'

. (Join-Path $PSScriptRoot 'lib/common.ps1')
$connectionString = Get-ConnectionString (Get-LaunchSettings)

$previous = $env:ConnectionStrings__DefaultConnection
$env:ConnectionStrings__DefaultConnection = $connectionString
try {
    # Windows PowerShell 5.1 can turn a native command's stderr (e.g. NuGet warnings) into a terminating error
    # under 'Stop'; the exit code below is what decides success.
    $ErrorActionPreference = 'Continue'
    # A fresh copy of the repository has no packages yet, and `dotnet ef` does not fetch them itself.
    if (-not (Test-Path (Join-Path $root 'src/BragaDesk.Infrastructure/obj/project.assets.json'))) {
        Write-Host 'Fetching the packages (the first time only)...'
        & dotnet restore $project --verbosity quiet
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    & dotnet ef @EfArgs --project $project --startup-project $project --context AppDbContext
    $code = $LASTEXITCODE
}
finally {
    $env:ConnectionStrings__DefaultConnection = $previous
}

exit $code
