<#
.SYNOPSIS
    Imports prospect spreadsheets into BragaDesk through its API: previews every file, asks once, then imports.

.DESCRIPTION
    Start the API first. The script signs in (email and password are asked for once), previews all the files, shows
    what would happen, asks Y/N, and imports file by file. A file that fails does not stop the others. Running it again
    is safe: companies that are already there are skipped.

    The password and the tokens are kept in memory only while the script runs. They are never printed or saved.

.PARAMETER File
    One .xlsx or .csv file.
.PARAMETER Tag
    Tag added to every company of -File (e.g. where the list came from). Without it the tag comes from the file name, as with -Folder.
.PARAMETER Folder
    Imports every *-prospects.xlsx in the folder. The tag comes from the file name:
    maple-county-prospects.xlsx -> "maple county".
.PARAMETER TagOverride
    "file name without extension=tag", to replace the tag of that file. Several can be given, separated by commas.
.PARAMETER Register
    Creates the user and account first (also asks for your name and the account name).
.PARAMETER BaseUrl
    Where the API runs. http is accepted only for this computer.
.PARAMETER ClientOrigin
    The API's Client__Origin setting; needed to renew the session during a long run.

.EXAMPLE
    .\tools\import.ps1 -File "C:\path\file.xlsx" -Tag "downtown"
.EXAMPLE
    .\tools\import.ps1 -Folder "C:\path" -TagOverride "spring-fair-prospects=met at the fair"
#>
[CmdletBinding(DefaultParameterSetName = 'Folder')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'File')]
    [string] $File,

    [Parameter(ParameterSetName = 'File')]
    [string] $Tag,

    [Parameter(Mandatory = $true, ParameterSetName = 'Folder')]
    [string] $Folder,

    [string[]] $TagOverride = @(),

    [switch] $Register,

    [string] $BaseUrl = 'http://localhost:5044',

    [string] $ClientOrigin = 'https://localhost:4200'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

# Row actions, as the API sends them (integers).
$ActionSkip = 2
$ActionError = 3

$BaseUrl = $BaseUrl.TrimEnd('/')
$session = @{ AccessToken = $null; ExpiresUtc = [DateTime]::MinValue; RefreshCookie = $null }

# ---- HTTP -------------------------------------------------------------------------------------------------------

# Cookies are handled by hand: the refresh cookie is marked Secure, so a cookie container would not send it over
# http://localhost.
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseCookies = $false
$handler.AllowAutoRedirect = $false
$http = New-Object System.Net.Http.HttpClient($handler)
$http.Timeout = [TimeSpan]::FromMinutes(5)

function Read-ApiResponse($Response) {
    $text = $Response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $body = $null
    if ($text) {
        try { $body = $text | ConvertFrom-Json } catch { $body = $null }
    }

    [pscustomobject]@{ Status = [int] $Response.StatusCode; Ok = $Response.IsSuccessStatusCode; Body = $body }
}

# What went wrong, in the API's own words when it sent any.
function Get-ProblemText($Result) {
    $problem = $Result.Body
    if (-not $problem) { return "The API answered with status $($Result.Status)." }

    $text = "$($problem.detail)"
    if (-not $text) { $text = "$($problem.title)" }
    if ($problem.errors) {
        foreach ($field in $problem.errors.PSObject.Properties) {
            foreach ($message in $field.Value) {
                if ($message -ne $text) { $text += " $message" }
            }
        }
    }

    return "$text (status $($Result.Status))"
}

# Register, login and refresh all answer with an access token and set the refresh cookie.
function Send-AuthRequest([string] $Path, [string] $Json) {
    $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, "$BaseUrl/api/v1/auth/$Path")
    try {
        if ($Json) {
            $request.Content = New-Object System.Net.Http.StringContent($Json, [Text.Encoding]::UTF8, 'application/json')
        }
        else {
            [void] $request.Headers.TryAddWithoutValidation('Cookie', "bd_refresh=$($session.RefreshCookie)")
            [void] $request.Headers.TryAddWithoutValidation('X-BD-CSRF', '1')
            [void] $request.Headers.TryAddWithoutValidation('Origin', $ClientOrigin)
        }

        $response = $http.SendAsync($request).GetAwaiter().GetResult()
        $result = Read-ApiResponse $response
        if ($result.Ok) {
            $session.AccessToken = $result.Body.accessToken
            $session.ExpiresUtc = ([DateTime] $result.Body.accessTokenExpiresUtc).ToUniversalTime()
            $values = $null
            if ($response.Headers.TryGetValues('Set-Cookie', [ref] $values)) {
                foreach ($value in $values) {
                    if ($value -match '^bd_refresh=([^;]+)') { $session.RefreshCookie = $Matches[1] }
                }
            }
        }

        return $result
    }
    finally {
        $request.Dispose()
    }
}

