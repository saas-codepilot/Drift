using System.Net.Http;
using System.Windows.Media;
using Drift.Dynamic;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

/// <summary>
/// Regression tests for "lyrics appear but do not follow the song". The lyric text below is a SYNTHETIC placeholder for the song "Paar Chanaa De"
/// (the real lyrics are not stored in this repository); it reproduces the shape of the real case: timestamped LRC from LRCLIB, and a playing session
/// (a browser tab) whose length is unknown or differs from the catalogue recording.
/// </summary>
[Collection("LyricsTiming")]
public class LyricsSyncRegressionTests
{
    private const string Lrc = "[00:12.50] line one (synthetic)\n[00:20.00] line two (synthetic)\n[00:31.250] line three (synthetic)\n[01:05.00] line four (synthetic)";
    private static readonly TrackQuery Known = new("Paar Chanaa De", "Coke Studio", "Coke Studio", 240);
    private static readonly TrackQuery Unknown = new("Paar Chanaa De", "Coke Studio", "Coke Studio", 0);

    private static LrclibProvider Make(double recordSeconds, out FakeHttp http)
    {
        string rec = FakeHttp.Record("Paar Chanaa De", "Coke Studio", recordSeconds, "plain one\nplain two", Lrc);
        // With no known length LRCLIB is asked to search (a list); with one it is asked for the exact track.
        var h = new FakeHttp { Respond = u => FakeHttp.Json(u.AbsolutePath.EndsWith("search", StringComparison.Ordinal) ? "[" + rec + "]" : rec) };
        http = h;
        return new LrclibProvider(new HttpClient(h));
    }

    // ---- timestamp parsing ----

    [Fact]
    public void Parser_ReadsMinutesSecondsAndFractions()
    {
        var lines = LrcParser.Parse(Lrc);
        Assert.Equal(4, lines.Count);
        Assert.Equal(TimeSpan.FromSeconds(12.5), lines[0].Time);
        Assert.Equal(TimeSpan.FromSeconds(31.25), lines[2].Time);
        Assert.Equal(TimeSpan.FromSeconds(65), lines[3].Time);
    }

    [Fact]
    public void Parser_SortsOutOfOrderLines_AndExpandsRepeatedStamps()
    {
        var lines = LrcParser.Parse("[00:30.00] later\n[00:05.00][00:50.00] chorus\n[00:10.00] middle");
        Assert.Equal(new[] { "chorus", "middle", "later", "chorus" }, lines.Select(l => l.Text));
        Assert.Equal(new[] { 5.0, 10.0, 30.0, 50.0 }, lines.Select(l => l.Time.TotalSeconds));
    }

