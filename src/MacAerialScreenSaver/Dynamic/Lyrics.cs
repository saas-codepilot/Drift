using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>One timed line of a synchronised lyric.</summary>
internal sealed record LyricLine(TimeSpan Time, string Text);

/// <summary>Reads the common ".lrc" timestamp format ("[01:23.45] words") that timestamped lyric sources use.</summary>
internal static class LrcParser
{
    private static readonly Regex Stamp = new(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly Regex Offset = new(@"^\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static IReadOnlyList<LyricLine> Parse(string? lrc)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(lrc)) return lines;
        double offsetMs = 0;
        foreach (string raw in lrc.Replace("\r", "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            MatchCollection stamps = Stamp.Matches(line);
            if (stamps.Count == 0)
            {
                Match off = Offset.Match(line);
                if (off.Success && double.TryParse(off.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out double o)) offsetMs = o;
                continue; // tags such as [ar:...] and [ti:...] carry no lyric
            }

            string text = Stamp.Replace(line, "").Trim();
            foreach (Match m in stamps)
            {
                int minutes = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int seconds = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                double fraction = 0;
                if (m.Groups[3].Success)
                {
                    string f = m.Groups[3].Value;
                    fraction = int.Parse(f, CultureInfo.InvariantCulture) / Math.Pow(10, f.Length);
                }

                lines.Add(new LyricLine(TimeSpan.FromSeconds(minutes * 60 + seconds + fraction), text));
            }
        }

        // A positive [offset] makes the words appear sooner.
        List<LyricLine> sorted = lines
            .Select(l => new LyricLine(TimeSpan.FromMilliseconds(Math.Max(0, l.Time.TotalMilliseconds - offsetMs)), l.Text))
            .OrderBy(l => l.Time)
            .ToList();
        return sorted;
    }

    /// <summary>Index of the line being sung at <paramref name="position"/>, or -1 before the first line.</summary>
    public static int IndexAt(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        int index = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Time <= position) index = i;
            else break;
        }

        return index;
    }
}

/// <summary>What is being asked for: the track as the media app reports it.</summary>
internal sealed record TrackQuery(string Title, string Artist, string Album, double DurationSeconds);

