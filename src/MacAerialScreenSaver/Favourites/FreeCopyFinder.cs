using System.IO;
using System.Net.Http;
using System.Text.Json;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Favourites;

/// <summary>A file at a free source that looks like the favourite song, with everything needed to show where it came from.</summary>
internal sealed record FreeCopy(string FileTitle, string Format, ResolvedVideo Info, int Score, string SourceName);

/// <summary>A place that offers freely licensed songs. Only sources whose licence is reported per file belong here.</summary>
internal interface IFreeCopySource
{
    string Name { get; }

    Task<IReadOnlyList<FreeCopy>> SearchAsync(TrackQuery asked, CancellationToken cancellationToken);
}

/// <summary>
/// Wikimedia Commons through its public API: audio and video files whose licence is public domain, CC0, CC BY or CC BY-SA (<see cref="LicensePolicy"/>).
/// A file counts only when its title and artist match the favourite as strictly as the lyrics matcher requires.
/// Most popular songs are copyrighted and will simply not be found here; that is expected, and the favourite stays saved.
/// </summary>
internal sealed class CommonsFreeCopySource : IFreeCopySource
{
    private const string Api = "https://commons.wikimedia.org/w/api.php";
    private readonly HttpClient _http;

    public CommonsFreeCopySource(HttpClient http) => _http = http;

    public string Name => "Wikimedia Commons";

    public async Task<IReadOnlyList<FreeCopy>> SearchAsync(TrackQuery asked, CancellationToken cancellationToken)
    {
        string title = TrackNames.CleanTitle(asked.Title);
        if (title.Length == 0) return Array.Empty<FreeCopy>();
        var titles = new List<string>();
        foreach (string kind in new[] { "audio", "video" })
        {
            string json = await GetAsync(SearchUrl(title, asked.Artist, kind), cancellationToken).ConfigureAwait(false);
            foreach (string t in ParseSearch(json)) if (!titles.Contains(t)) titles.Add(t);
        }

        if (titles.Count == 0) return Array.Empty<FreeCopy>();
        string infoJson = await GetAsync(CommonsSource.BuildUrl(titles), cancellationToken).ConfigureAwait(false);
        return Rank(asked, CommonsSource.ParseResponse(infoJson), Name);
    }

    internal static string SearchUrl(string title, string artist, string kind)
    {
        string query = $"\"{title}\" {artist} filetype:{kind}".Trim();
        return Api + "?action=query&format=json&formatversion=2&list=search&srnamespace=6&srlimit=10&srsearch=" + Uri.EscapeDataString(query);
    }

    internal static IReadOnlyList<string> ParseSearch(string json)
    {
        var result = new List<string>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("query", out JsonElement q) && q.TryGetProperty("search", out JsonElement hits) && hits.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement h in hits.EnumerateArray())
                {
                    if (h.TryGetProperty("title", out JsonElement t) && t.GetString() is { Length: > 0 } s) result.Add(s);
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable answer is the same as no result.
        }

        return result;
    }

    /// <summary>Keeps only files with an allowed licence, an audio or video type and a title/artist that match, best first.</summary>
    internal static IReadOnlyList<FreeCopy> Rank(TrackQuery asked, IReadOnlyDictionary<string, ResolvedVideo> files, string sourceName)
    {
        var found = new List<FreeCopy>();
        foreach ((string fileTitle, ResolvedVideo info) in files)
        {
            if (!LicensePolicy.IsAllowed(info.LicenseName)) continue;
            string format = FormatPicker.FormatOf(info.Mime, info.DownloadUrl);
            if (format.Length == 0) continue;
            int score = BestScore(asked, fileTitle, info);
            if (score < MatchScorer.AcceptScore) continue;
            found.Add(new FreeCopy(fileTitle, format, info, score, sourceName));
        }

        return found.OrderByDescending(f => f.Score).ToList();
    }

    /// <summary>File names look like "File:Artist - Title.ogg" or just "File:Title.ogg"; the page's own author field can name the artist.</summary>
    internal static int BestScore(TrackQuery asked, string fileTitle, ResolvedVideo info)
    {
        string name = fileTitle.StartsWith("File:", StringComparison.OrdinalIgnoreCase) ? fileTitle[5..] : fileTitle;
        int dot = name.LastIndexOf('.');
        if (dot > 0) name = name[..dot];
        name = name.Replace('_', ' ').Trim();

        var tries = new List<(string Title, string Artist)>();
        int dash = name.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            tries.Add((name[(dash + 3)..].Trim(), name[..dash].Trim())); // Artist - Title
            tries.Add((name[..dash].Trim(), name[(dash + 3)..].Trim())); // Title - Artist
        }

        tries.Add((name, info.Author));
        int best = 0;
        foreach ((string t, string a) in tries)
        {
            MatchScore m = MatchScorer.Score(asked, t, a, "", info.DurationSeconds);
            if (m.Accepted) best = Math.Max(best, m.Score);
        }

        return best;
    }

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        using HttpResponseMessage response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>Chooses which of the free copies to download from the format the user picked in the app.</summary>
internal static class FormatPicker
{
    /// <summary>When the format does not matter, audio comes before video and open audio formats before the rest.</summary>
    private static readonly string[] AnyOrder = { "ogg", "opus", "flac", "mp3", "wav", "webm", "mp4" };

    private static int OrderOf(string format)
    {
        int i = Array.IndexOf(AnyOrder, format);
        return i < 0 ? 99 : i;
    }

    public static string FormatOf(string? mime, string? url)
    {
        string m = (mime ?? "").Trim().ToLowerInvariant();
        string fromMime = m switch
        {
            "audio/ogg" or "application/ogg" => "ogg",
            "audio/opus" => "opus",
            "audio/mpeg" or "audio/mp3" => "mp3",
            "audio/flac" or "audio/x-flac" => "flac",
            "audio/wav" or "audio/x-wav" or "audio/wave" => "wav",
            "video/webm" => "webm",
            "video/mp4" => "mp4",
            _ => "",
        };
        if (fromMime.Length > 0) return fromMime;
        string ext = Path.GetExtension((url ?? "").Split('?')[0]).TrimStart('.').ToLowerInvariant();
        return ext is "ogg" or "oga" ? "ogg" : ext is "opus" or "mp3" or "flac" or "wav" or "webm" or "mp4" ? ext : "";
    }

    /// <summary>Returns the copy to download, or null with a sentence saying why not (for the Favourites list).</summary>
    public static (FreeCopy? Pick, string Note) Choose(IReadOnlyList<FreeCopy> copies, FavouriteSettings settings)
    {
        if (copies.Count == 0) return (null, "No free copy of this song was found.");
        string wanted = settings.Format;
        if (wanted != "any")
        {
            FreeCopy? exact = copies.Where(c => c.Format == wanted).OrderByDescending(c => c.Score).FirstOrDefault();
            if (exact is not null) return (exact, "");
            string offered = string.Join(", ", copies.Select(c => c.Format).Distinct());
            if (!settings.FallbackToAnyFormat) return (null, $"A free copy exists only as {offered}, not {wanted}. Change the format or allow other formats.");
        }

        FreeCopy best = copies.OrderByDescending(c => c.Score).ThenBy(c => OrderOf(c.Format)).First();
        return (best, wanted != "any" ? $"No {wanted} copy exists; took {best.Format}." : "");
    }
}
