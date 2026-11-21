using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// Asks the lyrics sources one after another, best first, and stops at the first confident match. A source that fails or times out does not stop
/// the others. "Not found" is reported only after every source that is switched on and set up has answered; if some could not be reached the
/// result is a retryable error instead, so a network problem is never reported as "no lyrics".
/// </summary>
internal sealed class ChainProvider : ILyricsProvider
{
    private readonly Func<IReadOnlyList<ILyricsProvider>> _providers;
    private readonly TimeSpan _perProvider;

    public ChainProvider(Func<IReadOnlyList<ILyricsProvider>> providers, TimeSpan? perProvider = null)
    {
        _providers = providers;
        _perProvider = perProvider ?? TimeSpan.FromSeconds(25);
    }

    public string Name => "Chain";

    public async Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel)
    {
        List<ILyricsProvider> active = _providers().Where(p => p.IsConfigured).ToList();
        if (active.Count == 0) return LyricsLookup.NotFound("No lyrics source is switched on");

        var possibles = new List<LyricsPossible>();
        var failures = new List<string>();
        TimeSpan retry = TimeSpan.Zero;
        int answered = 0;
        foreach (ILyricsProvider p in active)
        {
            cancel.ThrowIfCancellationRequested();
            LyricsLookup r;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(_perProvider);
                r = await p.FindAsync(query, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                failures.Add(p.Name + " took too long");
                retry = Max(retry, TimeSpan.FromSeconds(30));
                continue;
            }
            catch (Exception ex)
            {
                AppLog.Error("Lyrics: " + p.Name + " failed", ex);
                failures.Add(p.Name + " failed");
                retry = Max(retry, TimeSpan.FromSeconds(60));
                continue;
            }

            switch (r.Status)
            {
                case LyricsStatus.Found:
                    return r with { Source = r.Source.Length > 0 ? r.Source : p.Name };
                case LyricsStatus.Instrumental:
                    return r with { Source = r.Source.Length > 0 ? r.Source : p.Name };
                case LyricsStatus.Error:
                    failures.Add(r.Message.Length > 0 ? r.Message : p.Name + " is unavailable");
                    retry = Max(retry, r.RetryAfter > TimeSpan.Zero ? r.RetryAfter : TimeSpan.FromSeconds(60));
                    break;
                default:
                    answered++;
                    if (r.Possible is not null) possibles.AddRange(r.Possible);
                    break;
            }
        }

        if (failures.Count > 0)
        {
            string text = failures.Count == 1 ? failures[0] : string.Join("; ", failures);
            return LyricsLookup.Error(answered > 0 ? "Not found yet; " + text : text, retry > TimeSpan.Zero ? retry : TimeSpan.FromSeconds(60));
        }

        return LyricsLookup.NotFound("", LrclibProvider.TopPossible(possibles));
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}

/// <summary>
/// Musixmatch's official API (api.musixmatch.com). It needs the user's own API key (a free developer key exists; a key is never built into AeroScape).
/// The song is matched with matcher.track.get and scored like every other source, then its lyrics are fetched with track.lyrics.get.
/// Musixmatch returns plain text only (no timestamps through this call), shows the copyright line it sends, and its terms do not allow keeping the text,
/// so these lyrics are never written to disk. Its free plan is understood to return only part of each lyric and to forbid commercial use; I could not read
/// its terms from here, so the user must check them. Not tested against the live service (no key was available).
/// </summary>
internal sealed class MusixmatchProvider : ILyricsProvider
{
    public const string BaseUrl = "https://api.musixmatch.com/ws/1.1";

    private readonly HttpClient _http;
    private readonly Func<string?> _key;

    public MusixmatchProvider(HttpClient http, Func<string?> key)
    {
        _http = http;
        _key = key;
    }