function Update-Session {
    $result = Send-AuthRequest 'refresh'
    if (-not $result.Ok) {
        throw "Your session ended and could not be renewed: $(Get-ProblemText $result) Run the script again; what is already imported will be skipped."
    }
}

# Uploads the file to preview or confirm. The access token lasts 15 minutes: it is renewed shortly before it ends,
# and once more if the API refuses it anyway.
function Send-ImportFile([string] $Action, $Item, [string] $FileHash) {
    # Opened for shared reading, so a file that is open in Excel can still be imported.
    $stream = New-Object System.IO.FileStream($Item.Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $bytes = New-Object byte[] $stream.Length
        $read = 0
        while ($read -lt $bytes.Length) {
            $count = $stream.Read($bytes, $read, $bytes.Length - $read)
            if ($count -eq 0) { throw 'The file changed while it was being read.' }
            $read += $count
        }
    }
    finally {
        $stream.Dispose()
    }

    if ([DateTime]::UtcNow.AddMinutes(2) -ge $session.ExpiresUtc) { Update-Session }

    foreach ($attempt in 1, 2) {
        $form = New-Object System.Net.Http.MultipartFormDataContent
        $form.Add((New-Object System.Net.Http.ByteArrayContent(, $bytes)), 'file', $Item.Upload)
        if ($Item.Tag) { $form.Add((New-Object System.Net.Http.StringContent($Item.Tag)), 'extraTag') }
        if ($FileHash) { $form.Add((New-Object System.Net.Http.StringContent($FileHash)), 'fileHash') }

        $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, "$BaseUrl/api/v1/import/companies/$Action")
        $request.Content = $form
        $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $session.AccessToken)
        try {
            $result = Read-ApiResponse ($http.SendAsync($request).GetAwaiter().GetResult())
        }
        finally {
            $request.Dispose()
        }

        if ($result.Status -ne 401 -or $attempt -eq 2) { return $result }
        Update-Session
    }
}

# ---- Files and tags ---------------------------------------------------------------------------------------------

function Get-TagFromName([string] $BaseName) {
    if ($BaseName -match '^(.+)-prospects$') { return $Matches[1].Replace('-', ' ').Trim().ToLowerInvariant() }
    return ''
}

