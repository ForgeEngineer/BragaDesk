<#
.SYNOPSIS
    Looks for anything private in the files git would publish. Run it before every push to a public place.

.DESCRIPTION
    Checks every file git tracks, and every new one it does not ignore, also inside .xlsx files: the former company name,
    real names (from a private list, see below), phones, email and web addresses, ZIP codes, secrets, Windows user folders,
    and files that must never be in git. Prints PASS or what it found, with file and line. The value of a secret is never
    printed. Pictures can't be checked by a script: it lists them, and you look at each one.

    It only reads. It looks at the files as they are now, not at the history of git: an old commit still shows what it had.

    Real names are in tools\public-check.names.txt, one on each line (# starts a remark). That file is private and git
    ignores it. Without it this one check is skipped, and the script says so.

.PARAMETER Root
    The folder of the repository. Normally this one.

.EXAMPLE
    .\tools\public-check.ps1
#>
[CmdletBinding()]
param([string] $Root)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path $PSScriptRoot -Parent }
$Root = (Resolve-Path $Root).Path
$utf8 = [Text.Encoding]::UTF8
$latin = [Text.Encoding]::GetEncoding(28591)
$ignoreCase = [Text.RegularExpressions.RegexOptions]'IgnoreCase, CultureInvariant'

[Console]::OutputEncoding = $utf8
$listed = @(git -C $Root -c core.quotePath=false ls-files --cached --others --exclude-standard | Sort-Object -Unique)
$gitWorked = $LASTEXITCODE -eq 0
$files = @($listed | Where-Object { Test-Path -LiteralPath (Join-Path $Root $_) -PathType Leaf })
if (-not $gitWorked -or $files.Count -eq 0) { Write-Host "No files found with git in $Root."; exit 2 }

# ---- What is looked for. Allow = these are fine. Secret = never print the value.
# In two parts, so that this file does not find itself.
$former = 'braga[\W_]*' + 'systems'
$checks = [ordered]@{
    'Former company name'  = @{ Find = $former }
    'Real names'           = @{ Find = $null }
    'Phone numbers'        = @{ Find = '(?<![\w.\-/])(?:\+?1[ .\-]?)?(?:\([2-9]\d\d\) ?|[2-9]\d\d[ .\-])\d{3}[ .\-]\d{4}(?![\w\-])'; Allow = '555[ .)\-]*01\d\d$|555[ .)\-]*555[ .\-]*\d{4}$' }
    'Email addresses'      = @{ Find = '[\w.%+\-]+@[\w\-]+(?:\.[\w\-]+)*\.[a-z]{2,}(?![\w])'; Allow = '\.(?:example|test|invalid)$|@example\.(?:com|org|net)$|^made-up@|@acme\.exam$' } # the last one is cut short on purpose, in a test
    'Web addresses'        = @{ Find = 'https?://(?:[\w\-]+\.)+[a-z]{2,}'; Allow = '\.(?:example|test|invalid)$|//(?:www\.)?example\.(?:com|org|net)$|//(?:www\.|docs\.|raw\.|dotnet\.|console\.|platform\.|json\.|learn\.)?(?:github|git-scm|anthropic|claude|microsoft|nodejs|postgresql|angular|typescriptlang|polyformproject|w3|schemastore|linkedin|luisbragagnolo|bragadesk|fluentvalidation|fontsource|apache|sil|cloudflare)\.(?:com|org|dev|net)$|//(?:www2?\.census|library\.oarcloud\.noaa)\.gov$' }
    'LinkedIn profiles'    = @{ Find = 'linkedin\.com/in/[\w\-%]+'; Allow = '/in/sample-[\w\-]+$' }
    'Places (ZIP codes)'   = @{ Find = '\b(?-i:[A-Z]{2}),? \d{5}(?:-\d{4})?\b'; Allow = ' (?:00000|2800[01])(?:-1234)?$' }
    'Windows user folders' = @{ Find = '\b[a-z]:[\\/]+Users[\\/]+(?!you\b|<you>|Public\b)[^\\/"''\s]+' }
    'Keys and tokens'      = @{ Secret = $true; Find = 'sk-ant-[\w\-]{16,}|\bsk-[A-Za-z0-9]{32,}|\bgh[pousr]_[A-Za-z0-9]{30,}|github_pat_\w{30,}|\bAKIA[0-9A-Z]{16}\b|\bAIza[\w\-]{35}|\bxox[abprs]-[\w\-]{10,}|\beyJ[\w\-]{15,}\.eyJ[\w\-]{15,}|-----BEGIN [A-Z ]*PRIVATE KEY-----|"[^"]*(?:SigningKey|ApiKey|Secret)"\s*:\s*"(?!CHANGE_ME)[^"]{8,}"' }
    'Connection strings'   = @{ Secret = $true; Find = '\b(?:Password|Pwd)=(?!CHANGE_ME|\{|\$|`|"|''|;|<|\.\.\.)[^;"''`\s)]+'; Allow = '=(?:none|test)$' }
}