    public string Name => "Musixmatch";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_key());

    public async Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel)
    {
        string? key = _key();
        if (string.IsNullOrWhiteSpace(key)) return LyricsLookup.NotFound("Musixmatch needs an API key");
        try
        {
            var possibles = new List<LyricsPossible>();
            foreach (TrackQuery cand in TrackNames.Candidates(query).Where(c => c.Artist.Length > 0).Take(2))
            {
                string url = BaseUrl + "/matcher.track.get?q_track=" + Uri.EscapeDataString(cand.Title) + "&q_artist=" + Uri.EscapeDataString(cand.Artist) + "&apikey=" + Uri.EscapeDataString(key);
                (int status, JsonElement? body) = await GetAsync(url, cancel).ConfigureAwait(false);
                if (status == 401 || status == 403) return LyricsLookup.Error("Musixmatch rejected the API key", TimeSpan.FromMinutes(10));
                if (status == 402 || status == 429) return LyricsLookup.Error("Musixmatch usage limit reached", TimeSpan.FromMinutes(30));
                if (status != 200 || body is null) continue;
                if (!body.Value.TryGetProperty("track", out JsonElement track) || track.ValueKind != JsonValueKind.Object) continue;

                string title = Str(track, "track_name"), artist = Str(track, "artist_name"), album = Str(track, "album_name");
                double length = track.TryGetProperty("track_length", out JsonElement l) && l.ValueKind == JsonValueKind.Number ? l.GetDouble() : 0;
                bool hasLyrics = track.TryGetProperty("has_lyrics", out JsonElement h) && h.ValueKind == JsonValueKind.Number && h.GetInt32() == 1;
                bool instrumental = track.TryGetProperty("instrumental", out JsonElement ins) && ins.ValueKind == JsonValueKind.Number && ins.GetInt32() == 1;
                long id = track.TryGetProperty("track_id", out JsonElement tid) && tid.ValueKind == JsonValueKind.Number ? tid.GetInt64() : 0;
                MatchScore m = MatchScorer.Score(cand, title, artist, album, length);
                if (!m.Accepted && !m.Possible) continue;
                if (instrumental && m.Accepted) return LyricsLookup.Instrumental();
                if (!hasLyrics || id == 0) continue;

                string lurl = BaseUrl + "/track.lyrics.get?track_id=" + id.ToString(CultureInfo.InvariantCulture) + "&apikey=" + Uri.EscapeDataString(key);
                (int lstatus, JsonElement? lbody) = await GetAsync(lurl, cancel).ConfigureAwait(false);
                if (lstatus != 200 || lbody is null) continue;
                if (!lbody.Value.TryGetProperty("lyrics", out JsonElement lyr) || lyr.ValueKind != JsonValueKind.Object) continue;
                string text = CleanBody(Str(lyr, "lyrics_body"));
                if (text.Length == 0) continue;
                string copyright = Str(lyr, "lyrics_copyright");
                var lookup = new LyricsLookup(LyricsStatus.Found, text, Array.Empty<LyricLine>(), false, "", TimeSpan.Zero, Name, m.Score, null, copyright, Persist: false);
                if (m.Accepted) return lookup;
                possibles.Add(new LyricsPossible(title, artist, Name, m.Score, lookup));
            }

            return LyricsLookup.NotFound("", LrclibProvider.TopPossible(possibles));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            return LyricsLookup.Error("Musixmatch not reachable", TimeSpan.FromSeconds(60)); // the message never includes the request address (it contains the key)
        }
    }

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>Removes the notice lines Musixmatch appends ("******* This Lyrics is NOT for Commercial use *******" and a tracking number).</summary>
    internal static string CleanBody(string body)
    {
        var kept = new List<string>();
        foreach (string line in body.Replace("\r", "").Split('\n'))
        {
            string t = line.Trim();
            if (t.StartsWith("*******", StringComparison.Ordinal)) break;
            if (Regex.IsMatch(t, @"^\(\d{6,}\)$")) continue;
            kept.Add(line);
        }

        return string.Join("\n", kept).Trim();
    }

    private async Task<(int Status, JsonElement? Body)> GetAsync(string url, CancellationToken cancel)
    {
        using HttpResponseMessage response = await _http.GetAsync(url, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return ((int)response.StatusCode, null);
        string json = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("message", out JsonElement message)) return (500, null);
        int code = message.TryGetProperty("header", out JsonElement header) && header.TryGetProperty("status_code", out JsonElement sc) && sc.ValueKind == JsonValueKind.Number ? sc.GetInt32() : 500;
        JsonElement? body = message.TryGetProperty("body", out JsonElement b) && b.ValueKind == JsonValueKind.Object ? b.Clone() : null;
        return (code, body);
    }
}

/// <summary>
/// ChartLyrics (chartlyrics.com): a free, documented HTTP API that needs no key. Its terms, as published on its API page, allow free non-commercial use by
/// applications that do not charge, ask applications to encourage users to add or correct lyrics there, and warn that abuse or very frequent requests can be
/// blocked. It has plain lyrics only (no timestamps) and a modest catalogue, so it is tried after LRCLIB. Only the song title and artist are sent.
/// </summary>
internal sealed class ChartLyricsProvider : ILyricsProvider
{
    public const string BaseUrl = "http://api.chartlyrics.com/apiv1.asmx";

    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public ChartLyricsProvider(HttpClient http, string baseUrl = BaseUrl)
    {
        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
    }

    public string Name => "ChartLyrics";

