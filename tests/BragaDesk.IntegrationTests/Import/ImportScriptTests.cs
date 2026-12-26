using System.Diagnostics;
using System.Text;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using Xunit.Abstractions;

namespace BragaDesk.IntegrationTests.Import;

/// <summary>
/// tools/import.ps1 for real: Windows PowerShell 5.1 against the API on a localhost port and the run's bd_test_
/// database. Access tokens last one minute here, less than the script's safety margin, so it renews the session before
/// every upload.
/// </summary>
public sealed class ImportScriptTests(BragaDeskApiFactory factory, ITestOutputHelper output) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Imports_the_sample_folder_once_and_a_single_file_with_a_tag()
    {
        factory.Settings["Jwt:AccessTokenMinutes"] = "1";
        var baseUrl = factory.StartOnRealPort();
        var email = AuthHttp.NewEmail();
        var seed = Path.Combine(ImportFiles.RepositoryRoot, "seed");

        // First run: register, preview, answer N: nothing is saved.
        var declined = await RunAsync($"-Folder '{seed}' -Register -BaseUrl '{baseUrl}'", [email, AuthHttp.StrongPassword, "Script Owner", "Script Co", "N"]);
        Assert.Equal(0, declined.ExitCode);
        Assert.Contains("Nothing was imported.", declined.Output);

        // Second run: import, with one tag replaced.
        var imported = await RunAsync($"-Folder '{seed}' -TagOverride 'maple-county-prospects=juniper county' -BaseUrl '{baseUrl}'", [email, AuthHttp.StrongPassword, "Y"]);
        Assert.Equal(0, imported.ExitCode);
        Assert.Matches(@"TOTAL\s+13\s+15\s+0\s+0", imported.Output);       // previewed one by one
        Assert.Matches(@"TOTAL\s+12\s+14\s+1\s+0", imported.Output);       // created: one company is in both files

        // Third run: safe to repeat.
        var repeated = await RunAsync($"-Folder '{seed}' -BaseUrl '{baseUrl}'", [email, AuthHttp.StrongPassword, "Y"]);
        Assert.Equal(0, repeated.ExitCode);
        Assert.Contains("[already_exists]", repeated.Output);
        Assert.Matches(@"TOTAL\s+0\s+0\s+13\s+0", repeated.Output);

        // One good and one damaged file: the damaged one is named, the other still goes in.
        var folder = Directory.CreateTempSubdirectory("bragadesk-import-");
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "hazel-county-prospects.xlsx"), ImportFiles.Xlsx(["Company"], ["Hazel Sample Co"]).Content);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "broken-prospects.xlsx"), "not a workbook");
            var partly = await RunAsync($"-Folder '{folder.FullName}' -BaseUrl '{baseUrl}'", [email, AuthHttp.StrongPassword, "Y"]);
            Assert.Equal(1, partly.ExitCode);
            Assert.Contains("broken-prospects.xlsx can't be imported: The file could not be read.", partly.Output);

            var single = Path.Combine(folder.FullName, "one file.csv");
            await File.WriteAllTextAsync(single, "Company\nSingle Sample Co\n");
            Assert.Equal(0, (await RunAsync($"-File '{single}' -Tag 'my tag' -BaseUrl '{baseUrl}'", [email, AuthHttp.StrongPassword, "Y"])).ExitCode);
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        var wrongPassword = await RunAsync($"-Folder '{seed}' -BaseUrl '{baseUrl}'", [email, "Wrong-Password-123"]);
        Assert.Equal(1, wrongPassword.ExitCode);
        Assert.Contains("Sign-in failed", wrongPassword.Output);

        // What ended up in the account.
        using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
        client.WithBearer(await AuthHttp.AccessTokenAsync(await AuthHttp.LoginAsync(client, email)));
        async Task<int> TaggedAsync(string tag) =>
            (await client.GetFromJsonAsync<PagedResult<CompanyDto>>($"/api/v1/companies?tag={Uri.EscapeDataString(tag)}"))!.TotalCount;
        // cedar goes first (by name), so the company in both files carries its tag.
        Assert.Equal((7, 0, 5), (await TaggedAsync("cedar county"), await TaggedAsync("maple county"), await TaggedAsync("juniper county")));
        Assert.Equal((1, 1), (await TaggedAsync("hazel county"), await TaggedAsync("my tag")));
    }

    [Fact]
    public async Task Says_how_to_start_the_api_when_it_is_not_running()
    {
        var run = await RunAsync($"-Folder '{Path.Combine(ImportFiles.RepositoryRoot, "seed")}' -BaseUrl 'http://localhost:1'", []);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("not reachable at http://localhost:1", run.Output);
    }

    // Read-Host -AsSecureString needs a real console, so a wrapper answers the prompts by putting its own Read-Host in
    // front of the built-in one. The script itself runs unchanged. The answers travel in an environment variable.
    private async Task<(int ExitCode, string Output)> RunAsync(string arguments, string[] answers)
    {
        var script = Path.Combine(ImportFiles.RepositoryRoot, "tools", "import.ps1");
        var wrapper = $$"""
            $global:answers = New-Object System.Collections.Queue
            foreach ($a in ($env:BD_TEST_ANSWERS -split '\|')) { $global:answers.Enqueue($a) }
            function global:Read-Host([string] $Prompt, [switch] $AsSecureString) {
                Write-Host "${Prompt}: <answered>"
                $answer = $global:answers.Dequeue()
                if ($AsSecureString) { return ConvertTo-SecureString $answer -AsPlainText -Force }
                return $answer
            }
            & '{{script}}' {{arguments}}
            exit $LASTEXITCODE
            """;

        var start = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapper)) })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["BD_TEST_ANSWERS"] = string.Join('|', answers);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"import.ps1 did not finish in 60 seconds. Output so far:\n{await stdout}");
        }

        var text = await stdout;
        output.WriteLine($"> import.ps1 {arguments}\n{text}\n{await stderr}\n(exit code {process.ExitCode})\n");

        // Never the password, a token (every JWT starts with eyJ) or the refresh cookie.
        Assert.DoesNotContain(AuthHttp.StrongPassword, text);
        Assert.DoesNotContain("eyJ", text);
        Assert.DoesNotContain("bd_refresh", text);
        return (process.ExitCode, text);
    }
}
