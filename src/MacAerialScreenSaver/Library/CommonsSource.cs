using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// Wikimedia Commons through its public MediaWiki API. The API reports the real download address, size,
/// resolution, length, checksum and licence of each file, so nothing here is hard coded or guessed.
/// Wikimedia asks API clients to send a descriptive User-Agent; see <see cref="UserAgent"/>.
/// </summary>
internal sealed class CommonsSource : IVideoSource, ISourceStatus
{
    public const string UserAgent =
        "MacAerialScreenSaver/0.5 (personal-use Windows screen saver; https://github.com/saas-codepilot/MacAerialScreenSaver)";

    private const string ApiBase = "https://commons.wikimedia.org/w/api.php";
    private static readonly string[] KnownExtensions = { ".webm", ".mp4", ".ogv", ".ogg", ".mov", ".mkv", ".m4v" };
    private static readonly string[] GuessedExtensions = { ".webm", ".mp4", ".ogv" };

    private readonly HttpClient _http;

    private readonly ResolvedSnapshot? _snapshot;
    private DateTime _apiDownUntil = DateTime.MinValue;

    public CommonsSource(HttpClient http, ResolvedSnapshot? snapshot = null)
    {
        _http = http;
        _snapshot = snapshot;
    }

    public string? StatusNote { get; private set; }

    public string Kind => "commons";

    public async Task<ResolvedVideo> ResolveAsync(CatalogItem item, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, ResolvedVideo> found = await ResolveManyAsync(new[] { item }, cancellationToken).ConfigureAwait(false);
        if (!found.TryGetValue(item.Id, out ResolvedVideo? video))
        {
            throw new LibraryException(LibraryErrorKind.NotFound,
                "This video is no longer available at the source (the file was renamed or removed).");
        }

        return video;
    }

