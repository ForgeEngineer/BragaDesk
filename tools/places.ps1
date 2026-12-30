<#
.SYNOPSIS
    Makes the two files with which the app works out distances: where every US place and every ZIP code area is.

.DESCRIPTION
    Downloads the Gazetteer files of the US Census Bureau (places, and ZIP Code Tabulation Areas) and keeps only the name, the
    state and the position. The app has the result built in and never asks an online service. Nobody needs this script to use
    the app: it is for whoever wants to bring the files up to a newer year. It writes:

      src/BragaDesk.Infrastructure/SeedData/us-places.txt       state|name|latitude|longitude|square miles of land
      src/BragaDesk.Infrastructure/SeedData/us-zip-codes.txt    ZIP code|latitude|longitude

    After that, change the year in THIRD-PARTY-NOTICES.md and run all tests.

.EXAMPLE
    .\tools\places.ps1 -Year 2026
#>
[CmdletBinding()]
param([ValidateRange(2020, 2100)] [int] $Year = 2026)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$seed = Join-Path (Split-Path $PSScriptRoot -Parent) 'src/BragaDesk.Infrastructure/SeedData'
$invariant = [Globalization.CultureInfo]::InvariantCulture
$work = Join-Path ([IO.Path]::GetTempPath()) ('places-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null

function Get-Rows([string] $kind) {
    $name = "${Year}_Gaz_${kind}_national"
    $zip = Join-Path $work "$name.zip"
    Invoke-WebRequest "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/${Year}_Gazetteer/$name.zip" -OutFile $zip -UseBasicParsing
    Expand-Archive $zip (Join-Path $work $kind)
    Import-Csv (Join-Path $work "$kind/$name.txt") -Delimiter '|' -Encoding UTF8
}

function Format-Number([string] $value, [string] $format) { [double]::Parse($value.Trim(), $invariant).ToString($format, $invariant) }

function Write-Lines([string] $file, [string] $what, [string[]] $lines) {
    $head = "# Source: U.S. Census Bureau, $Year Gazetteer Files, $what. Made by tools/places.ps1."
    [IO.File]::WriteAllText((Join-Path $seed $file), (@($head) + $lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
    Write-Host "$file has $($lines.Count) lines."
}

# "Boise City city" is called Boise, and nobody writes "Urban Honolulu".
$alsoCalled = @{ 'ID|Boise City' = 'Boise'; 'HI|Urban Honolulu' = 'Honolulu'; 'NY|New York' = 'New York City' }

try {
    $places = foreach ($row in Get-Rows 'place') {
        # The kind of place comes last and in small letters: "Mount Holly city", "Nashville-Davidson metropolitan government (balance)".
        $merged = $row.NAME -cmatch ' (government|urban county|County)( \(balance\))?$|\(balance\)$'
        $name = $row.NAME -creplace ' \(balance\)$', '' -creplace ' (city and borough|city|town|village|borough|municipality|corporation|comunidad|zona urbana|CDP|urban county|(unified |consolidated |metro |metropolitan )?government)$', ''
        $names = @($name)

        # "San Buenaventura (Ventura)" is known by both names.
        if ($name -match '^(.+?) \((.+)\)$') { $names = @($Matches[1], $Matches[2]) }
        # A city that became one with its county: "Lexington-Fayette" is Lexington, "Louisville/Jefferson County" is Louisville.
        elseif ($merged -and $name -match '^([^\-/,]+)[\-/,]') { $names += $Matches[1] }
        if ($alsoCalled["$($row.USPS)|$name"]) { $names += $alsoCalled["$($row.USPS)|$name"] }

        foreach ($each in $names) {
            '{0}|{1}|{2}|{3}|{4}' -f $row.USPS, $each, (Format-Number $row.INTPTLAT '0.0000'), (Format-Number $row.INTPTLONG '0.0000'), (Format-Number $row.ALAND_SQMI '0.00')
        }
    }

    $zips = foreach ($row in Get-Rows 'zcta') {
        '{0}|{1}|{2}' -f $row.GEOID, (Format-Number $row.INTPTLAT '0.0000'), (Format-Number $row.INTPTLONG '0.0000')
    }

    Write-Lines 'us-places.txt' 'Places' $places
    Write-Lines 'us-zip-codes.txt' 'ZIP Code Tabulation Areas' $zips
}
finally {
    Remove-Item -Recurse -Force $work
}