    public async Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel)
    {
        try
        {
            var possibles = new List<LyricsPossible>();
            int asked = 0;
            foreach (TrackQuery cand in TrackNames.Candidates(query).Where(c => c.Artist.Length > 0 && c.Title.Length > 0))
            {
                if (asked++ >= 3) break; // be gentle: the service asks for no abuse or very frequent requests
                string url = _baseUrl + "/SearchLyricDirect?artist=" + Uri.EscapeDataString(cand.Artist) + "&song=" + Uri.EscapeDataString(cand.Title);
                using HttpResponseMessage response = await _http.GetAsync(url, cancel).ConfigureAwait(false);
                if ((int)response.StatusCode is 429 or 503) return LyricsLookup.Error("ChartLyrics is busy", TimeSpan.FromMinutes(5));
                if (!response.IsSuccessStatusCode) continue;
                string xml = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                if (!TryParse(xml, out string song, out string artist, out string text)) continue;
                MatchScore m = MatchScorer.Score(cand, song, artist, "", 0);
                if (!m.Accepted && !m.Possible) continue;
                var lookup = new LyricsLookup(LyricsStatus.Found, text, Array.Empty<LyricLine>(), false, "", TimeSpan.Zero, Name, m.Score, null, "Lyrics from ChartLyrics (chartlyrics.com), where you can add or correct them");
                if (m.Accepted) return lookup;
                possibles.Add(new LyricsPossible(song, artist, Name, m.Score, lookup));
            }

            return LyricsLookup.NotFound("", LrclibProvider.TopPossible(possibles));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return LyricsLookup.Error("ChartLyrics not reachable", TimeSpan.FromSeconds(60));
        }
    }

    /// <summary>Reads the song, artist and lyrics out of the service's XML answer. An empty or missing lyric means the service does not have the song.</summary>
    internal static bool TryParse(string xml, out string song, out string artist, out string text)
    {
        song = artist = text = "";
        try
        {
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2_000_000 };
            using var reader = System.Xml.XmlReader.Create(new StringReader(xml), settings);
            var doc = System.Xml.Linq.XDocument.Load(reader);
            string Get(string name) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
            song = Get("LyricSong");
            artist = Get("LyricArtist");
            text = Get("Lyric").Replace("\r", "").Trim();
            return song.Length > 0 && artist.Length > 0 && text.Length > 0;
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }
}

/// <summary>Builds the list of sources from the settings, in the order they are tried: LRCLIB, an optional LRCLIB-compatible server, then ChartLyrics (free, no key), then Musixmatch (own key).</summary>
internal static class LyricsProviders
{
    private static readonly Lazy<HttpClient> Http = new(LrclibProvider.CreateClient);

    public const string MusixmatchKeyName = "musixmatch";

    public static IReadOnlyList<ILyricsProvider> Build(IslandSettings s)
    {
        var list = new List<ILyricsProvider>();
        if (s.LyricsLrclib) list.Add(new LrclibProvider(Http.Value));
        if (IsAcceptableServer(s.LyricsCustomServer, out string server)) list.Add(new LrclibProvider(Http.Value, server, "Custom server"));
        if (s.LyricsChartLyrics) list.Add(new ChartLyricsProvider(Http.Value));
        if (s.LyricsMusixmatch) list.Add(new MusixmatchProvider(Http.Value, () => SecretStore.Get(MusixmatchKeyName)));
        return list;
    }

    /// <summary>A custom server must be an https address (or plain http on this computer).</summary>
    public static bool IsAcceptableServer(string? text, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? u)) return false;
        bool local = u.Host == "localhost" || u.Host == "127.0.0.1";
        if (u.Scheme != Uri.UriSchemeHttps && !(u.Scheme == Uri.UriSchemeHttp && local)) return false;
        normalized = u.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return true;
    }
}

/// <summary>The provider the Island uses: re-reads the settings for every lookup so a change in Dynamic Studio applies at once.</summary>
internal sealed class ConfiguredLyricsProvider : ILyricsProvider
{
    private readonly ChainProvider _chain = new(() => LyricsProviders.Build(IslandStore.Load()));

    public string Name => "Configured";

    public Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel) => _chain.FindAsync(query, cancel);
}

/// <summary>
/// Keeps secrets (API keys) out of the settings file: each value is encrypted with Windows' per-user data protection (DPAPI), so the file is useless on
/// another account or computer. Nothing is ever written in plain text, and the key is never logged.
/// </summary>
internal static class SecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AeroScape.secrets.v1");

    private static string FilePath => Path.Combine(IslandStore.DataFolder, "secrets.json");

    public static string? Get(string name)
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            Dictionary<string, string>? map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
            if (map is null || !map.TryGetValue(name, out string? b64)) return null;
            byte[] plain = ProtectedData.Unprotect(System.Convert.FromBase64String(b64), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or FormatException)
        {
            return null;
        }
    }

    public static bool Has(string name) => !string.IsNullOrEmpty(Get(name));

    /// <summary>Saves (or, with an empty value, removes) a secret.</summary>
    public static bool Set(string name, string? value)
    {
        try
        {
            Dictionary<string, string> map = new();
            if (File.Exists(FilePath))
            {
                try
                {
                    map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new();
                }
                catch (JsonException)
                {
                    map = new();
                }
            }

            if (string.IsNullOrWhiteSpace(value)) map.Remove(name);
            else map[name] = System.Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), Entropy, DataProtectionScope.CurrentUser));
            Directory.CreateDirectory(IslandStore.DataFolder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(map));
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            AppLog.Error("Could not save a secret");
            return false;
        }
    }
}