    public async Task<IReadOnlyDictionary<string, ResolvedVideo>> ResolveManyAsync(IReadOnlyList<CatalogItem> items, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, ResolvedVideo>(StringComparer.OrdinalIgnoreCase);
        StatusNote = null;

        // If the API host was unreachable a moment ago, do not wait for it again on every item.
        if (_snapshot is not null && DateTime.UtcNow < _apiDownUntil)
        {
            return FromSnapshot(items, "commons.wikimedia.org was unreachable a moment ago");
        }

        // The API takes up to 50 titles per request.
        foreach (CatalogItem[] chunk in Chunk(items, 12))
        {
            var titles = chunk.SelectMany(i => CandidateTitles(i.SourceKey)).Distinct().ToList();
            string url = BuildUrl(titles);
            string json;
            try
            {
                json = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            }
            catch (LibraryException ex) when (_snapshot is not null && ex.Kind is LibraryErrorKind.Network or LibraryErrorKind.Http)
            {
                _apiDownUntil = DateTime.UtcNow.AddSeconds(90);
                AppLog.Info("The Commons API could not be used (" + ex.Message + ") - using the built-in catalogue snapshot instead.");
                return FromSnapshot(items, ex.Message);
            }

            Dictionary<string, ResolvedVideo> byTitle = ParseResponse(json);
            foreach (CatalogItem item in chunk)
            {
                foreach (string candidate in CandidateTitles(item.SourceKey))
                {
                    if (byTitle.TryGetValue(candidate, out ResolvedVideo? video))
                    {
                        result[item.Id] = video;
                        break;
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Answers from the snapshot made by CI. The caller is told why, so the UI can say so.</summary>
    private IReadOnlyDictionary<string, ResolvedVideo> FromSnapshot(IReadOnlyList<CatalogItem> items, string reason)
    {
        var result = new Dictionary<string, ResolvedVideo>(StringComparer.OrdinalIgnoreCase);
        foreach (CatalogItem item in items)
        {
            if (_snapshot!.Items.TryGetValue(item.Id, out ResolvedVideo? v))
            {
                result[item.Id] = v;
            }
        }

        StatusNote = $"Could not reach the Wikimedia API ({reason}). Showing the information saved in this program (checked {_snapshot!.GeneratedUtc}); " +
                     "downloads go straight to upload.wikimedia.org and are checked against the saved size and checksum.";
        return result;
    }

    /// <summary>"File:Night view of Chicago.webm" stays as it is; a key without an extension tries .webm, .mp4 and .ogv.</summary>
    internal static IEnumerable<string> CandidateTitles(string sourceKey)
    {
        string key = NormalizeTitle(sourceKey);
        string ext = System.IO.Path.GetExtension(key);
        if (KnownExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            yield return key;
        }
        else
        {
            foreach (string e in GuessedExtensions)
            {
                yield return key + e;
            }
        }
    }

    /// <summary>MediaWiki treats "_" and " " alike and capitalises the first letter after the "File:" prefix.</summary>
    internal static string NormalizeTitle(string title)
    {
        string t = title.Trim().Replace('_', ' ');
        if (!t.StartsWith("File:", StringComparison.OrdinalIgnoreCase))
        {
            t = "File:" + t;
        }

        string name = t.Substring(5).Trim();
        if (name.Length > 0)
        {
            name = char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        return "File:" + name;
    }

    internal static string BuildUrl(IEnumerable<string> titles)
    {
        string joined = string.Join("|", titles);
        return ApiBase
               + "?action=query&format=json&formatversion=2&prop=imageinfo"
               + "&iiprop=" + Uri.EscapeDataString("url|size|mime|sha1|extmetadata")
               + "&iiextmetadatafilter=" + Uri.EscapeDataString("LicenseShortName|LicenseUrl|Artist|ObjectName")
               + "&titles=" + Uri.EscapeDataString(joined);
    }

    private async Task<string> GetJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using HttpResponseMessage response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                AppLog.Info($"Commons API answered {(int)response.StatusCode} {response.ReasonPhrase} for a request of {url.Length} characters.");
                throw new LibraryException(LibraryErrorKind.Http, NetworkErrorText.DescribeStatus(response.StatusCode, "commons.wikimedia.org"));
            }

            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            AppLog.Error("Commons API request failed:" + Environment.NewLine + NetworkErrorText.Technical(ex), ex);
            throw new LibraryException(LibraryErrorKind.Network, NetworkErrorText.Describe(ex, "commons.wikimedia.org"), ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            AppLog.Error("Commons API request timed out", ex);
            throw new LibraryException(LibraryErrorKind.Network, "commons.wikimedia.org did not answer within 60 seconds. The site may be blocked or the connection is very slow. Press 'Test connection' for details.", ex);
        }
    }

    /// <summary>Reads an API answer into a map from normalised title to resolved video. Missing pages are left out.</summary>
    internal static Dictionary<string, ResolvedVideo> ParseResponse(string json)
    {
        var result = new Dictionary<string, ResolvedVideo>(StringComparer.OrdinalIgnoreCase);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new LibraryException(LibraryErrorKind.Http, "Wikimedia Commons sent an answer that could not be read.", ex);
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("query", out JsonElement query)
                || !query.TryGetProperty("pages", out JsonElement pages)
                || pages.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (JsonElement page in pages.EnumerateArray())
            {
                if (page.TryGetProperty("missing", out _) || !page.TryGetProperty("title", out JsonElement titleEl)
                    || !page.TryGetProperty("imageinfo", out JsonElement infos) || infos.GetArrayLength() == 0)
                {
                    continue;
                }

                JsonElement info = infos[0];
                string url = Str(info, "url");
                if (url.Length == 0)
                {
                    continue;
                }

                string license = "", licenseUrl = "", artist = "";
                if (info.TryGetProperty("extmetadata", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object)
                {
                    license = MetaValue(meta, "LicenseShortName");
                    licenseUrl = MetaValue(meta, "LicenseUrl");
                    artist = StripHtml(MetaValue(meta, "Artist"));
                }

                string title = NormalizeTitle(titleEl.GetString() ?? "");
                result[title] = new ResolvedVideo(
                    url,
                    Long(info, "size"),
                    (int)Long(info, "width"),
                    (int)Long(info, "height"),
                    Double(info, "duration"),
                    license,
                    licenseUrl,
                    artist,
                    Str(info, "descriptionurl"),
                    Str(info, "sha1"),
                    Str(info, "mime"));
            }
        }

        return result;
    }

    private static string MetaValue(JsonElement meta, string name) =>
        meta.TryGetProperty(name, out JsonElement e) && e.TryGetProperty("value", out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long l) ? l : 0;

    private static double Double(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    /// <summary>Author names come as HTML such as '&lt;a href="..."&gt;Jane&lt;/a&gt;'. Keep the text only.</summary>
    internal static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return "";
        }

        string text = Regex.Replace(html, "<[^>]*>", "");
        text = WebUtility.HtmlDecode(text);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    private static IEnumerable<T[]> Chunk<T>(IReadOnlyList<T> source, int size)
    {
        for (int i = 0; i < source.Count; i += size)
        {
            yield return source.Skip(i).Take(size).ToArray();
        }
    }
}
