using BragaDesk.IntegrationTests.Import;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>The API as on a server: Production, with a small made-up PWA in wwwroot and a log folder of its own.</summary>
internal sealed class Server : IDisposable
{
    public const string Script = "main-ABCD1234.js";

    public Server(params (string Key, string Value)[] settings)
    {
        Directory.CreateDirectory(Path.Combine(Site, "help"));
        Directory.CreateDirectory(Path.Combine(Site, "media"));

        // The real page, so what is checked is the real script inside it.
        File.Copy(Path.Combine(ImportFiles.RepositoryRoot, "src", "BragaDesk.PWA", "src", "index.html"), Path.Combine(Site, "index.html"));
        foreach (var file in new[] { Script, "styles-ABCD1234.css", "ngsw-worker.js", "ngsw.json", "manifest.webmanifest", "media/font-normal-ABCD1234.woff2", "help/one.png" })
        {
            File.WriteAllText(Path.Combine(Site, file), "{}");
        }

        Factory = new BragaDeskApiFactory { EnvironmentName = "Production" };
        Factory.Settings["webroot"] = Site;
        Factory.Settings["Logs:Folder"] = Logs;
        foreach (var (key, value) in settings)
        {
            Factory.Settings[key] = value;
        }
    }

    public BragaDeskApiFactory Factory { get; }

    public string Folder { get; } = Directory.CreateTempSubdirectory("bd-test-server-").FullName;

    public string Site => Path.Combine(Folder, "wwwroot");

    public string Logs => Path.Combine(Folder, "logs");

    // Not localhost, which the framework leaves out of HSTS.
    public HttpClient Https() => Client("https://app.x.example");

    public HttpClient Http() => Client("http://app.x.example");

    public string Log() => string.Concat(Directory.GetFiles(Logs, "log-*.txt").Select(Read));

    public string StartProblem() => Read(Path.Combine(Logs, "start-problem.txt"));

    public void Dispose()
    {
        Factory.Dispose();
        Directory.Delete(Folder, recursive: true);
    }

    private static string Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private HttpClient Client(string address) =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(address), AllowAutoRedirect = false, HandleCookies = false });
}