$remarks = New-Object Collections.Generic.List[string]
$namesFile = Join-Path $Root 'tools\public-check.names.txt'
$names = @()
if (Test-Path -LiteralPath $namesFile) {
    $names = @([IO.File]::ReadAllLines($namesFile) | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') })
}
if ($names.Count) {
    # A space in a name also stands for "-", "_", "%20" or nothing: file names and web addresses.
    $any = $names | ForEach-Object { ($_ -split '\s+' | ForEach-Object { [regex]::Escape($_) }) -join '(?:[\W_]|%20)*' }
    $checks['Real names'].Find = '(?<![a-z0-9])(?:' + ($any -join '|') + ')(?![a-z0-9])'
}
else { $remarks.Add('Real names were NOT checked: tools\public-check.names.txt is missing or empty.') }

$found = @{}
foreach ($name in $checks.Keys) {
    $found[$name] = New-Object Collections.Generic.List[string]
    if ($checks[$name].Find) { $checks[$name].Regex = New-Object regex $checks[$name].Find, $ignoreCase }
    if ($checks[$name].Allow) { $checks[$name].Fine = New-Object regex $checks[$name].Allow, $ignoreCase }
}

function Search-Text([string] $text, [string] $where, [string[]] $only) {
    foreach ($name in $only) {
        $check = $checks[$name]
        if (-not $check.Regex) { continue }
        foreach ($match in $check.Regex.Matches($text)) {
            if ($check.Fine -and $check.Fine.IsMatch($match.Value)) { continue }
            $line = 1 + ($text.Substring(0, $match.Index) -split "`n").Count - 1
            $what = if ($check.Secret) { 'the value is not shown' } else { ($match.Value -replace '\s+', ' ') }
            $entry = "${where}:$line  $what"
            if (-not $found[$name].Contains($entry)) { $found[$name].Add($entry) }
        }
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$all = @($checks.Keys)
$whoOnly = @('Former company name', 'Real names')
$pictures = New-Object Collections.Generic.List[string]
$unread = New-Object Collections.Generic.List[string]

# By name alone, and also when the file was deleted here: as long as git tracks it, it is published.
$forbidden = @($listed | Where-Object {
    $_ -match '(^|/)(launchSettings\.json|CLAUDE\.private\.md|public-check\.names\.txt|\.env(\.(?!example).*)?)$|\.(pfx|key|pem|dump|pubxml|pubxml\.user|PublishSettings)$|(^|/)(ssl|App_Data|data)/'
})

foreach ($file in $files) {
    $path = Join-Path $Root $file
    Search-Text $file "$file (its name)" $whoOnly

    switch -Regex ($file) {
        '\.(png|jpe?g|gif|webp|ico|bmp|svg)$' {
            $size = [Math]::Ceiling((Get-Item -LiteralPath $path).Length / 1KB)
            $pictures.Add(('{0}  ({1} KB)' -f $file, $size))
            Search-Text ($latin.GetString([IO.File]::ReadAllBytes($path))) $file $whoOnly # what a program may have written into it
            break
        }
        '\.xlsx$' {
            $zip = [IO.Compression.ZipFile]::OpenRead($path)
            try {
                foreach ($part in $zip.Entries | Where-Object { $_.FullName -match '\.(xml|rels)$' }) {
                    $reader = New-Object IO.StreamReader $part.Open(), $utf8
                    try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
                    $links = [regex]::Matches($text, 'Target="([^"]+)"[^>]*TargetMode="External"') | ForEach-Object { $_.Groups[1].Value }
                    Search-Text (($text -replace '<[^>]+>', "`n") + "`n" + ($links -join "`n")) "$file > $($part.FullName)" $all
                }
            }
            finally { $zip.Dispose() }
            break
        }
        default {
            $bytes = [IO.File]::ReadAllBytes($path)
            if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { $unread.Add($file) }
            # Other people's addresses belong in these.
            $only = if ($file -match '(^|/)(package-lock\.json|THIRD-PARTY-NOTICES\.md|LICENSE\.md)$') { $all | Where-Object { $_ -notmatch 'addresses' } } else { $all }
            $text = $utf8.GetString($bytes)
            if ($file -match '(^|/)SeedData/us-(places|zip-codes)\.txt$') {
                # The public lists of the Census have every town of the country, so also those of the private list. A line that is
                # not exactly "NC|Anytown|35.5|-80.5|12.5" or "28001|35.5|-80.5" is checked like any other.
                Search-Text ([regex]::Replace($text, '(?m)^(?:[A-Z]{2}\|[^|\r\n]{1,60}\|-?\d+(?:\.\d+)?\|-?\d+(?:\.\d+)?\|\d+(?:\.\d+)?|\d{5}\|-?\d+(?:\.\d+)?\|-?\d+(?:\.\d+)?)(?=\r?$)', '')) $file @('Real names')
                $only = $only | Where-Object { $_ -ne 'Real names' }
            }
            Search-Text $text $file $only
        }
    }
}

# ---- What came out
Write-Host "Checked $($files.Count) files in $Root"
Write-Host ''
$failed = $false
foreach ($name in $checks.Keys) {
    if (-not $checks[$name].Regex) { Write-Host "SKIPPED  $name" -ForegroundColor Yellow; continue }
    if ($found[$name].Count -eq 0) { Write-Host "PASS     $name" -ForegroundColor Green; continue }
    $failed = $true
    Write-Host "FOUND    $name ($($found[$name].Count))" -ForegroundColor Red
    $found[$name] | ForEach-Object { Write-Host "         $_" }
}
if ($forbidden.Count) {
    $failed = $true
    Write-Host "FOUND    Files that must never be in git ($($forbidden.Count))" -ForegroundColor Red
    $forbidden | ForEach-Object { Write-Host "         $_" }
}
else { Write-Host 'PASS     Files that must never be in git' -ForegroundColor Green }

Write-Host ''
Write-Host "PICTURES ($($pictures.Count)). Open each one: is everything in it invented?" -ForegroundColor Yellow
$pictures | ForEach-Object { Write-Host "         $_" }
if ($unread.Count) {
    Write-Host ''
    Write-Host 'Not text, so only partly checked:' -ForegroundColor Yellow
    $unread | ForEach-Object { Write-Host "         $_" }
}
Write-Host ''
$remarks | ForEach-Object { Write-Host $_ -ForegroundColor Yellow }
Write-Host 'This looks at the files as they are now. Older commits keep what was in them.'
if ($failed) { Write-Host 'RESULT: FOUND something. See above.' -ForegroundColor Red; exit 1 }
if ($remarks.Count) { Write-Host 'RESULT: PASS, but not everything was checked. Now look at the pictures.' -ForegroundColor Yellow; exit 0 }
Write-Host 'RESULT: PASS. Now look at the pictures.' -ForegroundColor Green
exit 0
