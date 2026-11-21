using System.Text;
using System.Text.RegularExpressions;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>Edit distance based similarity of two short strings, 0 (nothing alike) to 1 (identical).</summary>
internal static class TextSimilarity
{
    public static double Ratio(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1;
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        int[] prev = new int[b.Length + 1];
        int[] cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            (prev, cur) = (cur, prev);
        }

        return 1.0 - (double)prev[b.Length] / Math.Max(a.Length, b.Length);
    }
}

/// <summary>YouTube channels that publish music under their own name; their name is the uploader, not the artist.</summary>
internal static class ChannelNames
{
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "tseries", "tseriesbhaktisagar", "sonymusicindia", "sonymusicsouth", "zeemusiccompany", "zeemusic", "saregama", "saregamamusic", "tipsofficial", "tipsmusic",
        "speedrecords", "timesmusic", "yrf", "yashrajfilms", "erosnowmusic", "lahari", "laharimusic", "venusworldwide", "aditya", "adityamusic", "think music", "thinkmusicindia",
        "vevo", "genius", "lyrical", "lyrics", "spotify", "youtubemusic",
    };

    private static readonly string[] Suffixes = { "records", "music", "musicindia", "entertainment", "films", "studios", "company", "label", "vevo", "official", "tv" };

    public static bool IsChannel(string? artist)
    {
        string k = Compact(artist);
        if (k.Length == 0) return false;
        if (Known.Contains(k)) return true;
        foreach (string suffix in Suffixes)
        {
            if (k.Length > suffix.Length + 2 && k.EndsWith(suffix, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    private static string Compact(string? s)
    {
        var sb = new StringBuilder();
        foreach (char c in (s ?? "").ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }

        return sb.ToString();
    }
}

/// <summary>How sure we are that a lyrics record is the song that is playing.</summary>
internal sealed record MatchScore(int Score, double TitleSimilarity, bool ArtistKnown, bool ArtistMatches, bool Accepted, bool Possible);

/// <summary>
/// The confidence score that stops lyrics of the wrong song from being shown. Title (60 points, only when at least 85% alike), artist (30), length
/// (10, or a neutral 4 when unknown) and album (4). A record is shown only with a score of 80 or more, a title at least 88% alike and a matching artist.
/// When the artist is unknown (a video uploaded by a label channel) a record needs a practically identical title and a length within 5 seconds.
/// A near miss is offered as a "possible match" for the user to confirm instead of being shown.
/// </summary>
internal static class MatchScorer
{
    public const int AcceptScore = 80;

    public static MatchScore Score(TrackQuery asked, string title, string artist, string album, double duration)
    {
        double titleSim = TrackNames.TitleSimilarity(asked.Title, title);
        bool artistKnown = asked.Artist.Trim().Length > 0;
        bool artistOk = artistKnown && TrackNames.ArtistsMatch(asked.Artist, artist);
        // The video title names the artist somewhere ("... | Arijit Singh | T-Series"): that confirms a result whose artist is that name.
        bool inContext = !artistOk && titleSim >= 0.88 && TrackNames.ArtistInContext(artist, asked.Context);
        artistOk |= inContext;
        double gap = asked.DurationSeconds > 0 && duration > 0 ? Math.Abs(duration - asked.DurationSeconds) : -1;
        int durationPoints = gap < 0 ? 4 : gap <= 3 ? 10 : gap <= 8 ? 6 : gap <= 20 ? 2 : 0;
        int titlePoints = titleSim >= 0.85 ? (int)Math.Round(60 * titleSim) : 0;
        int artistPoints = artistOk ? 30 : 0;
        int albumPoints = asked.Album.Length > 0 && album.Length > 0 && TrackNames.TitleKey(asked.Album) == TrackNames.TitleKey(album) ? 4 : 0;
        int score = Math.Min(100, titlePoints + artistPoints + durationPoints + albumPoints);

        bool accepted = artistKnown || inContext
            ? titleSim >= 0.88 && artistOk && score >= AcceptScore
            : titleSim >= 0.97 && gap >= 0 && gap <= 5;
        bool possible = !accepted && titleSim >= 0.85 && (artistOk || !(artistKnown || inContext) || (gap >= 0 && gap <= 5));
        return new MatchScore(score, titleSim, artistKnown || inContext, artistOk, accepted, possible);
    }
}
