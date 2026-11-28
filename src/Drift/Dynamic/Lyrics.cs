using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Drift.Dynamic;

/// <summary>One timed line of a synchronised lyric.</summary>
internal sealed record LyricLine(TimeSpan Time, string Text);

/// <summary>Reads the common ".lrc" timestamp format ("[01:23.45] words") that timestamped lyric sources use.</summary>
internal static class LrcParser
{
    private static readonly Regex Stamp = new(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly Regex Offset = new(@"^\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Enhanced ("A2") LRC times each word as <mm:ss.xx>; only whole lines are shown, so those marks are removed from the text.
    private static readonly Regex WordStamp = new(@"<\d{1,3}:\d{2}(?:[.:]\d{1,3})?>", RegexOptions.Compiled);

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

            string text = WordStamp.Replace(Stamp.Replace(line, ""), "").Trim();
            text = Regex.Replace(text, @"\s{2,}", " ");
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

/// <summary>What is being asked for: the track as the media app reports it. An empty artist means "unknown" (for example a label's channel name was reported).</summary>
/// <summary>
/// What is asked of a lyrics source. <see cref="Context"/> is the letters of the whole original title and channel, kept only so a result's artist can be
/// confirmed against it ("Tum Hi Ho Full Video Song | Aashiqui 2 | Arijit Singh | T-Series" names Arijit Singh even though no single field does).
/// </summary>
internal sealed record TrackQuery(string Title, string Artist, string Album, double DurationSeconds, string Context = "");

/// <summary>
/// Compares track and artist names the way a careful person would: ignoring case, accents, punctuation, "(feat. x)", "(Official Video)", channel
/// suffixes such as "| T-Series", and spelling differences between scripts and transliterations (Devanagari, Gurmukhi and Urdu names are compared by sound).
/// Lyrics are only ever shown for a result that scores as the same song; nothing is shown on a title match alone.
/// </summary>
internal static class TrackNames
{
    private static readonly Regex Brackets = new(@"[\(\[\{][^\)\]\}]*[\)\]\}]", RegexOptions.Compiled);
    private static readonly Regex Featuring = new(@"\b(feat|ft|featuring)\b\.?\s.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Remaster = new(@"\s[-–—]\s(\d{4}\s)?(remaster(ed)?|mono|stereo|deluxe|single version|radio edit)\b.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NoiseTail = new(
        @"\s*[-–—|:]?\s*\b(?:(?:official|lyrical|lyric|full|hd)\s+)*(?:music\s+video|video\s+song|audio\s+song|full\s+song|full\s+video|official\s+(?:music\s+)?(?:video|audio)|(?:official\s+)?lyric(?:al)?\s+video|lyrics?(?:\s+video)?|visuali[sz]er|youtube(?:\s+music)?|4k|hd|hq|official)\b\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ArtistNoise = new(@"(\s[-–—]\s*topic$|vevo$|\bofficial$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NonLatin = new(@"[؀-ۿݐ-ݿऀ-ॿ਀-੿]", RegexOptions.Compiled);
    private static readonly char[] ArtistSeparators = { ',', '&', ';', '/', '+' };

    private static string Fold(string s)
    {
        if (NonLatin.IsMatch(s)) return s.Normalize(NormalizationForm.FormC).ToLowerInvariant(); // marks are vowels there, not accents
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
        foreach (char c in s)
        {
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            bool keep = char.IsLetterOrDigit(c) || cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.SpacingCombiningMark;
            sb.Append(keep ? c : ' ');
        }

        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    private static string StripNoise(string t)
    {
        for (int i = 0; i < 3; i++)
        {
            string next = NoiseTail.Replace(t, "");
            if (next == t) break;
            t = next;
        }

        return t;
    }

    /// <summary>A comparison key for a title: "Song (feat. X) - Remastered 2011" and "song" give the same key.</summary>
    public static string TitleKey(string? title)
    {
        string t = Fold(title ?? "").Replace("&", " and ");
        int bar = t.IndexOf('|');
        if (bar > 0) t = t[..bar]; // "Song | T-Series": the part after the bar is the channel
        t = Brackets.Replace(t, " ");
        t = Remaster.Replace(t, "");
        t = Featuring.Replace(t, "");
        t = StripNoise(t);
        return Letters(t);
    }

    /// <summary>The title as it would be searched for: bracketed labels, "feat." and video/audio suffixes removed, original letters and case kept.</summary>
    public static string CleanTitle(string? title)
    {
        string t = title ?? "";
        int bar = t.IndexOf('|');
        if (bar > 0) t = t[..bar];
        t = Brackets.Replace(t, " ");
        t = Remaster.Replace(t, "");
        t = Featuring.Replace(t, "");
        t = Regex.Replace(t, @"[♪♫♬♩🎵🎶]", " ");
        t = StripNoise(t.Trim());
        return Regex.Replace(t, @"\s+", " ").Trim(' ', '-', '–', '—', '|', ':');
    }

    /// <summary>A comparison key for an artist name ("Artist - Topic" and "ArtistVEVO" become "artist").</summary>
    public static string ArtistKey(string? artist)
    {
        string a = Fold(artist ?? "").Replace("&", " and ");
        a = ArtistNoise.Replace(a, "");
        return Letters(a);
    }

    private static readonly (string From, string To)[] SoundRules =
    {
        ("sh", "s"), ("ch", "c"), ("kh", "k"), ("gh", "g"), ("th", "t"), ("dh", "d"), ("bh", "b"), ("ph", "p"), ("jh", "j"), ("h", ""),
        ("ee", "i"), ("ii", "i"), ("oo", "u"), ("uu", "u"), ("aa", "a"), ("ai", "e"), ("ay", "e"), ("ey", "e"), ("au", "o"), ("aw", "o"), ("ow", "o"),
        ("w", "v"), ("z", "j"), ("q", "k"), ("y", "i"), ("f", "p"), ("c", "k"), ("x", "ks"),
    };

    /// <summary>
    /// A key for how a name sounds: names in Devanagari, Gurmukhi or Urdu script are first written in Roman letters, then spelling variants
    /// (Pyar/Pyaar, Zindagi/Jindagi, Arijit/Arijeet, Tum Hi Ho / तुम ही हो) are folded together.
    /// </summary>
    public static string SoundKey(string? text)
    {
        string roman = Transliterator.ToRomanForMatching(text ?? "");
        string t = TitleKey(roman).Replace(" ", "");
        foreach ((string from, string to) in SoundRules) t = t.Replace(from, to, StringComparison.Ordinal);
        return Regex.Replace(t, @"(.)\1+", "$1");
    }

    /// <summary>How alike two titles are, 0 to 1: the spelling, or the sound when the spelling differs because of script or transliteration.</summary>
    public static double TitleSimilarity(string? a, string? b)
    {
        string ka = TitleKey(a), kb = TitleKey(b);
        if (ka.Length == 0 || kb.Length == 0) return 0;
        if (ka == kb) return 1;
        double spelling = TextSimilarity.Ratio(ka, kb);
        string sa = SoundKey(a), sb = SoundKey(b);
        double sound = sa.Length > 1 && sb.Length > 1 ? TextSimilarity.Ratio(sa, sb) * 0.98 : 0;
        return Math.Max(spelling, sound);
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

    /// <summary>True when two artist fields name at least one artist in common (spelling or sound).</summary>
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

        foreach (string x in left)
        {
            string sx = SoundKey(x);
            if (sx.Length < 4) continue;
            foreach (string y in right)
            {
                string sy = SoundKey(y);
                if (sy.Length >= 4 && TextSimilarity.Ratio(sx, sy) >= 0.9) return true;
            }
        }

        return false;
    }

    /// <summary>The words of a title and channel as plain letters, for <see cref="ArtistInContext"/>.</summary>
    public static string ContextOf(string? title, string? artist) => Letters(Fold(Transliterator.ToRomanForMatching((title ?? "") + " | " + (artist ?? ""))).Replace("&", " and "));

    /// <summary>True when every word of one of the result's artist names appears, in order and as whole words, in the original title / channel text.</summary>
    public static bool ArtistInContext(string? resultArtist, string context)
    {
        if (context.Length == 0) return false;
        string haystack = " " + context + " ";
        foreach (string name in ArtistNames(Transliterator.ToRomanForMatching(resultArtist ?? "")))
        {
            if (name.Length >= 4 && haystack.Contains(" " + name + " ", StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>The identity used to decide "is this still the same track": the cleaned title, artist and album.</summary>
    public static string TrackKey(string? title, string? artist, string? album) => TitleKey(title) + "|" + ArtistKey(artist) + "|" + TitleKey(album);

    /// <summary>
    /// The title/artist pairs worth asking a lyrics source about, best first. The first is exactly what the app reports (unless the artist is a label's
    /// channel). Browsers usually report a video title like "Artist - Song (Official Video) | T-Series" with the channel as the artist, so that title is also
    /// split at the dash and at bars, in both orders; names in other scripts also get a Roman-letter variant; and finally the cleaned title alone is tried
    /// with the artist unknown, which a lyrics source answers only for a practically identical title of the same length.
    /// Every result still has to score as the song it was asked for.
    /// </summary>
    public static IReadOnlyList<TrackQuery> Candidates(TrackQuery q)
    {
        var list = new List<TrackQuery>();
        string title = (q.Title ?? "").Trim();
        string artist = (q.Artist ?? "").Trim();
        if (title.Length == 0) return list;
        q = q with { Context = ContextOf(title, artist) };
        bool channel = ChannelNames.IsChannel(artist);
        if (artist.Length > 0 && !channel) list.Add(q with { Title = title, Artist = artist });

        string head = title;
        string[] parts = title.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && title.Contains('|')) head = parts[0];

        Match dash = Regex.Match(head, @"\s[-–—]\s");
        if (dash.Success)
        {
            string left = head[..dash.Index].Trim();
            string right = head[(dash.Index + dash.Length)..].Trim();
            string cleanedRight = CleanTitle(right);
            string cleanedLeft = CleanTitle(left);
            // "Song - From "Film"" is a song and a film tag, not "Artist - Song": swapping the halves would invent an artist.
            if (!IsFilmTag(left) && !IsFilmTag(right))
            {
                if (left.Length > 0 && cleanedRight.Length > 0) AddUnique(list, q with { Title = cleanedRight, Artist = CleanTitle(left), Album = "" });
                if (right.Length > 0 && cleanedLeft.Length > 0) AddUnique(list, q with { Title = cleanedLeft, Artist = cleanedRight, Album = "" });
            }
        }
        else if (parts.Length >= 2 && !ChannelNames.IsChannel(parts[1]) && !(artist.Length > 0 && !channel && !ArtistsMatch(parts[1], artist)))
        {
            AddUnique(list, q with { Title = CleanTitle(parts[0]), Artist = CleanTitle(parts[1]), Album = "" }); // "Song | Artist | Film"
        }

        // A title such as "GUZARISH (गुज़ारिश) (Lyrical)" also names the song in its own script: some databases list it only that way.
        foreach (Match native in Regex.Matches(title, @"[\(\[]([^\)\]]*[\u0900-\u097F\u0A00-\u0A7F\u0600-\u06FF][^\)\]]*)[\)\]]"))
        {
            string inside = native.Groups[1].Value.Trim();
            if (inside.Length >= 2 && Regex.IsMatch(inside, @"^[\p{L}\p{M}\s]+$")) AddUnique(list, q with { Title = inside, Artist = artist.Length > 0 && !channel ? artist : "", Album = "" });
        }

        // The song part alone, artist unknown (the result's artist is then confirmed against the whole title, see MatchScorer):
        // the first bar-separated part ("Song | Film | Singer | Label"), the part after the dash ("Artist - Song") and the part before it ("Song - Film").
        var songParts = new List<string>();
        if (dash.Success)
        {
            songParts.Add(CleanTitle(head[(dash.Index + dash.Length)..]));
            songParts.Add(CleanTitle(head[..dash.Index]));
        }
        else
        {
            songParts.Add(CleanTitle(head));
        }

        if (parts.Length >= 2 && CleanTitle(parts[0]).Length > 0 && !parts[0].Contains(" Season ", StringComparison.OrdinalIgnoreCase)) songParts.Add(CleanTitle(parts[0]));
        if (parts.Length >= 2 && !ChannelNames.IsChannel(parts[1])) songParts.Add(CleanTitle(parts[1]));
        // The artist is dropped only when the player does not know it or reports a label's channel. A real artist stays in the question, so a different
        // artist's song of the same name and length can never be taken for this one.
        string keepArtist = artist.Length > 0 && !channel ? artist : "";
        foreach (string song in songParts)
        {
            if (song.Length > 0) AddUnique(list, q with { Title = song, Artist = keepArtist, Album = q.Album });
        }

        foreach (TrackQuery c in list.ToList())
        {
            string romanTitle = Transliterator.ToRomanForMatching(c.Title);
            string romanArtist = Transliterator.ToRomanForMatching(c.Artist);
            if (romanTitle != c.Title || romanArtist != c.Artist) AddUnique(list, c with { Title = romanTitle, Artist = romanArtist });
        }

        // Keep the title-only attempt even when many variants exist.
        List<TrackQuery> named = list.Where(x => x.Artist.Length > 0).Take(4).ToList();
        named.AddRange(list.Where(x => x.Artist.Length == 0).Take(3));
        return named;
    }

    /// <summary>True for a part such as From "Film", Film: X, OST or Soundtrack, which names where a song is from rather than who sings it.</summary>
    internal static bool IsFilmTag(string? part) =>
        !string.IsNullOrWhiteSpace(part) && Regex.IsMatch(part, @"^\s*(from|film|movie|ost|soundtrack|original\s+motion\s+picture|original\s+soundtrack)\b", RegexOptions.IgnoreCase);

    private static void AddUnique(List<TrackQuery> list, TrackQuery q)
    {
        if (q.Title.Trim().Length == 0) return;
        if (list.Any(x => TitleKey(x.Title) == TitleKey(q.Title) && ArtistKey(x.Artist) == ArtistKey(q.Artist))) return;
        list.Add(q);
    }
}

internal enum LyricsStatus { Idle, Loading, Found, NotFound, Instrumental, Error, Disabled }

/// <summary>A near miss offered to the user to confirm. It carries its lyrics, which are never shown unless the user picks it.</summary>
internal sealed record LyricsPossible(string Title, string Artist, string Source, int Confidence, LyricsLookup Lookup);

/// <summary>What the Island may show for one track. <see cref="Key"/> says which track it belongs to; it is never shown for another one.</summary>
internal sealed record LyricsState(
    LyricsStatus Status,
    string Key,
    IReadOnlyList<LyricLine> Synced,
    string Plain,
    string Message,
    string Source = "",
    int Confidence = 0,
    IReadOnlyList<LyricsPossible>? Possible = null,
    string Copyright = "")
{
    public static readonly LyricsState None = new(LyricsStatus.Idle, "", Array.Empty<LyricLine>(), "", "");
    public bool HasSynced => Synced.Count > 0;
    public bool HasText => HasSynced || Plain.Length > 0;
    public IReadOnlyList<LyricsPossible> Candidates => Possible ?? Array.Empty<LyricsPossible>();

    public static LyricsState Of(LyricsStatus status, string key, string message = "") => new(status, key, Array.Empty<LyricLine>(), "", message);
}

/// <summary>
/// The outcome of asking one source (or the whole chain). <see cref="SyncTrusted"/> is true only when the recording's length matches the playing track's,
/// so the timestamps can be followed. <see cref="Persist"/> says whether the text may be kept on disk (not for sources whose terms forbid it).
/// </summary>
internal sealed record LyricsLookup(
    LyricsStatus Status,
    string Plain,
    IReadOnlyList<LyricLine> Synced,
    bool SyncTrusted,
    string Message,
    TimeSpan RetryAfter,
    string Source = "",
    int Confidence = 0,
    IReadOnlyList<LyricsPossible>? Possible = null,
    string Copyright = "",
    bool Persist = true)
{
    public static LyricsLookup NotFound(string message = "", IReadOnlyList<LyricsPossible>? possible = null) =>
        new(LyricsStatus.NotFound, "", Array.Empty<LyricLine>(), false, message, TimeSpan.Zero, "", 0, possible);

    public static LyricsLookup Error(string message, TimeSpan retryAfter) => new(LyricsStatus.Error, "", Array.Empty<LyricLine>(), false, message, retryAfter);

    public static LyricsLookup Instrumental() => new(LyricsStatus.Instrumental, "", Array.Empty<LyricLine>(), false, "", TimeSpan.Zero);
}

internal interface ILyricsProvider
{
    string Name { get; }

    /// <summary>False when the source needs something that is not set up (an API key), so it is skipped without being reported as a failure.</summary>
    bool IsConfigured => true;

    Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel);
}

/// <summary>
/// LRCLIB (lrclib.net, or any server that speaks its API): a free, open lyrics database with a public API. It needs no key; its documentation asks every
/// client to identify itself with a User-Agent and to honour Retry-After, which this does. It offers timestamped ("synced") and plain lyrics.
/// Per song it tries an exact lookup, a title+artist search and a free-text search, for each reading of the title (see <see cref="TrackNames.Candidates"/>),
/// and scores every record with <see cref="MatchScorer"/>.
/// </summary>
internal sealed class LrclibProvider : ILyricsProvider
{
    public const string BaseUrl = "https://lrclib.net";
    private const int MaxRequests = 10;

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _name;

    public LrclibProvider(HttpClient http, string baseUrl = BaseUrl, string name = "LRCLIB")
    {
        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
        _name = name;
    }

    public string Name => _name;

    public static string UserAgent =>
        "Drift/" + (typeof(LrclibProvider).Assembly.GetName().Version?.ToString(3) ?? "1.0.0") + " (https://github.com/saas-codepilot/Drift)";

    public static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    private sealed record Record(string Title, string Artist, string Album, double Duration, bool Instrumental, string Plain, string Synced)
    {
        public bool HasLyrics => Plain.Trim().Length > 0 || LrcParser.Parse(Synced).Count > 0;
    }

    public async Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel)
    {
        try
        {
            IReadOnlyList<TrackQuery> candidates = TrackNames.Candidates(query);
            if (candidates.Count == 0) return LyricsLookup.NotFound("Needs a song title");
            var possibles = new List<LyricsPossible>();
            bool sawInstrumental = false;
            int requests = 0;
            foreach (TrackQuery cand in candidates)
            {
                bool artistKnown = cand.Artist.Length > 0;
                var urls = new List<(string Url, bool Single)>();
                if (artistKnown && query.DurationSeconds > 0)
                {
                    urls.Add((_baseUrl + "/api/get?track_name=" + Uri.EscapeDataString(cand.Title) + "&artist_name=" + Uri.EscapeDataString(cand.Artist)
                        + (cand.Album.Length > 0 ? "&album_name=" + Uri.EscapeDataString(cand.Album) : "")
                        + "&duration=" + Math.Clamp((int)Math.Round(query.DurationSeconds), 1, 3600).ToString(CultureInfo.InvariantCulture), true));
                }

                if (artistKnown) urls.Add((_baseUrl + "/api/search?track_name=" + Uri.EscapeDataString(cand.Title) + "&artist_name=" + Uri.EscapeDataString(cand.Artist), false));
                urls.Add((_baseUrl + "/api/search?q=" + Uri.EscapeDataString((cand.Title + " " + cand.Artist).Trim()), false));

                foreach ((string url, bool single) in urls)
                {
                    if (++requests > MaxRequests) break;
                    (HttpStatusCode code, string body, TimeSpan retry) = await GetAsync(url, cancel).ConfigureAwait(false);
                    if (code == HttpStatusCode.OK)
                    {
                        List<Record> records = single ? SingleList(body) : ParseList(body);
                        (LyricsLookup? found, bool instrumental) = Evaluate(records, cand, query, possibles);
                        if (found is not null) return found;
                        sawInstrumental |= instrumental;
                    }
                    else if (code != HttpStatusCode.NotFound)
                    {
                        return FailureFor(code, retry);
                    }
                }

                if (requests > MaxRequests) break;
            }

            if (sawInstrumental) return LyricsLookup.Instrumental();
            return LyricsLookup.NotFound("", TopPossible(possibles));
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

    internal static IReadOnlyList<LyricsPossible> TopPossible(List<LyricsPossible> list) =>
        list.GroupBy(p => TrackNames.TitleKey(p.Title) + "|" + TrackNames.ArtistKey(p.Artist)).Select(g => g.OrderByDescending(p => p.Confidence).First())
            .OrderByDescending(p => p.Confidence).Take(4).ToList();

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

    private static List<Record> SingleList(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        Record? r = ToRecord(doc.RootElement);
        return r is null ? new List<Record>() : new List<Record> { r };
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
        return new Record(Str("trackName"), Str("artistName"), Str("albumName"), duration, instrumental, Str("plainLyrics"), Str("syncedLyrics"));
    }

    /// <summary>Scores the records against what was asked. Returns the best accepted one (or notes instrumental), and collects near misses.</summary>
    private (LyricsLookup? Found, bool Instrumental) Evaluate(List<Record> records, TrackQuery cand, TrackQuery playing, List<LyricsPossible> possibles)
    {
        bool instrumental = false;
        var accepted = new List<(Record R, MatchScore M, double Gap)>();
        foreach (Record r in records)
        {
            MatchScore m = MatchScorer.Score(cand, r.Title, r.Artist, r.Album, r.Duration);
            double gap = playing.DurationSeconds > 0 && r.Duration > 0 ? Math.Abs(r.Duration - playing.DurationSeconds) : 9999;
            if (m.Accepted)
            {
                if (r.Instrumental) { instrumental = true; continue; }
                if (r.HasLyrics) accepted.Add((r, m, gap));
            }
            else if (m.Possible && !r.Instrumental && r.HasLyrics)
            {
                LyricsLookup? lookup = Build(r, playing, m.Score);
                if (lookup is not null) possibles.Add(new LyricsPossible(r.Title, r.Artist, _name, m.Score, lookup));
            }
        }

        if (accepted.Count == 0) return (null, instrumental);
        // Highest score first, then the recording closest in length (the same recording), then one that has timestamps.
        (Record best, MatchScore bm, _) = accepted.OrderByDescending(x => x.M.Score).ThenBy(x => x.Gap).ThenByDescending(x => x.R.Synced.Length > 0).First();
        return (Build(best, playing, bm.Score), instrumental);
    }

    /// <summary>True when the timestamps can be followed: either length is unknown, or the two recordings are within 3 seconds of each other.</summary>
    internal static bool TimestampsFit(double playingSeconds, double recordSeconds) =>
        playingSeconds <= 0 || recordSeconds <= 0 || Math.Abs(recordSeconds - playingSeconds) <= 3;

    private LyricsLookup? Build(Record r, TrackQuery playing, int score)
    {
        IReadOnlyList<LyricLine> synced = LrcParser.Parse(r.Synced);
        string plain = r.Plain.Trim();
        if (synced.Count == 0 && plain.Length == 0) return null;
        if (plain.Length == 0) plain = string.Join("\n", synced.Select(l => l.Text));
        // The timestamps only fit a recording of the same length. When both lengths are known and differ by more than a few seconds it is a different
        // recording, so the plain text is shown and nothing is followed. When a length is unknown (many browser sessions report none) the mismatch cannot be
        // shown, so a match on title and artist is accepted and the timestamps are followed (before this, such tracks lost their timestamps and showed static text).
        bool trusted = synced.Count > 0 && TimestampsFit(playing.DurationSeconds, r.Duration);
        return new LyricsLookup(LyricsStatus.Found, plain, trusted ? synced : Array.Empty<LyricLine>(), trusted, "", TimeSpan.Zero, _name, score);
    }
}

/// <summary>
/// The last few items by key, oldest forgotten first. Setting a key again makes it the newest; it is never listed twice, so an item that was just
/// used again is not thrown out early because an older copy of its key reached the front.
/// </summary>
internal sealed class RecentCache<T> where T : class
{
    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<(string Key, T Value)>> _items = new();
    private readonly LinkedList<(string Key, T Value)> _order = new();

    public RecentCache(int capacity) => _capacity = Math.Max(1, capacity);

    public int Count => _items.Count;

    public bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? value)
    {
        if (_items.TryGetValue(key, out var node))
        {
            value = node.Value.Value;
            return true;
        }

        value = null;
        return false;
    }

    public void Set(string key, T value)
    {
        if (_items.Remove(key, out var old)) _order.Remove(old);
        _items[key] = _order.AddLast((key, value));
        while (_items.Count > _capacity)
        {
            LinkedListNode<(string Key, T Value)> oldest = _order.First!;
            _order.RemoveFirst();
            _items.Remove(oldest.Value.Key);
        }
    }

    public bool Remove(string key)
    {
        if (!_items.Remove(key, out var node)) return false;
        _order.Remove(node);
        return true;
    }
}

/// <summary>
/// Finds lyrics for the track being played and keeps the answer per track. It looks up only when asked (the expanded Island shows them),
/// never twice for the same track (an answer is kept in memory, and sources whose terms allow it are also kept on disk), throws away an answer that arrives
/// after the track has changed, and lets the user correct the song/artist, retry, or pick one of the possible matches.
/// </summary>
internal sealed class LyricsService
{
    private readonly ILyricsProvider _provider;
    private readonly LyricsOverrides? _overrides;
    private readonly LyricsDiskCache? _disk;
    private readonly LocalLyricsStore? _local;
    private readonly object _lock = new();
    private readonly RecentCache<LyricsState> _cache = new(CacheSize);
    private LyricsState _state = LyricsState.None;
    private string _key = "";
    private MediaSessionInfo? _track;
    private CancellationTokenSource? _cts;
    private DateTime _retryAtUtc;

    private const int CacheSize = 40;

    public LyricsService(ILyricsProvider provider, LyricsOverrides? overrides = null, LyricsDiskCache? disk = null, LocalLyricsStore? local = null)
    {
        _local = local;
        _provider = provider;
        _overrides = overrides;
        _disk = disk;
    }

    public static LyricsService Shared { get; } = new(new ConfiguredLyricsProvider(), LyricsOverrides.Shared, LyricsDiskCache.Shared, LocalLyricsStore.Shared);

    /// <summary>Raised on a background thread when an answer arrives.</summary>
    public event Action? Changed;

    /// <summary>The track the Island asked about last (for the Studio's "correct this song" box).</summary>
    public MediaSessionInfo? CurrentTrack
    {
        get
        {
            lock (_lock) return _track;
        }
    }

    public static string KeyFor(MediaSessionInfo? s) => s is null ? "" : TrackNames.TrackKey(s.Title, s.Artist, s.Album);

    public static TrackQuery QueryFor(MediaSessionInfo s) => new(s.Title, s.Artist, s.Album, s.Duration.TotalSeconds);

    private TrackQuery Effective(string key, MediaSessionInfo s)
    {
        TrackQuery q = QueryFor(s);
        return _overrides?.Apply(key, q) ?? q;
    }

    /// <summary>The state for this session's track. Starts a lookup the first time a track is seen. Never blocks.</summary>
    public LyricsState Request(MediaSessionInfo? s, bool enabled, DateTime utcNow)
    {
        if (!enabled) return LyricsState.Of(LyricsStatus.Disabled, "");
        if (s is null || s.Title.Trim().Length == 0) return LyricsState.None;
        string key = KeyFor(s);
        lock (_lock)
        {
            _track = s;
            if (key != _key)
            {
                _cts?.Cancel();
                _key = key;
                _retryAtUtc = default;
                LyricsState? disk = null;
                LyricsState? local = _local?.TryGet(key); // a file the user imported for this song wins over everything online
                if (local is not null)
                {
                    _state = local;
                    Remember(key, local);
                }
                else if (_cache.TryGetValue(key, out LyricsState? cached)) _state = cached;
                else if ((disk = _disk?.TryGet(key)) is not null)
                {
                    _state = disk;
                    Remember(key, disk);
                }
                else if (TrackNames.Candidates(Effective(key, s)).Count == 0) _state = LyricsState.Of(LyricsStatus.NotFound, key, "Needs a song title");
                else Start(key, s);
            }
            else if (_state.Status is LyricsStatus.Error or LyricsStatus.NotFound && _retryAtUtc != default && utcNow >= _retryAtUtc)
            {
                // A failure is asked again soon; "not found" is asked again after a while (sources add songs, and a search can miss for a passing reason).
                Start(key, s);
            }

            return _state;
        }
    }

    /// <summary>Forgets what is known about this track and asks every source again.</summary>
    public LyricsState Retry(MediaSessionInfo? s)
    {
        if (s is null || s.Title.Trim().Length == 0) return LyricsState.None;
        string key = KeyFor(s);
        lock (_lock)
        {
            _track = s;
            _cts?.Cancel();
            if (_local?.TryGet(key) is { } kept)
            {
                _key = key;
                _state = kept;
                Remember(key, kept);
                return _state;
            }

            _cache.Remove(key);
            _disk?.Remove(key);
            _key = key;
            Start(key, s);
            return _state;
        }
    }

    /// <summary>The user picked a .lrc file for this track. On success its lyrics replace whatever was shown, and are used for this song from now on.</summary>
    public bool ImportLocal(MediaSessionInfo s, string path, out string message)
    {
        message = "Local lyrics are not available";
        if (_local is null) return false;
        string key = KeyFor(s);
        if (!_local.Import(key, path, out message)) return false;
        LyricsState state = _local.TryGet(key)!;
        lock (_lock)
        {
            _track = s;
            _cts?.Cancel();
            _key = key;
            _state = state;
            Remember(key, state);
        }

        Changed?.Invoke();
        return true;
    }

    public bool HasLocal(MediaSessionInfo? s) => s is not null && _local?.Has(KeyFor(s)) == true;

    /// <summary>Deletes the imported file for this track and searches the online sources again.</summary>
    public void RemoveLocal(MediaSessionInfo s)
    {
        _local?.Remove(KeyFor(s));
        Retry(s);
    }

    /// <summary>The user says which song this is. Remembered for this track, and the lookup is repeated with it.</summary>
    public void SetOverride(MediaSessionInfo s, string title, string artist)
    {
        string key = KeyFor(s);
        _overrides?.Set(key, title, artist);
        Retry(s);
    }

    public void ClearOverride(MediaSessionInfo s)
    {
        _overrides?.Remove(KeyFor(s));
        Retry(s);
    }

    /// <summary>The user confirms one of the possible matches for this track.</summary>
    public void Choose(MediaSessionInfo s, LyricsPossible pick)
    {
        string key = KeyFor(s);
        LyricsLookup l = pick.Lookup;
        var state = new LyricsState(LyricsStatus.Found, key, l.Synced, l.Plain, "Chosen by you", pick.Source, pick.Confidence, null, l.Copyright);
        lock (_lock)
        {
            _cts?.Cancel();
            _key = key;
            _state = state;
            Remember(key, state);
        }

        Changed?.Invoke();
    }

    /// <summary>Longest a whole search may take, and how long a "not found" is believed before the sources are asked again.</summary>
    internal static TimeSpan SearchDeadline = TimeSpan.FromSeconds(30);
    internal static TimeSpan NotFoundRetry = TimeSpan.FromMinutes(10);

    private void Start(string key, MediaSessionInfo s)
    {
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        _state = LyricsState.Of(LyricsStatus.Loading, key);
        _retryAtUtc = default;
        TrackQuery query = Effective(key, s);
        _ = Task.Run(async () =>
        {
            LyricsState result;
            TimeSpan retry = TimeSpan.Zero;
            bool persist = false;
            try
            {
                // "Searching" never lasts for ever: the whole search (every source) is given SearchDeadline, then it reports a retryable error.
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(SearchDeadline);
                LyricsLookup r;
                try
                {
                    r = await _provider.FindAsync(query, deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    r = LyricsLookup.Error("The lyrics search took too long", TimeSpan.FromSeconds(20));
                }

                retry = r.RetryAfter;
                persist = r.Persist && r.Status == LyricsStatus.Found;
                result = new LyricsState(r.Status, key, r.Synced, r.Plain, r.Message, r.Source, r.Confidence, r.Possible, r.Copyright);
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
                else if (result.Status == LyricsStatus.NotFound) _retryAtUtc = DateTime.UtcNow + NotFoundRetry; // not remembered: asked again on a later visit
                else Remember(key, result);
            }

            if (persist) _disk?.Put(key, result);
            Changed?.Invoke();
        });
    }

    private void Remember(string key, LyricsState state) => _cache.Set(key, state);

    /// <summary>Forgets everything in memory (used when the user turns lyrics off).</summary>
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
