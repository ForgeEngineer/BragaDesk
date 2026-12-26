using System.Text.Json;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;
using BragaDesk.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace BragaDesk.Infrastructure.Ai;

/// <summary>
/// The configured models with their prices, from <c>seed/ai/prices.json</c> (built into the assembly). A model without a known
/// price counts as not set up: its cost could not be kept under the caps.
/// </summary>
public sealed class AiSetup(IOptions<AnthropicOptions> options, IOptions<DevOptions> dev) : IAiSetup
{
    private const string Resource = "BragaDesk.Infrastructure.ai-prices.json";
    private const string PlaceholderMarker = "CHANGE_ME";

    private static readonly Lazy<IReadOnlyDictionary<string, AiModel>> Models = new(ReadPrices);

    public AiModel? For(AiFeature feature)
    {
        var settings = options.Value;
        var name = (feature == AiFeature.Capture ? settings.CaptureModel : settings.DraftModel)?.Trim();
        return (dev.Value.FakeAi || HasKey(settings)) && name is not null ? Models.Value.GetValueOrDefault(name) : null;
    }

    public static bool HasKey(AnthropicOptions settings) =>
        !string.IsNullOrWhiteSpace(settings.ApiKey) && !settings.ApiKey.Contains(PlaceholderMarker, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, AiModel> ReadPrices()
    {
        using var stream = typeof(AiSetup).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"{Resource} is missing from the build.");
        var file = JsonSerializer.Deserialize<PriceFile>(stream, JsonSerializerOptions.Web) ?? throw new InvalidOperationException($"{Resource} is empty.");
        return file.Models.ToDictionary(m => m.Name, StringComparer.Ordinal);
    }

    private sealed record PriceFile(IReadOnlyList<AiModel> Models);
}
