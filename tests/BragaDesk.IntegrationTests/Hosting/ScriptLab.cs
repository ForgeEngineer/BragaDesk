using BragaDesk.IntegrationTests.Import;
using BragaDesk.IntegrationTests.Postgres;
using Npgsql;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>
/// A copy of the scripts and of the few files they read, with a user folder of its own, so that the real ones run unchanged and
/// touch nothing of this computer. In place of dotnet and npm there are two that only write down that they were called.
/// </summary>
internal sealed class ScriptLab : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("bd-test-scripts-");

    public ScriptLab()
    {
        var from = ImportFiles.RepositoryRoot;
        foreach (var folder in new[] { "tools", "tools/lib", "tools/server", "src/BragaDesk.Infrastructure/Persistence/Migrations" })
        {
            Directory.CreateDirectory(InProject(folder));
            foreach (var file in Directory.GetFiles(Path.Combine(from, folder)))
            {
                File.Copy(file, Path.Combine(InProject(folder), Path.GetFileName(file)));
            }
        }

        foreach (var file in new[] { "docs/server-settings.example.json", "LICENSE.md", "THIRD-PARTY-NOTICES.md", "src/BragaDesk.PWA/src/app/app-info.ts" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(InProject(file))!);
            File.Copy(Path.Combine(from, file), InProject(file));
        }

        foreach (var folder in new[] { "src/BragaDesk.PWA/node_modules", "src/BragaDesk.API/Properties", "src/BragaDesk.PWA/dist/bragadesk-pwa/browser" })
        {
            Directory.CreateDirectory(InProject(folder));
        }

        foreach (var file in new[] { "browser/index.html", "browser/ngsw.json", "browser/ngsw-worker.js", "3rdpartylicenses.txt" })
        {
            File.WriteAllText(Path.Combine(InProject("src/BragaDesk.PWA/dist/bragadesk-pwa"), file), "{}");
        }

        Directory.CreateDirectory(UserFolder);
        Directory.CreateDirectory(Path.Combine(_root.FullName, "bin"));

        // "publish" makes one file where -o says. Everything else ends at once, as if it had failed to start.
        File.WriteAllText(Path.Combine(_root.FullName, "bin", "dotnet.cmd"), $"""
            @echo off
            echo dotnet %1 >> "{Calls}"
            if exist "{Backups}\*.dump" echo there is a backup >> "{Calls}"
            if not "%1"=="publish" exit /b 1
            :next
            if "%~1"=="" exit /b 0
            if "%~1"=="-o" mkdir "%~2" & echo x > "%~2\BragaDesk.API.dll" & exit /b 0
            shift
            goto next
            """.ReplaceLineEndings("\r\n"));
        File.WriteAllText(Path.Combine(_root.FullName, "bin", "npm.cmd"), $"@echo npm %1 >> \"{Calls}.npm\"\r\n");
    }

    public string UserFolder => Path.Combine(_root.FullName, "user");

    public string Backups => Path.Combine(_root.FullName, "backups");

    public string LaunchSettings => InProject("src/BragaDesk.API/Properties/launchSettings.json");

    /// <summary>What was started: dotnet in order, then npm. dev.ps1 starts both in the same moment, so each writes in a file of its own.</summary>
    public string Called => string.Concat(new[] { Calls, Calls + ".npm" }.Where(File.Exists).Select(File.ReadAllText));

    private string Calls => Path.Combine(_root.FullName, "calls.txt");

    public string InProject(string path) => Path.GetFullPath(Path.Combine(_root.FullName, "project", path));

    /// <summary>The example file of the project, for this database and for ports that nobody uses.</summary>
    public void PutExample(string connectionString)
    {
        var text = File.ReadAllText(Path.Combine(ImportFiles.RepositoryRoot, "src", "BragaDesk.API", "Properties", "launchSettings.example.json"));
        var database = new NpgsqlConnectionStringBuilder(connectionString);
        text = text.Replace("Host=localhost;Port=5432;Database=bragadesk;Username=CHANGE_ME", $"Host={database.Host};Port={database.Port};Database={database.Database};Username={database.Username}", StringComparison.Ordinal)
            .Replace("7263", "47263", StringComparison.Ordinal).Replace("5044", "45044", StringComparison.Ordinal).Replace("4200", "44200", StringComparison.Ordinal);
        Assert.DoesNotContain("Database=bragadesk;", text);
        File.WriteAllText(LaunchSettings.Replace(".json", ".example.json", StringComparison.Ordinal), text);
    }

    /// <summary>The settings of a day that is not the first.</summary>
    public void PutSettings(string connectionString)
    {
        PutExample(connectionString);
        File.WriteAllText(LaunchSettings, File.ReadAllText(LaunchSettings.Replace(".json", ".example.json", StringComparison.Ordinal))
            .Replace("Password=CHANGE_ME", "Password=" + new NpgsqlConnectionStringBuilder(connectionString).Password, StringComparison.Ordinal));
    }

    /// <summary>Runs one of the scripts. Read-Host needs a real console, so one in front of it gives the answers; with none left it fails.</summary>
    public async Task<(int ExitCode, string Output)> RunAsync(string script, params string[] answers)
    {
        // A certificate, so that none is made for this computer.
        if (!Directory.Exists(InProject("ssl")))
        {
            using var key = System.Security.Cryptography.RSA.Create(2048);
            using var certificate = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=x", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            Directory.CreateDirectory(InProject("ssl"));
            await File.WriteAllTextAsync(InProject("ssl/localhost.pem"), certificate.ExportCertificatePem());
            await File.WriteAllTextAsync(InProject("ssl/localhost-key.pem"), key.ExportPkcs8PrivateKeyPem());
        }

        File.Delete(Calls);
        File.Delete(Calls + ".npm");
        var run = await PowerShellScript.RunAsync(
            $$"""
            $global:answers = New-Object System.Collections.Queue
            if ($env:BD_TEST_ANSWERS) { foreach ($a in ($env:BD_TEST_ANSWERS -split '\|')) { $global:answers.Enqueue($a) } }
            function global:Write-Host([string] $Text, $ForegroundColor) { [Console]::Out.WriteLine($Text) } # the real one breaks lines at 80 letters
            function global:Read-Host([string] $Prompt, [switch] $AsSecureString) {
                if (-not $global:answers.Count) { throw "Nobody answers: $Prompt" }
                Write-Host "ASKED ${Prompt}"
                $answer = $global:answers.Dequeue()
                if (-not $AsSecureString) { return $answer }
                if ($answer) { return ConvertTo-SecureString $answer -AsPlainText -Force }
                New-Object Security.SecureString
            }
            & .\tools\{{script}}
            """,
            InProject("."),
            new Dictionary<string, string>
            {
                ["BD_TEST_ANSWERS"] = string.Join('|', answers), ["USERPROFILE"] = UserFolder,
                ["PATH"] = Path.Combine(_root.FullName, "bin") + ";" + Environment.GetEnvironmentVariable("PATH"),
            });
        return (run.ExitCode, run.Output + run.Errors);
    }

    public void Dispose() => _root.Delete(recursive: true);
}