/// <summary>
/// Compares track and artist names the way a careful person would: ignoring case, accents, punctuation, "(feat. x)", "(Official Video)" and similar.
/// Lyrics are only ever shown for a result whose title AND artist match; nothing is shown on a title match alone.
/// </summary>
internal static class TrackNames
{
    private static readonly Regex Brackets = new(@"[\(\[\{][^\)\]\}]*[\)\]\}]", RegexOptions.Compiled);
    private static readonly Regex Featuring = new(@"\b(feat|ft|featuring)\b\.?\s.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Remaster = new(@"\s[-–—]\s(\d{4}\s)?(remaster(ed)?|mono|stereo|deluxe|single version|radio edit)\b.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NoiseTail = new(@"\s*[-–—|]?\s*\b(official\s+(music\s+)?(video|audio|lyric\s+video|visuali[sz]er)|lyric\s+video|lyrics?|visuali[sz]er|hd|4k)\b\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ArtistNoise = new(@"(\s[-–—]\s*topic$|vevo$|\bofficial$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly char[] ArtistSeparators = { ',', '&', ';', '/', '+' };

    private static string Fold(string s)
    {
        string d = (s ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (char c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        }

        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    private static string Letters(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>A comparison key for a title: "Song (feat. X) - Remastered 2011" and "song" give the same key.</summary>
    public static string TitleKey(string? title)
    {
        string t = Fold(title ?? "").Replace("&", " and ");
        t = Brackets.Replace(t, " ");
        t = Remaster.Replace(t, "");
        t = Featuring.Replace(t, "");
        t = NoiseTail.Replace(t, "");
        return Letters(t);
    }

    /// <summary>A comparison key for an artist name ("Artist - Topic" and "ArtistVEVO" become "artist").</summary>
    public static string ArtistKey(string? artist)
    {
        string a = Fold(artist ?? "").Replace("&", " and ");
        a = ArtistNoise.Replace(a, "");
        return Letters(a);
    }

    private static IEnumerable<string> ArtistNames(string? artist)
    {
        string a = Featuring.Replace(Fold(artist ?? ""), "");
        foreach (string part in a.Split(ArtistSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            string key = ArtistKey(part);
            if (key.Length > 0) yield return key;
        }

        string whole = ArtistKey(a);
        if (whole.Length > 0) yield return whole;
    }

    /// <summary>True when two artist fields name at least one artist in common.</summary>
    public static bool ArtistsMatch(string? a, string? b)
    {
        string[] left = ArtistNames(a).Distinct().ToArray();
        string[] right = ArtistNames(b).Distinct().ToArray();
        foreach (string x in left)
        {
            foreach (string y in right)
            {
                if (x == y) return true;
                string shorter = x.Length <= y.Length ? x : y;
                string longer = x.Length <= y.Length ? y : x;
                if (shorter.Length >= 4 && (longer.StartsWith(shorter + " ", StringComparison.Ordinal) || longer.EndsWith(" " + shorter, StringComparison.Ordinal))) return true;
            }
        }

        return false;
    }

    /// <summary>The identity used to decide "is this still the same track": the cleaned title, artist and album.</summary>
    public static string TrackKey(string? title, string? artist, string? album) => TitleKey(title) + "|" + ArtistKey(artist) + "|" + TitleKey(album);

    /// <summary>
    /// The title/artist pairs worth asking a lyrics source about. The first is exactly what the app reports. Browsers usually report a video title
    /// like "Artist - Song (Official Video)" with the channel as the artist, so that title is also tried split at the dash, in both orders.
    /// Every result still has to match the pair it was asked for.
    /// </summary>
    public static IReadOnlyList<TrackQuery> Candidates(TrackQuery q)
    {
        var list = new List<TrackQuery>();
        string title = (q.Title ?? "").Trim();
        string artist = (q.Artist ?? "").Trim();
        if (title.Length == 0) return list;
        if (artist.Length > 0) list.Add(q with { Title = title, Artist = artist });

        Match dash = Regex.Match(title, @"\s[-–—]\s");
        if (dash.Success)
        {
            string left = title[..dash.Index].Trim();
            string right = title[(dash.Index + dash.Length)..].Trim();
            string cleanedRight = NoiseTail.Replace(Brackets.Replace(right, " "), "").Trim();
            string cleanedLeft = NoiseTail.Replace(Brackets.Replace(left, " "), "").Trim();
            if (left.Length > 0 && cleanedRight.Length > 0) AddUnique(list, q with { Title = cleanedRight, Artist = left, Album = "" });
            if (right.Length > 0 && cleanedLeft.Length > 0) AddUnique(list, q with { Title = cleanedLeft, Artist = cleanedRight, Album = "" });
        }

        return list.Take(3).ToList();
    }

    private static void AddUnique(List<TrackQuery> list, TrackQuery q)
    {
        if (q.Artist.Length == 0 || q.Title.Length == 0) return;
        if (list.Any(x => TitleKey(x.Title) == TitleKey(q.Title) && ArtistKey(x.Artist) == ArtistKey(q.Artist))) return;
        list.Add(q);
    }
}

internal enum LyricsStatus { Idle, Loading, Found, NotFound, Instrumental, Error, Disabled }

/// <summary>What the Island may show for one track. <see cref="Key"/> says which track it belongs to; it is never shown for another one.</summary>
internal sealed record LyricsState(LyricsStatus Status, string Key, IReadOnlyList<LyricLine> Synced, string Plain, string Message)
{
    public static readonly LyricsState None = new(LyricsStatus.Idle, "", Array.Empty<LyricLine>(), "", "");
    public bool HasSynced => Synced.Count > 0;
    public bool HasText => HasSynced || Plain.Length > 0;

    public static LyricsState Of(LyricsStatus status, string key, string message = "") => new(status, key, Array.Empty<LyricLine>(), "", message);
}

/// <summary>The outcome of asking one source. <see cref="SyncTrusted"/> is true only when the recording's length matches the playing track's, so the timestamps can be followed.</summary>
internal sealed record LyricsLookup(LyricsStatus Status, string Plain, IReadOnlyList<LyricLine> Synced, bool SyncTrusted, string Message, TimeSpan RetryAfter)
{
    public static LyricsLookup NotFound(string message = "") => new(LyricsStatus.NotFound, "", Array.Empty<LyricLine>(), false, message, TimeSpan.Zero);
    public static LyricsLookup Error(string message, TimeSpan retryAfter) => new(LyricsStatus.Error, "", Array.Empty<LyricLine>(), false, message, retryAfter);
    public static LyricsLookup Instrumental() => new(LyricsStatus.Instrumental, "", Array.Empty<LyricLine>(), false, "", TimeSpan.Zero);
}

internal interface ILyricsProvider
{
    string Name { get; }

    Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel);
}

/// <summary>
/// LRCLIB (lrclib.net): a free, open lyrics database with a public API. It needs no key; its documentation asks every client to identify itself
/// with a User-Agent and to honour Retry-After, which this does. It offers timestamped ("synced") and plain lyrics.
/// Lyrics are held in memory only for the tracks being played; nothing is written to disk.
/// </summary>
internal sealed class LrclibProvider : ILyricsProvider
{
    public const string BaseUrl = "https://lrclib.net";

    private readonly HttpClient _http;

    public LrclibProvider(HttpClient http) => _http = http;

    public string Name => "LRCLIB";

    public static string UserAgent =>
        "AeroScape/" + (typeof(LrclibProvider).Assembly.GetName().Version?.ToString(3) ?? "1.0.0") + " (https://github.com/saas-codepilot/MacAerialScreenSaver)";

    public static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    private sealed record Record(string Title, string Artist, double Duration, bool Instrumental, string Plain, string Synced);

    public async Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel)
    {
        try
        {
            IReadOnlyList<TrackQuery> candidates = TrackNames.Candidates(query);
            if (candidates.Count == 0) return LyricsLookup.NotFound("Needs both a title and an artist");
            bool sawInstrumental = false;
            foreach (TrackQuery cand in candidates)
            {
                if (query.DurationSeconds > 0)
                {
                    string url = BaseUrl + "/api/get?track_name=" + Uri.EscapeDataString(cand.Title) + "&artist_name=" + Uri.EscapeDataString(cand.Artist)
                        + (cand.Album.Length > 0 ? "&album_name=" + Uri.EscapeDataString(cand.Album) : "")
                        + "&duration=" + Math.Clamp((int)Math.Round(query.DurationSeconds), 1, 3600).ToString(CultureInfo.InvariantCulture);
                    (HttpStatusCode code, string body, TimeSpan retry) = await GetAsync(url, cancel).ConfigureAwait(false);
                    if (code == HttpStatusCode.OK)
                    {
                        Record? r = ParseRecord(body);
                        if (r is not null && Matches(r, cand))
                        {
                            LyricsLookup? one = Build(r, query);
                            if (one is not null) return one;
                            sawInstrumental |= r.Instrumental;
                        }
                    }
                    else if (code != HttpStatusCode.NotFound)
                    {
                        return FailureFor(code, retry);
                    }
                }

                string search = BaseUrl + "/api/search?track_name=" + Uri.EscapeDataString(cand.Title) + "&artist_name=" + Uri.EscapeDataString(cand.Artist);
                (HttpStatusCode scode, string sbody, TimeSpan sretry) = await GetAsync(search, cancel).ConfigureAwait(false);
                if (scode == HttpStatusCode.OK)
                {
                    LyricsLookup? best = PickBest(ParseList(sbody), cand, query, out bool instrumental);
                    if (best is not null) return best;
                    sawInstrumental |= instrumental;
                }
                else if (scode != HttpStatusCode.NotFound)
                {
                    return FailureFor(scode, sretry);
                }
            }

            return sawInstrumental ? LyricsLookup.Instrumental() : LyricsLookup.NotFound();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            return LyricsLookup.Error("Lyrics service not reachable", TimeSpan.FromSeconds(60));
        }
    }

    private static LyricsLookup FailureFor(HttpStatusCode code, TimeSpan retry) =>
        code == (HttpStatusCode)429
            ? LyricsLookup.Error("Lyrics service is busy", retry > TimeSpan.Zero ? retry : TimeSpan.FromSeconds(60))
            : LyricsLookup.Error("Lyrics service not available", TimeSpan.FromSeconds(60));

    private async Task<(HttpStatusCode Code, string Body, TimeSpan RetryAfter)> GetAsync(string url, CancellationToken cancel)
    {
        using HttpResponseMessage response = await _http.GetAsync(url, cancel).ConfigureAwait(false);
        TimeSpan retry = TimeSpan.Zero;
        if (response.Headers.RetryAfter?.Delta is { } delta) retry = delta;
        string body = response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false) : "";
        return (response.StatusCode, body, retry);
    }

    private static Record? ParseRecord(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return ToRecord(doc.RootElement);
    }

    private static List<Record> ParseList(string json)
    {
        var list = new List<Record>();
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement e in doc.RootElement.EnumerateArray())
        {
            Record? r = ToRecord(e);
            if (r is not null) list.Add(r);
        }

        return list;
    }

    private static Record? ToRecord(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        string Str(string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        double duration = e.TryGetProperty("duration", out JsonElement d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
        bool instrumental = e.TryGetProperty("instrumental", out JsonElement i) && i.ValueKind == JsonValueKind.True;
        return new Record(Str("trackName"), Str("artistName"), duration, instrumental, Str("plainLyrics"), Str("syncedLyrics"));
    }

    private static bool Matches(Record r, TrackQuery asked)
    {
        string wanted = TrackNames.TitleKey(asked.Title);
        return wanted.Length > 0 && wanted == TrackNames.TitleKey(r.Title) && TrackNames.ArtistsMatch(r.Artist, asked.Artist);
    }

    private static LyricsLookup? Build(Record r, TrackQuery playing)
    {
        IReadOnlyList<LyricLine> synced = LrcParser.Parse(r.Synced);
        string plain = r.Plain.Trim();
        if (synced.Count == 0 && plain.Length == 0) return null;
        if (plain.Length == 0) plain = string.Join("\n", synced.Select(l => l.Text));
        // The timestamps only fit a recording of the same length; otherwise the plain text is shown and nothing is followed.
        bool trusted = synced.Count > 0 && playing.DurationSeconds > 0 && r.Duration > 0 && Math.Abs(r.Duration - playing.DurationSeconds) <= 3;
        return new LyricsLookup(LyricsStatus.Found, plain, trusted ? synced : Array.Empty<LyricLine>(), trusted, "", TimeSpan.Zero);
    }

    private static LyricsLookup? PickBest(List<Record> records, TrackQuery asked, TrackQuery playing, out bool instrumental)
    {
        instrumental = false;
        var usable = new List<(Record R, double Gap)>();
        foreach (Record r in records.Where(x => Matches(x, asked)))
        {
            if (r.Instrumental) { instrumental = true; continue; }
            if (r.Plain.Trim().Length == 0 && LrcParser.Parse(r.Synced).Count == 0) continue;
            double gap = playing.DurationSeconds > 0 && r.Duration > 0 ? Math.Abs(r.Duration - playing.DurationSeconds) : 9999;
            usable.Add((r, gap));
        }

        if (usable.Count == 0) return null;
        // Closest length first (the same recording), then one that has timestamps.
        (Record best, _) = usable.OrderBy(x => x.Gap).ThenByDescending(x => x.R.Synced.Length > 0).First();
        return Build(best, playing);
    }
}

/// <summary>
/// Finds lyrics for the track being played and keeps the answer per track. It looks up only when asked (the expanded Island shows them),
/// never twice for the same track, and throws away an answer that arrives after the track has changed.
/// </summary>
internal sealed class LyricsService
{
    private readonly ILyricsProvider _provider;
    private readonly object _lock = new();
    private readonly Dictionary<string, LyricsState> _cache = new();
    private readonly Queue<string> _order = new();
    private LyricsState _state = LyricsState.None;
    private string _key = "";
    private CancellationTokenSource? _cts;
    private DateTime _retryAtUtc;

    private const int CacheSize = 40;

    public LyricsService(ILyricsProvider provider) => _provider = provider;

    public static LyricsService Shared { get; } = new(new LrclibProvider(LrclibProvider.CreateClient()));

    /// <summary>Raised on a background thread when an answer arrives.</summary>
    public event Action? Changed;

    public static string KeyFor(MediaSessionInfo? s) => s is null ? "" : TrackNames.TrackKey(s.Title, s.Artist, s.Album);

    public static TrackQuery QueryFor(MediaSessionInfo s) => new(s.Title, s.Artist, s.Album, s.Duration.TotalSeconds);

    /// <summary>The state for this session's track. Starts a lookup the first time a track is seen. Never blocks.</summary>
    public LyricsState Request(MediaSessionInfo? s, bool enabled, DateTime utcNow)
    {
        if (!enabled) return LyricsState.Of(LyricsStatus.Disabled, "");
        if (s is null || s.Title.Trim().Length == 0) return LyricsState.None;
        string key = KeyFor(s);
        lock (_lock)
        {
            if (key != _key)
            {
                _cts?.Cancel();
                _key = key;
                if (_cache.TryGetValue(key, out LyricsState? cached)) _state = cached;
                else if (TrackNames.Candidates(QueryFor(s)).Count == 0) _state = LyricsState.Of(LyricsStatus.NotFound, key, "Needs both a title and an artist");
                else Start(key, s);
            }
            else if (_state.Status == LyricsStatus.Error && utcNow >= _retryAtUtc)
            {
                Start(key, s);
            }

            return _state;
        }
    }

    private void Start(string key, MediaSessionInfo s)
    {
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        _state = LyricsState.Of(LyricsStatus.Loading, key);
        TrackQuery query = QueryFor(s);
        _ = Task.Run(async () =>
        {
            LyricsState result;
            TimeSpan retry = TimeSpan.Zero;
            try
            {
                LyricsLookup r = await _provider.FindAsync(query, token).ConfigureAwait(false);
                retry = r.RetryAfter;
                result = new LyricsState(r.Status, key, r.Synced, r.Plain, r.Message);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                AppLog.Error("Lyrics: lookup failed", ex);
                result = LyricsState.Of(LyricsStatus.Error, key, "Lyrics lookup failed");
                retry = TimeSpan.FromSeconds(60);
            }

            lock (_lock)
            {
                if (token.IsCancellationRequested || key != _key) return; // the track changed meanwhile: this answer belongs to another track
                _state = result;
                if (result.Status == LyricsStatus.Error) _retryAtUtc = DateTime.UtcNow + (retry > TimeSpan.Zero ? retry : TimeSpan.FromSeconds(60));
                else Remember(key, result);
            }

            Changed?.Invoke();
        });
    }

    private void Remember(string key, LyricsState state)
    {
        _cache[key] = state;
        _order.Enqueue(key);
        while (_order.Count > CacheSize) _cache.Remove(_order.Dequeue());
    }

    /// <summary>Forgets everything (used when the user turns lyrics off).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _key = "";
            _state = LyricsState.None;
        }
    }
}
