using System.IO;
using System.Reflection;
using System.Text.Json;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// The catalogue's real file URLs, sizes, resolutions, SHA-1 checksums and licences as the Wikimedia API reported them
/// when CI last ran (catalog.resolved.json, embedded in the program). It lets the app download straight from the video
/// server when the API host (commons.wikimedia.org) cannot be reached on someone's network. Every download is still
/// checked against the size and SHA-1 in it.
/// </summary>
internal sealed class ResolvedSnapshot
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public string GeneratedUtc { get; init; } = "";

    public IReadOnlyDictionary<string, ResolvedVideo> Items { get; init; } = new Dictionary<string, ResolvedVideo>();

    public static ResolvedSnapshot Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        string generated = doc.RootElement.TryGetProperty("generatedUtc", out JsonElement g) ? g.GetString() ?? "" : "";
        var items = new Dictionary<string, ResolvedVideo>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.TryGetProperty("items", out JsonElement el) && el.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty p in el.EnumerateObject())
            {
                ResolvedVideo? v = p.Value.Deserialize<ResolvedVideo>(Options);
                if (v is not null && v.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    items[p.Name] = v;
                }
            }
        }

        return new ResolvedSnapshot { GeneratedUtc = generated, Items = items };
    }

    public static ResolvedSnapshot? LoadEmbedded()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("catalog.resolved.json");
            if (stream is null)
            {
                return null;
            }

            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            AppLog.Error("The built-in catalogue snapshot could not be read", ex);
            return null;
        }
    }
}
