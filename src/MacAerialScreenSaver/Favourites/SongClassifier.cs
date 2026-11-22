using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Favourites;

/// <summary>
/// Sorts a song into a mood and a genre. It reads words (title, artist, album, lyrics when they are known, and tags from MusicBrainz) and counts how many
/// point to each mood. It is a guess, never a fact: that is why every favourite also lets the user pick the mood and genre, and a choice made by the user
/// is never overwritten. English, Urdu and Hindi (written in Latin letters or in their own script) words are understood.
/// </summary>
internal static class SongClassifier
{
    // Order is the tie-break: the first mood wins when two have the same score.
    private static readonly (string Mood, string[] Words)[] MoodWords =
    {
        ("devotional", new[] { "naat", "hamd", "qawwali", "bhajan", "aarti", "kalam", "allah", "ya ali", "mola", "durood", "sufi", "nasheed", "dua", "islamic", "gospel", "worship", "ram", "krishna", "ganesh", "waheguru", "مولا", "اللہ", "نعت", "حمد", "قوالی" }),
        ("sad", new[] { "sad", "cry", "crying", "tears", "broken", "alone", "lonely", "heartbreak", "heartbroken", "goodbye", "miss you", "melancholy", "melancholic", "depress", "tanha", "judai", "judaai", "dard", "gham", "ghum", "bewafa", "bewafai", "alvida", "rona", "aansu", "ansu", "udaas", "udas", "dukh", "bichad", "bichar", "tootay", "toota", "yaad", "yaadein", "tadap", "sad song", "dard bhare", "جدائی", "درد", "غم", "تنہا", "آنسو", "بےوفا", "اداس", "रोना", "दर्द", "जुदाई", "तन्हा", "ग़म", "आँसू" }),
        ("romantic", new[] { "love", "lover", "romance", "romantic", "kiss", "forever", "ishq", "ishaq", "pyar", "pyaar", "mohabbat", "muhabbat", "chahat", "sanam", "sajna", "saajna", "sajan", "jaan", "dilbar", "mahiya", "mahi", "ranjha", "heer", "tere liye", "tera hone", "tum hi ho", "i love you", "baby", "darling", "عشق", "پیار", "محبت", "صنم", "جان", "इश्क़", "इश्क", "प्यार", "मोहब्बत", "सनम" }),
        ("party", new[] { "party", "dance", "dancing", "club", "dj", "remix", "nachle", "naach", "nach", "bhangra", "dhol", "shake", "disco", "dance floor", "turn up", "banger", "garba", "dandiya" }),
        ("chill", new[] { "chill", "lofi", "lo-fi", "acoustic", "calm", "relax", "relaxing", "sleep", "ambient", "slowed", "reverb", "instrumental", "piano", "coffee", "rain", "study", "unplugged" }),
        ("energetic", new[] { "workout", "gym", "hype", "power", "fire", "rock", "metal", "punk", "adrenaline", "run", "fight", "warrior", "rap", "drill", "trap" }),
        ("happy", new[] { "happy", "smile", "smiling", "khushi", "khush", "joy", "sunshine", "masti", "mast", "yaari", "yaar", "dost", "friends", "celebrate", "celebration", "good vibes", "feel good", "summer" }),
    };

    private static readonly (string Genre, string[] Words)[] GenreWords =
    {
        ("Qawwali", new[] { "qawwali" }), ("Sufi", new[] { "sufi" }), ("Ghazal", new[] { "ghazal" }), ("Naat / Nasheed", new[] { "naat", "nasheed", "hamd" }),
        ("Devotional", new[] { "devotional", "bhajan", "aarti", "gospel", "worship", "christian" }),
        ("Bollywood", new[] { "bollywood", "filmi", "hindi film", "soundtrack" }), ("Punjabi", new[] { "punjabi", "bhangra" }),
        ("Hip hop", new[] { "hip hop", "hip-hop", "rap", "trap", "drill" }), ("R&B", new[] { "r&b", "rnb", "rhythm and blues", "soul", "neo-soul" }),
        ("Electronic", new[] { "electronic", "edm", "house", "techno", "trance", "dubstep", "synthwave", "electro" }), ("Dance", new[] { "dance", "disco" }),
        ("Lo-fi", new[] { "lo-fi", "lofi" }), ("Rock", new[] { "rock", "alternative", "grunge" }), ("Metal", new[] { "metal" }), ("Punk", new[] { "punk" }),
        ("Indie", new[] { "indie" }), ("Pop", new[] { "pop", "k-pop", "kpop", "synthpop" }), ("Classical", new[] { "classical", "orchestral", "opera" }),
        ("Jazz", new[] { "jazz" }), ("Blues", new[] { "blues" }), ("Folk", new[] { "folk", "acoustic", "singer-songwriter" }), ("Country", new[] { "country" }),
        ("Reggae", new[] { "reggae", "dancehall" }), ("Latin", new[] { "latin", "reggaeton", "salsa", "bachata" }), ("Ambient", new[] { "ambient" }),
    };

    /// <summary>The genres offered in the Favourites list (and recognised in text).</summary>
    public static IEnumerable<string> Genres => GenreWords.Select(g => g.Genre);

