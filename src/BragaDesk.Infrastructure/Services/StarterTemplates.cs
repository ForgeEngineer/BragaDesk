using System.Text.Json;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.Infrastructure.Services;

/// <summary>Reads <c>SeedData/starter-templates.json</c>, which is built into the assembly.</summary>
public sealed class StarterTemplates : IStarterTemplates
{
    private const string Resource = "BragaDesk.Infrastructure.SeedData.starter-templates.json";

    private readonly Lazy<IReadOnlyList<StarterTemplate>> _all = new(Read);

    public IReadOnlyList<StarterTemplate> All => _all.Value;

    private static IReadOnlyList<StarterTemplate> Read()
    {
        using var stream = typeof(StarterTemplates).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"{Resource} is missing from the build.");
        return JsonSerializer.Deserialize<List<StarterTemplate>>(stream, JsonSerializerOptions.Web) ?? [];
    }
}