/// <summary>Song/artist corrections the user made, per track (lyrics-overrides.json).</summary>
internal sealed class LyricsOverrides
{
    public sealed class Entry
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
    }

    private readonly Func<string> _folder;
    private readonly object _lock = new();
    private Dictionary<string, Entry>? _map;

    public LyricsOverrides(Func<string> folder) => _folder = folder;

    public static LyricsOverrides Shared { get; } = new(() => IslandStore.DataFolder);

    private string FilePath => Path.Combine(_folder(), "lyrics-overrides.json");

    private Dictionary<string, Entry> Map()
    {
        if (_map is not null) return _map;
        try
        {
            _map = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _map = new();
        }

        return _map;
    }

    public TrackQuery Apply(string key, TrackQuery q)
    {
        lock (_lock)
        {
            return Map().TryGetValue(key, out Entry? e) && e.Title.Trim().Length > 0 ? q with { Title = e.Title.Trim(), Artist = e.Artist.Trim() } : q;
        }
    }

    public bool Has(string key)
    {
        lock (_lock) return Map().ContainsKey(key);
    }

    public void Set(string key, string title, string artist)
    {
        lock (_lock)
        {
            Map()[key] = new Entry { Title = title.Trim(), Artist = artist.Trim() };
            Save();
        }
    }

    public void Remove(string key)
    {
        lock (_lock)
        {
            if (Map().Remove(key)) Save();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(_folder());
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Map()));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not save lyrics-overrides.json", ex);
        }
    }
}

/// <summary>
/// Remembers lyrics found by sources that allow it (LRCLIB's data is open), so a song is not asked about again after a restart.
/// At most 150 songs; the oldest go first. Lyrics from Musixmatch are never written here.
/// </summary>
internal sealed class LyricsDiskCache
{
    public sealed class Line
    {
        public double Seconds { get; set; }
        public string Text { get; set; } = "";
    }

    public sealed class Entry
    {
        public string Key { get; set; } = "";
        public string Source { get; set; } = "";
        public int Confidence { get; set; }
        public string Plain { get; set; } = "";
        public List<Line> Lines { get; set; } = new();
        public long Saved { get; set; }
    }

    public const int MaxEntries = 150;

    private readonly Func<string> _folder;
    private readonly object _lock = new();
    private List<Entry>? _entries;

    public LyricsDiskCache(Func<string> folder) => _folder = folder;

    public static LyricsDiskCache Shared { get; } = new(() => IslandStore.DataFolder);

    private string FilePath => Path.Combine(_folder(), "lyrics-cache.json");

    private static bool MayKeep(string source) => source == "LRCLIB";

    private List<Entry> Entries()
    {
        if (_entries is not null) return _entries;
        try
        {
            _entries = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _entries = new();
        }

        return _entries;
    }

    public LyricsState? TryGet(string key)
    {
        lock (_lock)
        {
            Entry? e = Entries().FirstOrDefault(x => x.Key == key);
            if (e is null || !MayKeep(e.Source)) return null;
            var lines = e.Lines.Select(l => new LyricLine(TimeSpan.FromSeconds(l.Seconds), l.Text)).ToList();
            if (lines.Count == 0 && e.Plain.Length == 0) return null;
            return new LyricsState(LyricsStatus.Found, key, lines, e.Plain, "", e.Source, e.Confidence);
        }
    }

    public void Put(string key, LyricsState state)
    {
        if (state.Status != LyricsStatus.Found || !MayKeep(state.Source) || !state.HasText) return;
        lock (_lock)
        {
            List<Entry> all = Entries();
            all.RemoveAll(x => x.Key == key);
            all.Add(new Entry
            {
                Key = key,
                Source = state.Source,
                Confidence = state.Confidence,
                Plain = state.Plain,
                Lines = state.Synced.Select(l => new Line { Seconds = l.Time.TotalSeconds, Text = l.Text }).ToList(),
                Saved = DateTime.UtcNow.Ticks,
            });
            while (all.Count > MaxEntries) all.RemoveAt(0);
            Save(all);
        }
    }

    public void Remove(string key)
    {
        lock (_lock)
        {
            if (Entries().RemoveAll(x => x.Key == key) > 0) Save(Entries());
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            Entries().Clear();
            Save(Entries());
        }
    }

    private void Save(List<Entry> all)
    {
        try
        {
            Directory.CreateDirectory(_folder());
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(all));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not save lyrics-cache.json", ex);
        }
    }
}
