# Shared by publish.ps1, reset-password.ps1 and e2e.ps1 (dot-sourced after common.ps1). Windows PowerShell 5.1. Nothing here prints a value.

$RequiredServerSettings = 'ConnectionStrings__DefaultConnection', 'Client__Origin', 'Jwt__Issuer', 'Jwt__Audience', 'Jwt__SigningKey', 'DataProtection__KeysPath'

# Whether these are the settings of the public demo.
function Test-DemoSettings([hashtable] $Values) { "$($Values['Demo__Enabled'])".Trim() -eq 'true' }

# What this server needs. The demo has no mailbox passwords, so it needs no folder for their keys.
function Get-RequiredServerSettings([hashtable] $Values) {
    $RequiredServerSettings | Where-Object { $_ -ne 'DataProtection__KeysPath' -or -not (Test-DemoSettings $Values) }
}

# Secrets the demo never uses. A server that everybody visits should not hold them, so they stay out of its web.config.
function Get-UnusedDemoSettings([hashtable] $Values) {
    if (Test-DemoSettings $Values) { @($Values.Keys) -match '^(Anthropic__|DataProtection__)' | Sort-Object }
}

# The settings of the server: a flat JSON file like docs\server-settings.example.json, kept outside the repository.
function Read-ServerSettings([string] $Path) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw "The settings file was not found: $full" }
    if ($full.StartsWith($RepoRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The settings file is inside the repository. It holds passwords: keep it in a folder outside.'
    }

    # What the reader says about a mistake could quote part of the file, so it is not passed on.
    try { $json = [IO.File]::ReadAllText($full) | ConvertFrom-Json } catch { throw 'The settings file could not be read. It must be JSON like docs\server-settings.example.json.' }
    $values = @{}
    foreach ($entry in $json.PSObject.Properties) {
        if ($entry.Value -is [Management.Automation.PSCustomObject] -or $entry.Value -is [array]) {
            throw "The setting $($entry.Name) must be one text, as in docs\server-settings.example.json."
        }
        if ($entry.Name -notmatch '^[A-Za-z][A-Za-z0-9_.]*$') { throw 'The settings file has a name that is not a setting. Names look like Jwt__Issuer.' }
        # true and false as the app reads them, and numbers the same in every language of Windows.
        $values[$entry.Name] = [Convert]::ToString($entry.Value, [Globalization.CultureInfo]::InvariantCulture)
    }
    $values
}

# web.config from the template, with the settings in it. Gives back the names that still have to be filled in.
function Write-WebConfig([string] $Template, [string] $Destination, [hashtable] $Values) {
    $xml = New-Object Xml.XmlDocument
    $xml.PreserveWhitespace = $true
    $xml.Load($Template)
    $list = $xml.SelectSingleNode('//aspNetCore/environmentVariables')
    $all = @{}
    $unused = @(Get-UnusedDemoSettings $Values)
    foreach ($name in $Values.Keys) { if ($name -notin $unused) { $all[$name] = $Values[$name] } }
    if ($all.ContainsKey('ASPNETCORE_ENVIRONMENT')) {
        if ($all['ASPNETCORE_ENVIRONMENT'] -ne 'Production') { throw 'ASPNETCORE_ENVIRONMENT must be Production on a server. Take it out of the settings file.' }
        $all.Remove('ASPNETCORE_ENVIRONMENT')
    }
    $missing = @()
    foreach ($name in Get-RequiredServerSettings $Values) {
        if (-not $all[$name]) { $all[$name] = 'CHANGE_ME' }
    }
    foreach ($name in $all.Keys | Sort-Object) {
        if ($all[$name] -match 'CHANGE_ME') { $missing += $name }
        $node = $xml.CreateElement('environmentVariable')
        $node.SetAttribute('name', $name)
        $node.SetAttribute('value', $all[$name])
        $null = $list.AppendChild($xml.CreateWhitespace('  '))
        $null = $list.AppendChild($node)
        $null = $list.AppendChild($xml.CreateWhitespace("`r`n        "))
    }
    $xml.Save($Destination)
    , $missing
}

