using System.Text.Json;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>The invented data of the demo, built into the assembly.</summary>
internal static class DemoFiles
{
    public static T Read<T>(string name)
    {
        var resource = $"BragaDesk.Infrastructure.SeedData.{name}";
        using var stream = typeof(DemoFiles).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"{resource} is missing from the build.");
        return JsonSerializer.Deserialize<T>(stream, JsonSerializerOptions.Web) ?? throw new InvalidOperationException($"{resource} is empty.");
    }
}
