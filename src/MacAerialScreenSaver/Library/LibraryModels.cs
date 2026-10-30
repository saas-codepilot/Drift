using System.Text.Json;
using System.Text.Json.Serialization;

namespace MacAerialScreenSaver.Library;

/// <summary>Describes where videos come from, shown to the user next to every item.</summary>
internal sealed class SourceInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Kind of source: "commons" (Wikimedia Commons) or "direct" (a plain file URL).</summary>
    public string Kind { get; set; } = "";
    public string Url { get; set; } = "";
    public string TermsUrl { get; set; } = "";
    public string Notes { get; set; } = "";
}

/// <summary>One video the library knows about. It holds no file data, only where to find it.</summary>
internal sealed class CatalogItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public string SourceId { get; set; } = "";
    /// <summary>Source specific key. For Commons: "File:Name.webm", or without an extension to try webm, mp4 and ogv.</summary>
    public string SourceKey { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Seconds at the start that are skipped (a title card in the original footage). 0 = none.</summary>
    public double StartTrimSeconds { get; set; }
    /// <summary>Seconds at the end that are skipped (an end card, credits or a music caption in the original footage). 0 = none.</summary>
    public double EndTrimSeconds { get; set; }
}

/// <summary>What a source reports about one video right now (real URL, size, resolution, licence).</summary>
internal sealed record ResolvedVideo(
    string DownloadUrl,
    long SizeBytes,
    int Width,
    int Height,
    double DurationSeconds,
    string LicenseName,
    string LicenseUrl,
    string Author,
    string PageUrl,
    string Sha1,
    string Mime,
    string PreviewUrl = "",
    int PreviewWidth = 0,
    int PreviewHeight = 0,
    long PreviewSizeBytes = 0,
    int ThumbSeconds = 0)
{
    /// <summary>A small stream the source itself offers (Commons transcodes), so the video can be watched without downloading the original.</summary>
    [JsonIgnore]
    public bool HasPreview => PreviewUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool LicenseAllowed => LicensePolicy.IsAllowed(LicenseName);

    /// <summary>"3840x2160", or an empty string when unknown.</summary>
    [JsonIgnore]
    public string ResolutionText => Width > 0 && Height > 0 ? $"{Width}x{Height}" : "";

    /// <summary>
    /// "4K", "1080p", "720p", "Low resolution" or an empty string. Judged from the real pixel size reported by the
    /// source (the longer side, so portrait and wide-screen clips are not mislabelled). Never from the title.
    /// </summary>
    [JsonIgnore]
    public string QualityLabel => QualityOf(Width, Height);

    public static string QualityOf(int width, int height)
    {
        int longSide = Math.Max(width, height);
        return longSide >= 3400 ? "4K" : longSide >= 1900 ? "1080p" : longSide >= 1200 ? "720p" : longSide > 0 ? "Low resolution" : "";
    }

    /// <summary>A plain warning when the file itself is low resolution or portrait, or an empty string.</summary>
    public static string QualityNoteOf(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return "";
        }

        if (Math.Max(width, height) < 1200)
        {
            return $"This file is only {width}x{height}. On a full screen it will look soft; it is shown at its real size, not enlarged and relabelled as HD.";
        }

        if (height > width)
        {
            return "Portrait video: it will show black bars (or be cropped heavily with 'Fill the screen').";
        }

        return "";
    }
}

internal enum LibraryErrorKind
{
    Network,
    Http,
    NotFound,
    LicenseNotAllowed,
    LowDiskSpace,
    Corrupt,
    Cancelled,
    Disk,
    Unknown,
}

/// <summary>An error with a plain-language message that can be shown to the user as it is.</summary>
internal sealed class LibraryException : Exception
{
    public LibraryErrorKind Kind { get; }

    public LibraryException(LibraryErrorKind kind, string message, Exception? inner = null) : base(message, inner)
    {
        Kind = kind;
    }
}

internal sealed class Catalog
{
    public int Version { get; set; } = 1;
    public List<SourceInfo> Sources { get; set; } = new();
    public List<CatalogItem> Items { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Reads catalog JSON. Entries without an id, title or source are dropped, duplicates keep the first.</summary>
    public static Catalog Parse(string json)
    {
        var parsed = JsonSerializer.Deserialize<Catalog>(json, Options) ?? new Catalog();
        parsed.Sources = (parsed.Sources ?? new()).Where(s => !string.IsNullOrWhiteSpace(s.Id)).ToList();
        parsed.Items = (parsed.Items ?? new())
            .Where(i => !string.IsNullOrWhiteSpace(i.Id) && !string.IsNullOrWhiteSpace(i.Title)
                        && !string.IsNullOrWhiteSpace(i.SourceId) && !string.IsNullOrWhiteSpace(i.SourceKey))
            .GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        return parsed;
    }

    /// <summary>Adds the entries of <paramref name="extra"/> (for example the user's own catalog file). Existing ids win.</summary>
    public Catalog Merge(Catalog extra)
    {
        var merged = new Catalog { Version = Version };
        merged.Sources = Sources.Concat(extra.Sources.Where(s => !Sources.Any(o => SameId(o.Id, s.Id)))).ToList();
        merged.Items = Items.Concat(extra.Items.Where(i => !Items.Any(o => SameId(o.Id, i.Id)))).ToList();
        return merged;
    }

    public SourceInfo? FindSource(string id) => Sources.FirstOrDefault(s => SameId(s.Id, id));

    public CatalogItem? FindItem(string id) => Items.FirstOrDefault(i => SameId(i.Id, id));

    public IReadOnlyList<string> Categories => Items.Select(i => i.Category).Where(c => !string.IsNullOrWhiteSpace(c))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();

    private static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