# The settings a web.config carries, as the server will give them to the app.
function Read-WebConfigSettings([string] $Path) {
    $xml = New-Object Xml.XmlDocument
    $xml.Load($Path)
    $values = @{}
    foreach ($node in $xml.SelectNodes('//aspNetCore/environmentVariables/environmentVariable')) { $values[$node.GetAttribute('name')] = $node.GetAttribute('value') }
    $values
}

# The secrets on this computer that must never leave it, by name. Never printed.
function Get-LocalSecrets {
    $secrets = @{}
    $path = Join-Path $ApiDir 'Properties\launchSettings.json'
    if (-not (Test-Path $path)) { return $secrets }
    $settings = Get-LaunchSettings
    $i = 0
    foreach ($entry in $settings.profiles.PSObject.Properties) {
        foreach ($name in 'Jwt__SigningKey', 'Anthropic__ApiKey') {
            $value = [string] $entry.Value.environmentVariables.$name
            if ($value.Length -ge 12 -and $value -notmatch 'CHANGE_ME') { $secrets["$name#$i"] = $value }
        }
        $i++
    }
    try {
        $password = (Get-DatabaseSettings).Password
        # Alone it can be an ordinary word that is in many files; written like this it is the password.
        if ($password -and $password -notmatch 'CHANGE_ME') { $secrets['the database password'] = "Password=$password" }
    }
    catch { } # no connection string here, so none to look for
    $secrets
}

# Everything in a published folder that must not be on a server. Names files and settings, never a value. Empty = fine.
function Find-PublishProblems([string] $Folder, [hashtable] $Secrets = @{}) {
    $root = (Resolve-Path -LiteralPath $Folder).Path.TrimEnd('\')
    $latin = [Text.Encoding]::GetEncoding(28591)
    $problems = New-Object Collections.Generic.List[string]
    foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File -Force) {
        $name = $file.FullName.Substring($root.Length + 1)
        $what = switch -Regex ($name) {
            '(^|\\)launchSettings[^\\]*\.json$' { 'the settings of your own computer'; break }
            '(^|\\)appsettings\.(?!Production\.json$)[^\\]+\.json$' { 'development settings'; break }
            '(^|\\)(xunit|testhost|NetArchTest|Mono\.Cecil|SmtpServer|ClosedXML|Microsoft\.(NET\.Test|TestPlatform|VisualStudio\.TestPlatform|AspNetCore\.(Mvc\.Testing|TestHost))|playwright)[^\\]*$' { 'a test tool'; break }
            '(^|\\)BragaDesk\.[^\\]*(Tests?|AiCheck|ResetPassword)\.[^\\]+$' { 'a test or a tool of the project'; break }
            '(^|\\)(node_modules|tests?|seed|tools|ssl|App_Data)\\' { 'a folder of the project that the app does not need'; break }
            '^wwwroot\\help\\import-example\.xlsx$' { $null; break } # the invented example people can download
            '\.(xlsx?|csv|dump|sql)$' { 'sample or real data'; break }
            '\.(pfx|key|pem|p12)$|(^|\\)\.env' { 'a key or a secret'; break }
            '\.(ts|cs|csproj|map|http|ps1)$' { 'source code'; break }
        }
        if ($what) { $problems.Add("$name  ($what)"); continue }

        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $text = $latin.GetString($bytes)
        if ($name -eq 'BragaDesk.Infrastructure.dll' -and $text.Contains('DevFakes')) { $problems.Add("$name  (a Debug build: it has the made-up AI and mail server)") }
        if ($name -notmatch '\.(dll|pdb|exe)$' -and $text -match 'sk-ant-[\w\-]{16,}|-----BEGIN [A-Z ]*PRIVATE KEY-----' -and $name -ne 'web.config') { $problems.Add("$name  (a key)") }
        foreach ($secret in $Secrets.Keys) {
            $label = $secret -replace '#\d+$', ''
            # What you put into your own settings file is meant to be in web.config, except the key of another place.
            if ($name -eq 'web.config' -and $label -ne 'Jwt__SigningKey') { continue }
            $wide = $latin.GetString([Text.Encoding]::Unicode.GetBytes($Secrets[$secret]))
            $plain = $latin.GetString([Text.Encoding]::UTF8.GetBytes($Secrets[$secret]))
            if ($text.Contains($plain) -or $text.Contains($wide)) {
                $problems.Add("$name  (the value of $label from launchSettings.json" + $(if ($name -eq 'web.config') { '; make a new one for the server)' } else { ')' }))
            }
        }
    }
    , @($problems | Sort-Object -Unique)
}