function Get-ImportItems {
    $overrides = @{}
    # powershell.exe -File passes "a=b,c=d" as one string, so split on commas here too.
    foreach ($entry in @($TagOverride | ForEach-Object { $_ -split ',' } | Where-Object { $_.Trim() })) {
        $name, $value = $entry -split '=', 2
        if (-not $value -or -not $value.Trim()) { throw "-TagOverride needs `"file name=tag`", got `"$entry`"." }
        $overrides[($name.Trim() -replace '\.(xlsx|csv)$', '')] = $value.Trim()
    }

    if ($File) {
        if (-not (Test-Path -LiteralPath $File -PathType Leaf)) { throw "File not found: $File" }
        $files = @(Get-Item -LiteralPath $File)
    }
    else {
        if (-not (Test-Path -LiteralPath $Folder -PathType Container)) { throw "Folder not found: $Folder" }
        # "~$name.xlsx" is the lock file Excel leaves next to an open workbook.
        $files = @(Get-ChildItem -LiteralPath $Folder -File |
            Where-Object { $_.Name -like '*-prospects.xlsx' -and -not $_.Name.StartsWith('~$') } |
            Sort-Object Name)
        if ($files.Count -eq 0) { throw "No *-prospects.xlsx files in $Folder" }
    }

    foreach ($name in $overrides.Keys) {
        if (@($files | Where-Object { $_.BaseName -eq $name }).Count -eq 0) { throw "-TagOverride: there is no file named `"$name`"." }
    }

    foreach ($entry in $files) {
        $fileTag = Get-TagFromName $entry.BaseName
        if ($Tag) { $fileTag = $Tag.Trim() }
        if ($overrides.ContainsKey($entry.BaseName)) { $fileTag = $overrides[$entry.BaseName] }

        [pscustomobject]@{
            Name = $entry.Name; Path = $entry.FullName; Upload = 'import' + $entry.Extension; Tag = $fileTag
            Preview = $null; Failure = $null
        }
    }
}

# ---- Output -----------------------------------------------------------------------------------------------------

function New-TableRow([string] $Name, [string] $FileTag, $Totals, [string] $Note) {
    [pscustomobject]@{
        File = $Name; Tag = $FileTag; Companies = $Totals.companies; People = $Totals.people
        Skipped = $Totals.skipped; Errors = $Totals.errors; Note = $Note
    }
}

function Show-Table($Rows) {
    $sum = @{}
    foreach ($column in 'Companies', 'People', 'Skipped', 'Errors') {
        $sum[$column.ToLowerInvariant()] = [int] ($Rows | Measure-Object -Property $column -Sum).Sum
    }

    $all = @($Rows) + (New-TableRow 'TOTAL' '' $sum '')
    Write-Host (($all | Format-Table File, Tag, Companies, People, Skipped, Errors, Note -AutoSize | Out-String -Width 220).TrimEnd())
    Write-Host ''
}

function Show-RowProblems([string] $Name, $Report) {
    $rows = @($Report.rows | Where-Object { $_.action -eq $ActionSkip -or $_.action -eq $ActionError })
    if ($rows.Count -eq 0) { return }

    Write-Host "${Name}:"
    foreach ($row in $rows) {
        $kind = 'skipped'
        if ($row.action -eq $ActionError) { $kind = 'ERROR' }
        Write-Host "  row $($row.row)  $kind  $($row.company)  [$($row.reason)] $($row.message)"
    }
}

# ---- Sign in ----------------------------------------------------------------------------------------------------

function Connect-Api {
    $uri = [Uri] $BaseUrl
    if ($uri.Scheme -ne 'https' -and -not $uri.IsLoopback) { throw 'Use https for an API on another computer: the password would travel unprotected.' }

    try {
        $health = $http.GetAsync("$BaseUrl/health").GetAwaiter().GetResult()
    }
    catch {
        throw "The API is not reachable at $BaseUrl. Start it first: dotnet run --project src/BragaDesk.API"
    }
    if (-not $health.IsSuccessStatusCode) { throw "The API at $BaseUrl is running but not healthy (status $([int] $health.StatusCode)). Is PostgreSQL running?" }

    $email = Read-Host 'Email'
    $secret = Read-Host 'Password' -AsSecureString
    $body = @{ email = $email }
    $path = 'login'
    if ($Register) {
        $path = 'register'
        $body.name = Read-Host 'Your name'
        $body.accountName = Read-Host 'Account name'
    }

    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    try {
        $body.password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
        $result = Send-AuthRequest $path ($body | ConvertTo-Json)
    }
    finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
        $body.Clear()
    }

    if (-not $result.Ok) { throw (Get-ProblemText $result) }
}

# ---- Main -------------------------------------------------------------------------------------------------------

function Invoke-Import {
    $items = @(Get-ImportItems)
    Connect-Api

    Write-Host ''
    Write-Host "Previewing $($items.Count) file(s)..."
    $table = foreach ($item in $items) {
        try {
            $result = Send-ImportFile 'preview' $item
            if ($result.Ok) { $item.Preview = $result.Body } else { $item.Failure = Get-ProblemText $result }
        }
        catch {
            $item.Failure = $_.Exception.GetBaseException().Message
        }

        if ($item.Failure) { New-TableRow $item.Name $item.Tag $null 'FAILED' }
        else { New-TableRow $item.Name $item.Tag $item.Preview.totals '' }
    }

    Show-Table $table
    foreach ($item in $items) {
        if ($item.Failure) {
            Write-Host "$($item.Name) can't be imported: $($item.Failure)"
            continue
        }

        Show-RowProblems $item.Name $item.Preview
        $ignored = @($item.Preview.ignoredColumns)
        if ($ignored.Count -gt 0) { Write-Host "$($item.Name): columns not imported: $($ignored -join ', ')" }
    }

    $ready = @($items | Where-Object { $_.Preview })
    if ($ready.Count -eq 0) { Write-Host 'Nothing to import.'; return 1 }
    if ($ready.Count -gt 1) { Write-Host 'Files are previewed one by one: a company in two files is counted twice above but created once.' }

    Write-Host ''
    $answer = Read-Host "Import $($ready.Count) file(s)? (Y/N)"
    if ("$answer".Trim() -notmatch '^(y|yes)$') { Write-Host 'Nothing was imported.'; return 0 }

    Write-Host ''
    Write-Host 'Importing...'
    $table = foreach ($item in $ready) {
        $report = $null
        try {
            $result = Send-ImportFile 'confirm' $item $item.Preview.fileHash
            if ($result.Ok) { $report = $result.Body } else { $item.Failure = Get-ProblemText $result }
        }
        catch {
            $item.Failure = $_.Exception.GetBaseException().Message
        }

        if ($item.Failure) { New-TableRow $item.Name $item.Tag $null 'FAILED' }
        else { New-TableRow $item.Name $item.Tag $report.totals 'imported' }
    }

    Show-Table $table
    $failed = @($items | Where-Object { $_.Failure })
    if ($failed.Count -eq 0) { Write-Host 'Done.'; return 0 }

    Write-Host "$($failed.Count) file(s) failed; the others are imported:"
    foreach ($item in $failed) { Write-Host "  $($item.Name): $($item.Failure)" }
    Write-Host 'Fix them and run the script again. What is already imported will be skipped.'
    return 1
}

$code = 1
try {
    $code = Invoke-Import
}
catch {
    Write-Host "Import stopped: $($_.Exception.GetBaseException().Message)"
}
finally {
    $session.Clear()
    $http.Dispose()
}

exit $code