    [Fact]
    public void IndexAt_IsBeforeTheFirstLine_ThenFollowsEachLine()
    {
        var lines = LrcParser.Parse(Lrc);
        Assert.Equal(-1, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(5)));
        Assert.Equal(0, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(12.5)));
        Assert.Equal(1, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(25)));
        Assert.Equal(2, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(60)));
        Assert.Equal(3, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(500)));
    }

    // ---- provider: when the timestamps may be followed (the root cause) ----

    [Fact]
    public async Task PaarChanaaDe_UnknownPlayingLength_StillFollowsTheTimestamps()
    {
        LyricsLookup r = await Make(240, out _).FindAsync(Unknown, CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.True(r.SyncTrusted);
        Assert.Equal(4, r.Synced.Count);
    }

    [Fact]
    public async Task PaarChanaaDe_MatchingLength_FollowsTheTimestamps()
    {
        LyricsLookup r = await Make(241, out _).FindAsync(Known, CancellationToken.None);
        Assert.True(r.SyncTrusted);
        Assert.Equal(4, r.Synced.Count);
    }

    [Fact]
    public async Task PaarChanaaDe_ADifferentRecording_IsPlainTextOnly_NeverFakeSynced()
    {
        LyricsLookup r = await Make(262, out _).FindAsync(Known, CancellationToken.None);
        Assert.False(r.SyncTrusted);
        Assert.Empty(r.Synced);
        Assert.Contains("plain one", r.Plain);
    }

    [Theory]
    [InlineData(0, 240, true)]
    [InlineData(240, 0, true)]
    [InlineData(240, 243, true)]
    [InlineData(240, 244, false)]
    [InlineData(240, 236, false)]
    public void TimestampsFit_OnlyWhenTheLengthsAreUnknownOrClose(double playing, double record, bool expected) =>
        Assert.Equal(expected, LrclibProvider.TimestampsFit(playing, record));

    // ---- the live line follows the actual playback position ----

    private static MediaSessionInfo Track(string title = "Paar Chanaa De") =>
        DynamicFixtures.Session("Chrome.exe", title, durationSeconds: 240) with { Artist = "Coke Studio" };

    private static LyricsState Synced(MediaSessionInfo t) =>
        new(LyricsStatus.Found, LyricsService.KeyFor(t), LrcParser.Parse(Lrc), "", "", "LRCLIB");

    private static IslandView View(Func<MediaSessionInfo, LyricsState> source) =>
        new(new IslandSettings(), (_, _) => Task.CompletedTask, _ => { }) { Expanded = false, LyricsSource = source };

    private static string Line(IslandView v, MediaSessionInfo t, DateTime now)
    {
        v.Update(new[] { t }, t, now, false);
        return v.TitleText;
    }

    [Fact]
    public void ThePlayingLine_AdvancesEachTick_WithoutANewSessionSnapshot()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track() with { Position = TimeSpan.FromSeconds(10), Status = MediaStatus.Playing };
            DateTime t0 = t.PositionAtUtc;
            IslandView v = View(Synced);
            Assert.Equal("Paar Chanaa De", Line(v, t, t0));                       // before the first line: the title
            Assert.Equal("line one (synthetic)", Line(v, t, t0.AddSeconds(3)));   // 13 s
            Assert.Equal("line two (synthetic)", Line(v, t, t0.AddSeconds(11)));  // 21 s
            Assert.Equal("line three (synthetic)", Line(v, t, t0.AddSeconds(22))); // 32 s
        });
    }

    [Fact]
    public void Pause_FreezesTheLine_AndResumeContinuesFromThePausedPosition()
    {
        DynamicFixtures.Sta(() =>
        {
            DateTime t0 = DateTime.UtcNow;
            MediaSessionInfo playing = Track() with { Position = TimeSpan.FromSeconds(15), PositionAtUtc = t0, Status = MediaStatus.Playing };
            MediaSessionInfo paused = playing with { Status = MediaStatus.Paused };
            IslandView v = View(Synced);
            Assert.Equal("line one (synthetic)", Line(v, playing, t0.AddSeconds(1)));
            Assert.Equal("line one (synthetic)", Line(v, paused, t0.AddSeconds(60))); // a minute of wall time passes while paused
            MediaSessionInfo resumed = paused with { Status = MediaStatus.Playing, PositionAtUtc = t0.AddSeconds(60) };
            Assert.Equal("line one (synthetic)", Line(v, resumed, t0.AddSeconds(60)));
            Assert.Equal("line two (synthetic)", Line(v, resumed, t0.AddSeconds(66)));  // 15 + 6 = 21 s
        });
    }

    [Fact]
    public void Seek_MovesTheLineForwardAndBackward()
    {
        DynamicFixtures.Sta(() =>
        {
            DateTime t0 = DateTime.UtcNow;
            MediaSessionInfo t = Track() with { Position = TimeSpan.FromSeconds(22), PositionAtUtc = t0, Status = MediaStatus.Playing };
            IslandView v = View(Synced);
            Assert.Equal("line two (synthetic)", Line(v, t, t0));
            Assert.Equal("line four (synthetic)", Line(v, t with { Position = TimeSpan.FromSeconds(70), PositionAtUtc = t0.AddSeconds(1) }, t0.AddSeconds(1)));
            Assert.Equal("line one (synthetic)", Line(v, t with { Position = TimeSpan.FromSeconds(14), PositionAtUtc = t0.AddSeconds(2) }, t0.AddSeconds(2)));
            Assert.Equal("Paar Chanaa De", Line(v, t with { Position = TimeSpan.FromSeconds(1), PositionAtUtc = t0.AddSeconds(3) }, t0.AddSeconds(3)));
        });
    }

    [Fact]
    public void TrackChange_NeverShowsTheOldTracksLines()
    {
        DynamicFixtures.Sta(() =>
        {
            DateTime t0 = DateTime.UtcNow;
            MediaSessionInfo first = Track() with { Position = TimeSpan.FromSeconds(25), PositionAtUtc = t0, Status = MediaStatus.Playing };
            MediaSessionInfo second = Track("Another Song") with { Position = TimeSpan.FromSeconds(25), PositionAtUtc = t0, Status = MediaStatus.Playing };
            string firstKey = LyricsService.KeyFor(first);
            IslandView v = View(s => LyricsService.KeyFor(s) == firstKey ? Synced(first) : LyricsState.Of(LyricsStatus.Loading, LyricsService.KeyFor(s)));
            Assert.Equal("line two (synthetic)", Line(v, first, t0));
            Assert.Equal("Another Song", Line(v, second, t0.AddSeconds(1)));
            Assert.Equal("line two (synthetic)", Line(v, first, t0.AddSeconds(2)));
        });
    }

    // ---- the panel: synced follows, plain never pretends ----

    [Fact]
    public void Panel_SyncedFollowsPosition_BackAndForth_AndPauseKeepsTheLine()
    {
        DynamicFixtures.Sta(() =>
        {
            var p = new LyricsPanel(Brushes.White, Brushes.Gray);
            LyricsState state = Synced(Track());
            string key = state.Key;
            p.Show(state, key, TimeSpan.FromSeconds(21));
            Assert.Equal("line two (synthetic)", p.CurrentLine);
            p.Show(state, key, TimeSpan.FromSeconds(21)); // paused: same position again, no change
            Assert.Equal("line two (synthetic)", p.CurrentLine);
            p.Show(state, key, TimeSpan.FromSeconds(33));
            Assert.Equal("line three (synthetic)", p.CurrentLine);
            p.Show(state, key, TimeSpan.FromSeconds(13)); // seek back
            Assert.Equal("line one (synthetic)", p.CurrentLine);
        });
    }

    [Fact]
    public void Panel_PlainOnlyLyrics_AreUnsynced_AndTheLineNeverChangesWithPosition()
    {
        DynamicFixtures.Sta(() =>
        {
            var p = new LyricsPanel(Brushes.White, Brushes.Gray);
            var plain = new LyricsState(LyricsStatus.Found, "k", Array.Empty<LyricLine>(), "plain one\nplain two", "", "LRCLIB");
            p.Show(plain, "k", TimeSpan.FromSeconds(5));
            Assert.Equal("plain", p.Mode);
            string before = p.PlainText;
            p.Show(plain, "k", TimeSpan.FromSeconds(120));
            Assert.Equal("plain", p.Mode);
            Assert.Equal(before, p.PlainText);
        });
    }
}
