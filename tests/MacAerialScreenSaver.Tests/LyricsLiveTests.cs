using System.IO;
using System.Text;
using MacAerialScreenSaver.Dynamic;
using Xunit;

namespace MacAerialScreenSaver.Tests;

/// <summary>
/// Real-network probe, run only by the CI "Live test" step (Category=Live). It asks the real lyrics services about a representative set of songs
/// (Hindi, Urdu, Punjabi, English; plain metadata and YouTube-style metadata) and WRITES A REPORT; it never fails because a song is missing,
/// since a service can be down or lack a song. Only counts and line numbers are reported, never lyrics text.
/// </summary>
public sealed class LyricsLiveTests
{
    private sealed record Song(string Language, string Title, string Artist, string Album, double Seconds);

    private static readonly Song[] Songs =
    {
        new("Hindi", "Tum Hi Ho", "Arijit Singh", "Aashiqui 2", 262),
        new("Hindi", "Tum Hi Ho (Full Video) | Aashiqui 2 | Aditya Roy Kapur, Shraddha Kapoor | Arijit Singh | T-Series", "T-Series", "", 0),
        new("Hindi", "Channa Mereya", "Arijit Singh", "Ae Dil Hai Mushkil", 289),
        new("Hindi", "Kun Faya Kun", "A. R. Rahman", "Rockstar", 0),
        new("Hindi", "Kal Ho Naa Ho", "Sonu Nigam", "Kal Ho Naa Ho", 0),
        new("Urdu", "Pasoori", "Ali Sethi", "", 0),
        new("Urdu", "Zaroori Tha", "Rahat Fateh Ali Khan", "", 0),
        new("Urdu", "Aaj Jane Ki Zid Na Karo", "Farida Khanum", "", 0),
        new("Urdu", "Tajdar-e-Haram", "Atif Aslam", "", 0),
        new("Punjabi", "Brown Munde", "AP Dhillon", "", 0),
        new("Punjabi", "Excuses", "AP Dhillon", "", 0),
        new("Punjabi", "Lover", "Diljit Dosanjh", "", 0),
        new("Punjabi", "295", "Sidhu Moose Wala", "", 0),
        new("English", "Blinding Lights", "The Weeknd", "After Hours", 200),
        new("English", "Shape of You", "Ed Sheeran", "", 0),
        new("English", "Bohemian Rhapsody", "Queen", "", 0),
        new("English", "Rick Astley - Never Gonna Give You Up (Official Video)", "Rick Astley", "", 0),
    };

    [Fact]
    [Trait("Category", "Live")]
    public async Task ReportWhichRealSongsTheLyricsSourcesFind()
    {
        var report = new StringBuilder();
        report.AppendLine("LYRICS LIVE PROBE (LRCLIB; Musixmatch not included: it needs the user's own key)");
        report.AppendLine("Language | Found | Source | Confidence | Sync | Lines | Title");
        var found = new Dictionary<string, (int Found, int Total)>();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var chain = new ChainProvider(() => new ILyricsProvider[] { new LrclibProvider(LrclibProvider.CreateClient()) });
        foreach (Song song in Songs)
        {
            LyricsLookup r;
            try
            {
                r = await chain.FindAsync(new TrackQuery(song.Title, song.Artist, song.Album, song.Seconds), cts.Token);
            }
            catch (Exception ex)
            {
                report.AppendLine($"{song.Language} | ERROR {ex.GetType().Name} | | | | | {Short(song.Title)}");
                continue;
            }

            bool ok = r.Status == LyricsStatus.Found;
            found.TryGetValue(song.Language, out var c);
            found[song.Language] = (c.Found + (ok ? 1 : 0), c.Total + 1);
            int plainLines = string.IsNullOrWhiteSpace(r.Plain) ? 0 : r.Plain.Split('\n').Length;
            report.AppendLine($"{song.Language} | {r.Status} | {r.Source} | {r.Confidence} | {(r.Synced.Count > 0 ? (r.SyncTrusted ? "synced" : "synced-untrusted") : "plain")} | {Math.Max(r.Synced.Count, plainLines)} | {Short(song.Title)} / {song.Artist}"
                + (r.Status == LyricsStatus.NotFound && r.Possible is { Count: > 0 } ? $" | possible matches: {r.Possible.Count}" : ""));
        }

        report.AppendLine();
        report.AppendLine("CHARTLYRICS ALONE (free, no key; plain lyrics only)");
        var chartOnly = new ChartLyricsProvider(new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) });
        int chartFound = 0;
        foreach (Song song in Songs)
        {
            try
            {
                LyricsLookup r = await chartOnly.FindAsync(new TrackQuery(song.Title, song.Artist, song.Album, song.Seconds), cts.Token);
                if (r.Status == LyricsStatus.Found) chartFound++;
                int lines = string.IsNullOrWhiteSpace(r.Plain) ? 0 : r.Plain.Split('\n').Length;
                report.AppendLine($"{song.Language} | {r.Status} | {r.Confidence} | {lines} | {Short(song.Title)} / {song.Artist}" + (r.Status == LyricsStatus.Error ? " | " + r.Message : ""));
            }
            catch (Exception ex)
            {
                report.AppendLine($"{song.Language} | ERROR {ex.GetType().Name} | {Short(song.Title)}");
            }
        }

        report.AppendLine($"ChartLyrics: {chartFound} of {Songs.Length} found");
        // Raw look at one real answer (structure only, never the lyric text) so a mismatch with the parser can be seen.
        try
        {
            using var raw = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            raw.DefaultRequestHeaders.UserAgent.ParseAdd("AeroScape-test/1.0");
            using System.Net.Http.HttpResponseMessage resp = await raw.GetAsync(ChartLyricsProvider.BaseUrl + "/SearchLyricDirect?artist=Queen&song=Bohemian%20Rhapsody", cts.Token);
            string body = await resp.Content.ReadAsStringAsync(cts.Token);
            report.AppendLine($"ChartLyrics raw: HTTP {(int)resp.StatusCode}, type {resp.Content.Headers.ContentType}, {body.Length} chars");
            if (body.TrimStart().StartsWith("<?xml", StringComparison.Ordinal) || body.TrimStart().StartsWith("<Get", StringComparison.Ordinal))
            {
                var doc = System.Xml.Linq.XDocument.Parse(body);
                foreach (System.Xml.Linq.XElement e in doc.Root!.Elements())
                    report.AppendLine($"  <{e.Name.LocalName}> {(e.Name.LocalName == "Lyric" ? e.Value.Length + " chars" : e.Value.Length > 60 ? e.Value[..60] : e.Value)}");
            }
            else
            {
                report.AppendLine("  start: " + body[..Math.Min(200, body.Length)].Replace("\n", " "));
            }
        }
        catch (Exception ex)
        {
            report.AppendLine("ChartLyrics raw: " + ex.GetType().Name + " " + ex.Message);
        }

        report.AppendLine();
        foreach (var kv in found) report.AppendLine($"{kv.Key}: {kv.Value.Found} of {kv.Value.Total} found");
        string dir = Environment.GetEnvironmentVariable("MAS_LIVE_DIR") ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "7-lyrics-live.txt"), report.ToString());
        Assert.True(true);
    }

    private static string Short(string s) => s.Length <= 60 ? s : s[..57] + "...";
}