    /// <summary>Mood and genre from plain words. "other" and "" when nothing is recognised.</summary>
    public static (string Mood, string Genre) FromText(params string?[] texts)
    {
        string text = " " + string.Join("  ", texts.Where(t => !string.IsNullOrWhiteSpace(t))).ToLowerInvariant() + " ";
        text = Regex.Replace(text, @"[^\p{L}\p{M}\p{N}&'\-]+", " ");
        string best = FavouriteMoods.Other;
        int bestScore = 0;
        foreach ((string mood, string[] words) in MoodWords)
        {
            int score = words.Sum(w => Count(text, w));
            if (score > bestScore)
            {
                best = mood;
                bestScore = score;
            }
        }

        string genre = "";
        int genreScore = 0;
        foreach ((string g, string[] words) in GenreWords)
        {
            int score = words.Sum(w => Count(text, w));
            if (score > genreScore)
            {
                genre = g;
                genreScore = score;
            }
        }

        return (best, genre);
    }

    /// <summary>Whole-word (or whole-phrase) occurrences, so "ram" does not match "program" and "rock" does not match "rocket".</summary>
    private static int Count(string text, string word)
    {
        int count = 0, at = 0;
        string needle = " " + word + " ";
        while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += word.Length + 1;
        }

        return count;
    }
}

/// <summary>Tags (such as "rock", "sad", "bollywood") for a song from an online source.</summary>
internal interface ITagSource
{
    Task<IReadOnlyList<string>> TagsAsync(string title, string artist, CancellationToken cancellationToken);
}

/// <summary>
/// MusicBrainz (open music database, free, no key). It asks for the recording and then for its artist's genres and tags, and only believes an answer whose
/// title and artist match the song strictly. MusicBrainz asks clients to send at most one request a second, so the two calls are spaced out.
/// </summary>
internal sealed class MusicBrainzTagSource : ITagSource
{
    private static readonly SemaphoreSlim Throttle = new(1, 1);
    private static DateTime s_last = DateTime.MinValue;
    private readonly HttpClient _http;
    private readonly TimeSpan _gap;

    public MusicBrainzTagSource(HttpClient http, TimeSpan? gap = null)
    {
        _http = http;
        _gap = gap ?? TimeSpan.FromMilliseconds(1100);
    }

    public async Task<IReadOnlyList<string>> TagsAsync(string title, string artist, CancellationToken ct)
    {
        string clean = TrackNames.CleanTitle(title);
        if (clean.Length == 0) return Array.Empty<string>();
        string query = $"recording:\"{clean.Replace("\"", "")}\"" + (artist.Length > 0 ? $" AND artist:\"{artist.Replace("\"", "")}\"" : "");
        string json = await GetAsync("https://musicbrainz.org/ws/2/recording/?fmt=json&limit=3&query=" + Uri.EscapeDataString(query), ct).ConfigureAwait(false);
        (IReadOnlyList<string> tags, string artistId) = ParseRecording(json, new TrackQuery(title, artist, "", 0));
        var all = new List<string>(tags);
        if (artistId.Length > 0)
        {
            string artistJson = await GetAsync($"https://musicbrainz.org/ws/2/artist/{Uri.EscapeDataString(artistId)}?fmt=json&inc=tags+genres", ct).ConfigureAwait(false);
            all.AddRange(ParseTags(artistJson));
        }

        return all.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The first recording that matches the song: its own tags and its artist's id. Nothing when no recording matches.</summary>
    internal static (IReadOnlyList<string> Tags, string ArtistId) ParseRecording(string json, TrackQuery asked)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("recordings", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return (Array.Empty<string>(), "");
            foreach (JsonElement r in list.EnumerateArray())
            {
                string title = r.TryGetProperty("title", out JsonElement t) ? t.GetString() ?? "" : "";
                string artist = "", id = "";
                if (r.TryGetProperty("artist-credit", out JsonElement credits) && credits.ValueKind == JsonValueKind.Array && credits.GetArrayLength() > 0)
                {
                    JsonElement c = credits[0];
                    artist = c.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                    if (c.TryGetProperty("artist", out JsonElement a) && a.TryGetProperty("id", out JsonElement aid)) id = aid.GetString() ?? "";
                }

                if (!MatchScorer.Score(asked, title, artist, "", 0).Accepted) continue;
                return (ParseTags(r), id);
            }
        }
        catch (JsonException)
        {
            // Unreadable answer: no tags.
        }

        return (Array.Empty<string>(), "");
    }

    internal static IReadOnlyList<string> ParseTags(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return ParseTags(doc.RootElement);
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    private static IReadOnlyList<string> ParseTags(JsonElement e)
    {
        var found = new List<(string Name, int Count)>();
        foreach (string key in new[] { "genres", "tags" })
        {
            if (!e.TryGetProperty(key, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array) continue;
            foreach (JsonElement tag in arr.EnumerateArray())
            {
                string name = tag.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                int count = tag.TryGetProperty("count", out JsonElement c) && c.TryGetInt32(out int v) ? v : 0;
                if (name.Length > 0) found.Add((name, count));
            }
        }

        return found.OrderByDescending(f => f.Count).Select(f => f.Name).Take(12).ToList();
    }

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        await Throttle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            TimeSpan wait = _gap - (DateTime.UtcNow - s_last);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
            using HttpResponseMessage response = await _http.GetAsync(url, ct).ConfigureAwait(false);
            s_last = DateTime.UtcNow;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Throttle.Release();
        }
    }
}
