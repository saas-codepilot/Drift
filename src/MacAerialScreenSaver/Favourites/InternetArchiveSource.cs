using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Favourites;

/// <summary>
/// A second free source: audio on the Internet Archive that carries a Creative Commons or public-domain licence. Items without a licence address are skipped
/// (an unknown licence is never assumed to be free), and the title and artist must match strictly, like the Commons source.
/// </summary>
internal sealed class InternetArchiveFreeCopySource : IFreeCopySource
{
    private const string Host = "https://archive.org";
    private const int MaxItems = 3;
    private readonly HttpClient _http;

    public InternetArchiveFreeCopySource(HttpClient http) => _http = http;

    public string Name => "Internet Archive";

    public async Task<IReadOnlyList<FreeCopy>> SearchAsync(TrackQuery asked, CancellationToken cancellationToken)
    {
        string title = TrackNames.CleanTitle(asked.Title);
        if (title.Length == 0) return Array.Empty<FreeCopy>();
        string json = await GetAsync(SearchUrl(title, asked.Artist), cancellationToken).ConfigureAwait(false);
        var good = new List<(IaItem Item, int Score, string License)>();
        foreach (IaItem item in ParseSearch(json))
        {
            string license = LicenseName(item.LicenseUrl);
            if (!LicensePolicy.IsAllowed(license)) continue;
            MatchScore m = MatchScorer.Score(asked, item.Title, item.Creator, "", 0);
            if (m.Accepted) good.Add((item, m.Score, license));
        }

        var found = new List<FreeCopy>();
        foreach (var (item, score, license) in good.OrderByDescending(g => g.Score).Take(MaxItems))
        {
            string meta = await GetAsync($"{Host}/metadata/{Uri.EscapeDataString(item.Id)}", cancellationToken).ConfigureAwait(false);
            found.AddRange(ParseFiles(item, score, license, meta, Name));
        }

        return found.OrderByDescending(f => f.Score).ToList();
    }

    internal sealed record IaItem(string Id, string Title, string Creator, string LicenseUrl);

    internal static string SearchUrl(string title, string artist)
    {
        string query = $"title:(\"{title.Replace("\"", "")}\") AND mediatype:audio";
        return Host + "/advancedsearch.php?q=" + Uri.EscapeDataString(query)
               + "&fl%5B%5D=identifier&fl%5B%5D=title&fl%5B%5D=creator&fl%5B%5D=licenseurl&rows=10&output=json";
    }

    internal static IReadOnlyList<IaItem> ParseSearch(string json)
    {
        var result = new List<IaItem>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out JsonElement r) || !r.TryGetProperty("docs", out JsonElement docs) || docs.ValueKind != JsonValueKind.Array) return result;
            foreach (JsonElement d in docs.EnumerateArray())
            {
                string id = Text(d, "identifier");
                if (id.Length == 0) continue;
                result.Add(new IaItem(id, Text(d, "title"), Text(d, "creator"), Text(d, "licenseurl")));
            }
        }
        catch (JsonException)
        {
            // An unreadable answer is the same as no result.
        }

        return result;
    }

    /// <summary>The audio files of one item. Only original and derivative audio; the metadata files and the 30-second samples are ignored.</summary>
    internal static IReadOnlyList<FreeCopy> ParseFiles(IaItem item, int score, string license, string metadataJson, string sourceName)
    {
        var result = new List<FreeCopy>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(metadataJson);
            if (!doc.RootElement.TryGetProperty("files", out JsonElement files) || files.ValueKind != JsonValueKind.Array) return result;
            foreach (JsonElement f in files.EnumerateArray())
            {
                string name = Text(f, "name");
                if (name.Length == 0 || name.Contains("_sample", StringComparison.OrdinalIgnoreCase) || name.Contains("..")) continue;
                string format = FormatPicker.FormatOf("", name);
                if (format.Length is 0 || format is "webm" or "mp4") continue;
                long.TryParse(Text(f, "size"), out long size);
                double.TryParse(Text(f, "length"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double seconds);
                string url = $"{Host}/download/{Uri.EscapeDataString(item.Id)}/" + string.Join("/", name.Split('/').Select(Uri.EscapeDataString));
                var info = new ResolvedVideo(url, size, 0, 0, seconds, license, LicenseAddress(item.LicenseUrl), item.Creator, $"{Host}/details/{Uri.EscapeDataString(item.Id)}", Text(f, "sha1"), "");
                result.Add(new FreeCopy("File:" + name, format, info, score, sourceName));
            }
        }
        catch (JsonException)
        {
            // No files is the same as nothing found.
        }

        return result;
    }

    /// <summary>"http://creativecommons.org/licenses/by-sa/4.0/" becomes "CC BY-SA 4.0"; anything unrecognised is "" (not free).</summary>
    internal static string LicenseName(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        Match zero = Regex.Match(url, @"creativecommons\.org/publicdomain/zero/(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        if (zero.Success) return "CC0 " + zero.Groups[1].Value;
        if (Regex.IsMatch(url, @"creativecommons\.org/publicdomain/mark/", RegexOptions.IgnoreCase)) return "Public domain";
        Match cc = Regex.Match(url, @"creativecommons\.org/licenses/([a-z\-]+)/(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        return cc.Success ? "CC " + cc.Groups[1].Value.ToUpperInvariant() + " " + cc.Groups[2].Value : "";
    }

    private static string LicenseAddress(string url) => url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url.Replace("http://", "https://") : "";

    private static string Text(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out JsonElement v)) return "";
        if (v.ValueKind == JsonValueKind.String) return v.GetString() ?? "";
        if (v.ValueKind == JsonValueKind.Number) return v.GetRawText();
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 && v[0].ValueKind == JsonValueKind.String) return v[0].GetString() ?? "";
        return "";
    }

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        using HttpResponseMessage response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }
}
