using System.Text.Json;

namespace BragaDesk.Application.Features.Ai;

/// <summary>
/// Reads an AI answer property by property and collects everything that is not exactly as asked: a missing, extra or repeated
/// property, the wrong type, an unknown value, a text that is too long. The provider's own schema check is not relied on.
/// </summary>
public sealed class StrictJson
{
    private readonly JsonElement _root;
    private readonly string _path;
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);

    private StrictJson(JsonElement root, string path, List<string> problems)
    {
        _root = root;
        _path = path;
        Problems = problems;
    }

    public List<string> Problems { get; }

    /// <summary>Null when it is not a JSON object at all.</summary>
    public static StrictJson? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object ? new StrictJson(document.RootElement.Clone(), string.Empty, []) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string Text(string name, int maxLength)
    {
        if (Get(name, JsonValueKind.String) is not { } value)
        {
            return string.Empty;
        }

        var text = value.GetString()!.Trim();
        if (text.Length > maxLength)
        {
            Problems.Add($"{_path}{name} is longer than {maxLength} characters.");
        }

        return text;
    }

    /// <summary>The place of the value in the list. The provider may change upper and lower case, so that is ignored.</summary>
    public int OneOf(string name, string[] allowed)
    {
        if (Get(name, JsonValueKind.String) is not { } value)
        {
            return 0;
        }

        var at = Array.FindIndex(allowed, a => a.Equals(value.GetString()!.Trim(), StringComparison.OrdinalIgnoreCase));
        if (at < 0)
        {
            Problems.Add($"{_path}{name} must be one of: {string.Join(", ", allowed)}.");
        }

        return Math.Max(at, 0);
    }

    public bool Flag(string name)
    {
        _read.Add(name);
        if (_root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        Problems.Add($"{_path}{name} must be true or false.");
        return false;
    }

    public IReadOnlyList<string> Texts(string name, int maxCount, int maxLength)
    {
        var texts = new List<string>();
        foreach (var item in Items(name, maxCount))
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString()!.Trim().Length > maxLength)
            {
                Problems.Add($"{_path}{name} holds texts of at most {maxLength} characters.");
            }
            else if (!string.IsNullOrWhiteSpace(item.GetString()))
            {
                texts.Add(item.GetString()!.Trim());
            }
        }

        return texts;
    }

    public IReadOnlyList<T> Objects<T>(string name, int maxCount, Func<StrictJson, T> read)
    {
        var objects = new List<T>();
        foreach (var (item, index) in Items(name, maxCount).Select((item, index) => (item, index)))
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                Problems.Add($"{_path}{name} holds objects.");
                continue;
            }

            var inner = new StrictJson(item, $"{_path}{name}[{index}].", Problems);
            objects.Add(read(inner));
            inner.Done();
        }

        return objects;
    }

    /// <summary>Call after reading everything: any other property is a problem.</summary>
    public void Done() =>
        Problems.AddRange(_root.EnumerateObject().Where(p => !_read.Contains(p.Name)).Select(_ => $"{(_path.Length == 0 ? "The answer" : _path.TrimEnd('.'))} has a property that was not asked for."));

    private List<JsonElement> Items(string name, int maxCount)
    {
        if (Get(name, JsonValueKind.Array) is not { } array)
        {
            return [];
        }

        if (array.GetArrayLength() > maxCount)
        {
            Problems.Add($"{_path}{name} holds at most {maxCount} entries.");
        }

        return array.EnumerateArray().Take(maxCount).ToList();
    }

    private JsonElement? Get(string name, JsonValueKind kind)
    {
        _read.Add(name);
        if (_root.TryGetProperty(name, out var value) && value.ValueKind == kind)
        {
            return value;
        }

        Problems.Add($"{_path}{name} is missing or is not {(kind == JsonValueKind.Array ? "a list" : "a text")}.");
        return null;
    }
}
