using System.Windows;
using Drift.Dynamic;
using Xunit;

namespace Drift.Tests;

[Collection("LyricsTiming")]
public class CompactLyricsTests
{
    private static MediaSessionInfo Track() => DynamicFixtures.Session("Spotify.exe", "Midnight Drive") with { Artist = "Someone" };

    private static LyricsState Synced(MediaSessionInfo t, params (double Seconds, string Text)[] lines) =>
        new(LyricsStatus.Found, LyricsService.KeyFor(t), lines.Select(l => new LyricLine(TimeSpan.FromSeconds(l.Seconds), l.Text)).ToList(), "", "", "LRCLIB");

    private static IslandView Build(IslandSettings s, Func<MediaSessionInfo, LyricsState> source, bool expanded = false) =>
        new(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded, LyricsSource = source };

    [Fact]
    public void CollapsedIsland_ShowsTheCurrentLine_InPlaceOfTheTitle()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track(); // position 30 s
            var v = Build(new IslandSettings(), _ => Synced(t, (0, "first"), (20, "the line at thirty"), (45, "later")));
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("the line at thirty", v.TitleText);
        });
    }

    [Fact]
    public void TheTitleReturns_WhenThereIsNoSyncedLine()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            string key = LyricsService.KeyFor(t);
            foreach (LyricsState state in new[]
            {
                LyricsState.Of(LyricsStatus.Loading, key),
                LyricsState.Of(LyricsStatus.NotFound, key),
                new LyricsState(LyricsStatus.Found, key, Array.Empty<LyricLine>(), "plain words only", ""),
                Synced(t, (50, "starts after the current position")),
                Synced(t, (0, "  ")),
            })
            {
                var v = Build(new IslandSettings(), _ => state);
                v.Update(new[] { t }, t, t.PositionAtUtc, false);
                Assert.Equal("Midnight Drive", v.TitleText);
            }
        });
    }

    [Fact]
    public void TheOptionAndLyricsSwitches_KeepTheTitle()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            foreach (var s in new[] { new IslandSettings { LyricsInCompact = false }, new IslandSettings { ShowLyrics = false } })
            {
                var v = Build(s, _ => Synced(t, (0, "a line")));
                v.Update(new[] { t }, t, t.PositionAtUtc, false);
                Assert.Equal("Midnight Drive", v.TitleText);
            }
        });
    }

    [Fact]
    public void TheExpandedIsland_KeepsTheTitle_AndShowsTheLinesInThePanel()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            var v = Build(new IslandSettings(), _ => Synced(t, (0, "a line")), expanded: true);
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("Midnight Drive", v.TitleText);
        });
    }

    [Fact]
    public void ASample_AndAnotherTracksLyrics_NeverReplaceTheTitle()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            MediaSessionInfo other = DynamicFixtures.Session("Spotify.exe", "Other Song");
            var v = Build(new IslandSettings(), _ => Synced(other, (0, "belongs to another song")));
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("Midnight Drive", v.TitleText);
            MediaSessionInfo sample = IslandSample.Create(DateTime.UtcNow);
            var w = Build(new IslandSettings(), _ => Synced(sample, (0, "never for a sample")));
            w.Update(new[] { sample }, sample, DateTime.UtcNow, true);
            Assert.Equal(sample.Display, w.TitleText);
        });
    }

    [Fact]
    public void TheLineFollowsThePosition_AndTheChosenScript()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            var s = new IslandSettings { LyricsDisplay = "roman" };
            var v = Build(s, _ => Synced(t, (0, "तुम हो"), (40, "दूसरी")));
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("tum ho", v.TitleText.ToLowerInvariant().Replace("  ", " ").Trim());
            v.Update(new[] { t }, t, t.PositionAtUtc.AddSeconds(15), false); // 45 s: the second line
            Assert.NotEqual("tum ho", v.TitleText.ToLowerInvariant());
            Assert.NotEqual("Midnight Drive", v.TitleText);
        });
    }

    [Fact]
    public void ALongLine_DoesNotWidenTheCollapsedIsland()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            double Width(string line)
            {
                var v = Build(new IslandSettings(), _ => Synced(t, (0, line)));
                v.Update(new[] { t }, t, t.PositionAtUtc, false);
                v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return v.DesiredSize.Width;
            }

            Assert.Equal(Width("short"), Width(new string('w', 300)), 1);
        });
    }
}

[Collection("LyricsTiming")]
public class SearchingNeverHangsTests
{
    private static MediaSessionInfo Track(string title = "Some Song") => DynamicFixtures.Session("Spotify.exe", title) with { Artist = "Someone" };

    [Fact]
    public async Task ASearchThatNeverAnswers_BecomesARetryableError()
    {
        TimeSpan old = LyricsService.SearchDeadline;
        LyricsService.SearchDeadline = TimeSpan.FromMilliseconds(150);
        try
        {
            var provider = new FakeLyricsProvider { Handler = async (_, c) => { await Task.Delay(Timeout.Infinite, c); return LyricsLookup.NotFound(); } };
            var service = new LyricsService(provider);
            MediaSessionInfo t = Track();
            Assert.Equal(LyricsStatus.Loading, service.Request(t, true, DateTime.UtcNow).Status);
            LyricsState state = service.Request(t, true, DateTime.UtcNow);
            for (int i = 0; i < 200 && state.Status == LyricsStatus.Loading; i++)
            {
                await Task.Delay(20);
                state = service.Request(t, true, DateTime.UtcNow);
            }

            Assert.Equal(LyricsStatus.Error, state.Status);
            Assert.Contains("too long", state.Message);
        }
        finally
        {
            LyricsService.SearchDeadline = old;
        }
    }

    [Fact]
    public async Task NotFound_IsAskedAgainLater_AndAFindingIsThenShown()
    {
        TimeSpan old = LyricsService.NotFoundRetry;
        LyricsService.NotFoundRetry = TimeSpan.FromMilliseconds(500); // long enough that a slow machine cannot skip past the NotFound state between two polls
        try
        {
            int calls = 0;
            var provider = new FakeLyricsProvider
            {
                Handler = (_, _) => Task.FromResult(++calls == 1 ? LyricsLookup.NotFound() : FakeLyricsProvider.Found("now there are words")),
            };
            var service = new LyricsService(provider);
            MediaSessionInfo t = Track();
            LyricsState state = service.Request(t, true, DateTime.UtcNow);
            for (int i = 0; i < 200 && state.Status != LyricsStatus.NotFound; i++) { await Task.Delay(10); state = service.Request(t, true, DateTime.UtcNow); }
            Assert.Equal(LyricsStatus.NotFound, state.Status);
            await Task.Delay(120);
            for (int i = 0; i < 600 && state.Status != LyricsStatus.Found; i++) { await Task.Delay(10); state = service.Request(t, true, DateTime.UtcNow.AddSeconds(i)); }
            Assert.Equal(LyricsStatus.Found, state.Status);
            Assert.Equal(2, calls);
        }
        finally
        {
            LyricsService.NotFoundRetry = old;
        }
    }
}