# ---- Asking for the settings, the first time (publish.ps1)

# Where the settings of the server are kept: outside the repository, next to the copy of launchSettings.json.
function Get-ServerSettingsPath([bool] $IsDemo) {
    Join-Path $env:USERPROFILE $(if ($IsDemo) { 'BragaDesk-demo-settings.json' } else { 'BragaDesk-server-settings.json' })
}

# What is wrong with a connection string, never quoting it. $null = fine.
function Get-ConnectionProblem([string] $Text, [bool] $IsDemo, [bool] $AllowsThisComputer) {
    $form = 'It must look like Host=...;Port=5432;Database=...;Username=...;Password=...'
    if (-not "$Text".Trim()) { return "The connection string is empty. $form" }
    if ($Text -match '^\s*postgres(ql)?://') { return "This is the form that starts with postgresql://. $form Many providers show it under .NET or Npgsql." }
    try { $parts = Get-DatabaseSettings $Text } catch { return "The connection string can't be read. $form" }
    $names = [ordered]@{
        'server (Host)'       = 'Host', 'Server'
        'database (Database)' = 'Database', 'DB'
        'user (Username)'     = 'Username', 'User Name', 'User ID', 'UserId', 'UID'
        'password (Password)' = 'Password', 'Pwd', 'PSW'
    }
    foreach ($what in $names.Keys) {
        $value = ''
        foreach ($name in $names[$what]) { if ($parts.Builder.ContainsKey($name)) { $value = "$($parts.Builder.get_Item($name))".Trim(); break } }
        if (-not $value) { return "The connection string has no $what. $form" }
        # A real password may have such signs in it, but it is not made of nothing else.
        if ($value -match 'CHANGE_ME|^\.{3}$|^<.*>$|^\{.*\}$|^\[(?![0-9a-f]*:).*\]$|^your[-_ ]?(own[-_ ]?)?(database[-_ ]?|db[-_ ]?|postgres[-_ ]?)?(password|host|server|user|username|database|db|name)$') {
            return "The connection string still has example text for the $what. Replace it with the real one."
        }
    }
    if (-not $IsDemo) { return $null }
    if ($parts.Database.Trim() -eq 'bragadesk') {
        return 'The database is called bragadesk, like the one with real customers. The demo deletes accounts, so it needs a new, empty database with another name.'
    }
    if (-not $AllowsThisComputer) {
        foreach ($server in $parts.Host -split ',') {
            $server = $server.Trim() -replace '^\[(.*)\](:\d+)?$', '$1' -replace '^([^:]+):\d+$', '$1'
            $address = $null
            $isAddress = [Net.IPAddress]::TryParse($server, [ref] $address)
            if ($server -in '', '.', 'localhost', '(local)', $env:COMPUTERNAME -or $server -like '*.localhost' -or
                ($isAddress -and ([Net.IPAddress]::IsLoopback($address) -or "$address" -in '0.0.0.0', '::' -or "$address" -like '::ffff:127.*'))) {
                return 'The database is on localhost: this computer, which the server of the demo can''t reach. Use the address your hosting gives you.'
            }
        }
    }
}

