using System.IO;
using System.Reflection;
using System.Text.Json;

namespace MacAerialScreenSaver.Library;

/// <summary>What CI measured about one clip: how fast the camera really moves, hard cuts, codec, frame rate, and the resulting verdict.</summary>
internal sealed record ClipQuality(string Status, string Reason, double SpeedPctPerSec, int Cuts, string Codec, double Fps)
{
    public const string Approved = "Approved";
    public const string Review = "Review";
    public const string Rejected = "Rejected";
}

/// <summary>catalog.quality.json, written by the "Measure clip motion" CI job (tools/motion) and embedded in the program.</summary>
internal sealed class CatalogQuality
{
    public static readonly CatalogQuality Empty = new(new Dictionary<string, ClipQuality>(), "");

    private readonly IReadOnlyDictionary<string, ClipQuality> _items;

    private CatalogQuality(IReadOnlyDictionary<string, ClipQuality> items, string generated)
    {
        _items = items;
        GeneratedUtc = generated;
    }

    public string GeneratedUtc { get; }

    public int Count => _items.Count;

    public ClipQuality? Find(string id) => _items.TryGetValue(id, out ClipQuality? q) ? q : null;

    public static CatalogQuality Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        string generated = doc.RootElement.TryGetProperty("generatedUtc", out JsonElement g) ? g.GetString() ?? "" : "";
        var items = new Dictionary<string, ClipQuality>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.TryGetProperty("items", out JsonElement el) && el.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty p in el.EnumerateObject())
            {
                JsonElement v = p.Value;
                items[p.Name] = new ClipQuality(
                    Str(v, "status"), Str(v, "reason"), Num(v, "speedPctPerSec"), (int)Num(v, "cuts"), Str(v, "codec"), Num(v, "fps"));
            }
        }

        return new CatalogQuality(items, generated);
    }

    /// <summary>The embedded file, or Empty if it is missing or unreadable (the app then treats clips as "not assessed" and shows them).</summary>
    public static CatalogQuality LoadEmbedded()
    {
        try
        {
            using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream("catalog.quality.json");
            if (s is null)
            {
                return Empty;
            }

            using var reader = new StreamReader(s);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return Empty;
        }
    }

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Num(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}