# The address people open, as Client__Origin wants it; or what is wrong.
function Read-Address([string] $Text) {
    $Text = "$Text".Trim().TrimEnd('/')
    if ($Text -and $Text -notmatch '://') { $Text = "https://$Text" }
    $uri = $null
    if ($Text -match 'CHANGE_ME|your[-_]?(own[-_]?)?(address|site|domain|business)' -or -not [Uri]::TryCreate($Text, [UriKind]::Absolute, [ref] $uri) -or -not $uri.Host) {
        return @{ Problem = 'Write the address people will open, for example https://app.your-business.example' }
    }
    if ($uri.Scheme -ne 'https') { return @{ Problem = 'The address must start with https://' } }
    if ($uri.AbsolutePath -ne '/' -or $uri.Query -or $uri.Fragment -or $uri.UserInfo) { return @{ Problem = 'Write the address only, with nothing after the name.' } }
    if ($uri.IsLoopback) { return @{ Problem = 'This is the address of your own computer. Write the one of the server.' } }
    @{ Value = $uri.GetLeftPart([UriPartial]::Authority) }
}

# Asks until the answer is good, at most five times. $Check gives back Value or Problem.
function Read-Answer([string] $Question, [scriptblock] $Check, [switch] $Hidden) {
    for ($try = 1; $try -le 5; $try++) {
        $answer = if ($Hidden) { Read-Secret $Question } else { Read-Host $Question }
        $result = & $Check $answer
        if (-not $result.Problem) { return $result.Value }
        Write-Host $result.Problem -ForegroundColor Yellow
    }
    throw 'Nothing was saved. Run this again when you have the answer.'
}

# Asks for what only a person knows, makes the rest, and saves the file. Never overwrites one.
function New-ServerSettings([string] $Path, [bool] $IsDemo) {
    if ($Path.StartsWith($RepoRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Your user folder is inside the repository, so the settings can''t be kept there. Use -Settings.' }
    Write-Host $(if ($IsDemo) { 'The first time: two questions about the server of the public demo.' } else { 'The first time: three questions about your server.' }) -ForegroundColor Green
    $values = [ordered]@{}
    $example = [IO.File]::ReadAllText((Join-Path $RepoRoot 'docs\server-settings.example.json')) | ConvertFrom-Json
    foreach ($entry in $example.PSObject.Properties) { $values[$entry.Name] = $entry.Value }

    $values['Client__Origin'] = Read-Answer 'The address people will open (https://...)' { param($a) Read-Address $a }
    Write-Host 'The connection string of the database, from your hosting or database provider. It is not shown while you paste it.'
    $values['ConnectionStrings__DefaultConnection'] = Read-Answer 'Connection string' -Hidden {
        param($a) @{ Problem = (Get-ConnectionProblem $a $IsDemo $false); Value = "$a".Trim() }
    }
    if ($IsDemo) {
        $values.Remove('DataProtection__KeysPath') # the demo has no mailbox passwords
        $values.Remove('Auth__AllowRegistration') # and a form of its own
    }
    else {
        Write-Host 'The keys that lock mailbox passwords need a folder on the server that visitors can''t open: next to the website folder, not inside it.'
        $values['DataProtection__KeysPath'] = Read-Answer 'Full path of that folder on the server' {
            param($a)
            $a = "$a".Trim().Trim('"')
            if ($a -notmatch '^([A-Za-z]:\\|\\\\)[^<>|?*"]+$' -or $a -match 'CHANGE_ME') { @{ Problem = 'Write a full path, for example D:\sites\my-app-keys' } } else { @{ Value = $a } }
        }
    }
    $values['Jwt__Issuer'] = $values['Jwt__Audience'] = $(if ($IsDemo) { 'bragadesk-demo' } else { 'bragadesk' })
    $values['Jwt__SigningKey'] = New-SigningKey
    $values['Demo__Enabled'] = "$IsDemo".ToLowerInvariant()

    $file = New-Object IO.FileStream $Path, ([IO.FileMode]::CreateNew) # refuses to overwrite
    try { $bytes = (New-Object Text.UTF8Encoding $false).GetBytes(($values | ConvertTo-Json)); $file.Write($bytes, 0, $bytes.Length) } finally { $file.Dispose() }
    Write-Host 'Saved. This file holds the password of the database: keep it private, and keep a copy in a safe place.'
    Write-Host "  $Path"
}
