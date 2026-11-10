using System.IO;
using System.Text.Json;
using System.Windows;
using MacAerialScreenSaver.Library;
using MacAerialScreenSaver.Playback;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class TransitionTests
{
    [Fact]
    public void EveryStyleHasAnIdNameAndDescription_AndUnknownIdsBecomeCrossfade()
    {
        Assert.Equal(6, TransitionStyles.All.Count);
        Assert.All(TransitionStyles.All, s => Assert.False(string.IsNullOrWhiteSpace(s.Name + s.Description)));
        Assert.Equal(TransitionStyles.Crossfade, TransitionStyles.Normalize(null));
        Assert.Equal(TransitionStyles.Crossfade, TransitionStyles.Normalize("spin"));
        Assert.Equal(TransitionStyles.FadeBlack, TransitionStyles.Normalize(" FadeBlack "));
    }

    [Theory]
    [InlineData(TransitionStyles.Crossfade, true)]
    [InlineData(TransitionStyles.Dissolve, true)]
    [InlineData(TransitionStyles.DimOverlay, true)]
    [InlineData(TransitionStyles.FadeBlack, false)]
    [InlineData(TransitionStyles.DipBlack, false)]
    public void PlansHaveTheRightShape(string style, bool overlap)
    {
        TransitionPlan p = TransitionStyles.Plan(style, 2);
        Assert.Equal(overlap, p.Overlap);
        Assert.False(p.IsCut);
        Assert.True(p.TotalSeconds > 0);
        Assert.True(p.LeadSeconds > 0);
        if (!overlap)
        {
            Assert.Equal(p.OutSeconds + p.HoldSeconds + p.InSeconds, p.TotalSeconds, 6);
        }
    }

    [Theory]
    [InlineData(TransitionStyles.Crossfade, 0)]
    [InlineData(TransitionStyles.FadeBlack, 0.01)]
    [InlineData(TransitionStyles.Cut, 5)]
    [InlineData(TransitionStyles.Dissolve, double.NaN)]
    public void ZeroLengthCutsAndNaNAreHandledAsAPlainCut(string style, double seconds)
    {
        TransitionPlan p = TransitionStyles.Plan(style, seconds);
        Assert.True(p.IsCut);
        Assert.Equal(0, p.TotalSeconds);
    }

    [Fact]
    public void LengthIsClamped_AndDissolveIsLongerAndSofterThanCrossfade()
    {
        Assert.Equal(8, TransitionStyles.Plan(TransitionStyles.Crossfade, 500).InSeconds);
        TransitionPlan cross = TransitionStyles.Plan(TransitionStyles.Crossfade, 2);
        TransitionPlan dissolve = TransitionStyles.Plan(TransitionStyles.Dissolve, 2);
        Assert.True(dissolve.InSeconds > cross.InSeconds);
        Assert.NotEqual(cross.Ease, dissolve.Ease);
        Assert.True(TransitionStyles.Plan(TransitionStyles.DipBlack, 4).HoldSeconds > 0);
        Assert.Equal(0, TransitionStyles.Plan(TransitionStyles.FadeBlack, 4).HoldSeconds);
        Assert.True(TransitionStyles.Plan(TransitionStyles.DimOverlay, 2).OverlayPeak > 0);
    }

    [Theory]
    [InlineData(TransitionStyles.Crossfade)]
    [InlineData(TransitionStyles.Dissolve)]
    [InlineData(TransitionStyles.DimOverlay)]
    public void OverlappingStyles_NeverShowLessThanOnePicture_SoThereIsNoBlackFlash(string style)
    {
        TransitionPlan p = TransitionStyles.Plan(style, 3);
        for (double t = -0.5; t <= p.TotalSeconds + 0.5; t += 0.05)
        {
            (double o, double n, double veil) = TransitionTimeline.At(p, t);
            Assert.True(o + n >= 0.999, $"{style} at {t:0.00}s: old {o:0.00} new {n:0.00}");
            Assert.InRange(veil, 0, 0.51);
        }

        Assert.Equal((1d, 0d), (TransitionTimeline.At(p, -1).Old, TransitionTimeline.At(p, -1).New));
        Assert.Equal(1d, TransitionTimeline.At(p, p.TotalSeconds + 1).New, 6);
    }

    [Theory]
    [InlineData(TransitionStyles.FadeBlack)]
    [InlineData(TransitionStyles.DipBlack)]
    public void ThroughBlackStyles_NeverShowTwoPicturesAtOnce_AndGoDarkInBetween(string style)
    {
        TransitionPlan p = TransitionStyles.Plan(style, 3);
        bool sawDark = false;
        for (double t = -0.5; t <= p.TotalSeconds + 0.5; t += 0.02)
        {
            (double o, double n, _) = TransitionTimeline.At(p, t);
            Assert.True(Math.Min(o, n) < 0.001, $"{style} at {t:0.00}s shows both pictures");
            sawDark |= o + n < 0.05;
        }

        Assert.True(sawDark);
        Assert.Equal(1d, TransitionTimeline.At(p, p.TotalSeconds + 1).New, 6);
    }

    [Fact]
    public void CutSwitchesInstantly()
    {
        TransitionPlan p = TransitionStyles.Plan(TransitionStyles.Cut, 3);
        Assert.Equal((1d, 0d, 0d), TransitionTimeline.At(p, -0.1));
        Assert.Equal((0d, 1d, 0d), TransitionTimeline.At(p, 0.0));
    }

    [Fact]
    public void Preview_StartsOnTheOldPicture_AndPlaysWithATimer()
    {
        RunSta(() =>
        {
            var preview = new TransitionPreview();
            Assert.Equal((1d, 0d, 0d), preview.Current);
            preview.Play(TransitionStyles.FadeBlack, 2);
            Assert.True(preview.IsPlaying);
            Assert.Equal((1d, 0d, 0d), preview.Current); // starts with a short rest on the old picture
        });
    }

    internal static void RunSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); } catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException("WPF test failed: " + error);
    }
}

public sealed class SequencingTests
{
    private static string[] Ids(int n) => Enumerable.Range(0, n).Select(i => "v" + i).ToArray();

    private static List<int> Pass(PlaybackSequencer s, int count)
    {
        var list = new List<int>();
        for (int i = 0; i < count; i++) list.Add(s.Next());
        return list;
    }

    [Fact]
    public void OrderNames_FallBackToTheOldShuffleSetting()
    {
        Assert.Equal(PlayOrders.Smart, PlayOrders.Normalize("", true));
        Assert.Equal(PlayOrders.Sequential, PlayOrders.Normalize(null, false));
        Assert.Equal(PlayOrders.Random, PlayOrders.Normalize("RANDOM", false));
        Assert.Equal(PlayOrders.Sequential, PlayOrders.Normalize("nonsense", false));
    }

    [Fact]
    public void Sequential_FollowsThePlaylistAndStartsAgain()
    {
        var s = new PlaybackSequencer(Ids(3), PlayOrders.Sequential);
        Assert.Equal(new[] { 0, 1, 2, 0, 1, 2, 0 }, Pass(s, 7));
    }

    [Theory]
    [InlineData(PlayOrders.Smart)]
    [InlineData(PlayOrders.Random)]
    public void Shuffle_PlaysEveryVideoOncePerPass_AndNeverTheSameOneTwiceInARow(string order)
    {
        for (int seed = 0; seed < 60; seed++)
        {
            var s = new PlaybackSequencer(Ids(6), order, new Random(seed));
            List<int> played = Pass(s, 6 * 5);
            for (int pass = 0; pass < 5; pass++)
            {
                Assert.Equal(Enumerable.Range(0, 6), played.Skip(pass * 6).Take(6).OrderBy(x => x));
            }

            for (int i = 1; i < played.Count; i++) Assert.NotEqual(played[i - 1], played[i]);
        }
    }

    [Fact]
    public void SmartShuffle_PutsRecentlyPlayedVideosLast_AlsoAcrossSessions()
    {
        string[] ids = Ids(8);
        var recent = new[] { "v1", "v2", "v3", "v4" }; // oldest first; the last four count as recent
        for (int seed = 0; seed < 100; seed++)
        {
            int[] order = SmartShuffle.Order(ids, recent, null, new Random(seed));
            Assert.Equal(Enumerable.Range(0, 8), order.OrderBy(x => x));
            string[] first = order.Take(4).Select(i => ids[i]).ToArray();
            Assert.DoesNotContain(first, id => recent.Contains(id)); // fresh videos first
            Assert.Equal(new[] { "v1", "v2", "v3", "v4" }, order.Skip(4).Select(i => ids[i])); // then the recent ones, oldest first
        }
    }

    [Fact]
    public void SmartShuffle_OnlyTheNewestHalfCounts_SoShortPlaylistsAreNotAFixedRotation()
    {
        string[] ids = Ids(4);
        var recent = new[] { "v0", "v1", "v2", "v3" };
        var firsts = new HashSet<string>();
        for (int seed = 0; seed < 100; seed++) firsts.Add(ids[SmartShuffle.Order(ids, recent, null, new Random(seed))[0]]);
        Assert.Equal(new[] { "v0", "v1" }, firsts.OrderBy(x => x)); // only v2 and v3 count as recent
    }

    [Fact]
    public void SmartShuffle_HandlesEmptyAndSingleVideoPlaylists()
    {
        Assert.Empty(SmartShuffle.Order(Array.Empty<string>(), Array.Empty<string>(), null, new Random(1)));
        Assert.Equal(new[] { 0 }, SmartShuffle.Order(new[] { "only" }, new[] { "only" }, "only", new Random(1)));
        var s = new PlaybackSequencer(new[] { "only" }, PlayOrders.Smart);
        Assert.Equal(new[] { 0, 0, 0 }, Pass(s, 3));
        Assert.Equal(-1, new PlaybackSequencer(Array.Empty<string>(), PlayOrders.Smart).Next());
    }

    [Fact]
    public void UnusableVideosAreSkipped_AndWhenNoneWorkTheAnswerIsMinusOne()
    {
        var s = new PlaybackSequencer(Ids(4), PlayOrders.Sequential);
        Assert.Equal(new[] { 1, 3, 1, 3 }, Pass2(s, i => i % 2 == 1, 4));
        var none = new PlaybackSequencer(Ids(4), PlayOrders.Smart, new Random(3));
        Assert.Equal(-1, none.Next(_ => false));
    }

    private static List<int> Pass2(PlaybackSequencer s, Func<int, bool> usable, int count)
    {
        var l = new List<int>();
        for (int i = 0; i < count; i++) l.Add(s.Next(usable));
        return l;
    }

    [Fact]
    public void SmartShuffleReadsTheHistoryAtEachNewPass()
    {
        var history = new List<string>();
        var s = new PlaybackSequencer(Ids(6), PlayOrders.Smart, new Random(5), () => history.ToList());
        List<int> first = Pass(s, 6);
        history.AddRange(first.Select(i => "v" + i)); // what was played is now "recent"
        List<int> second = Pass(s, 6);
        // The three videos played last in pass one (the newest half) must not open pass two.
        string[] newest = first.TakeLast(3).Select(i => "v" + i).ToArray();
        Assert.DoesNotContain(second.Take(3).Select(i => "v" + i), id => newest.Contains(id));
    }
}

public sealed class PlayHistoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mas-hist-" + Guid.NewGuid().ToString("N"));
    private string File1 => Path.Combine(_folder, "h.json");

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void RecentPlays_AreSavedAndKeptAcrossSessions_OldestFirst_NoRepeats()
    {
        var h = new PlayHistory(File1);
        h.RecordPlayed("a");
        h.RecordPlayed("b");
        h.RecordPlayed("a");
        Assert.Equal(new[] { "b", "a" }, h.Recent);
        Assert.Equal(new[] { "b", "a" }, PlayHistory.Load(File1).Recent);
    }

    [Fact]
    public void HistoryIsCapped()
    {
        var h = new PlayHistory(File1);
        for (int i = 0; i < PlayHistory.MaxRecent + 25; i++) h.RecordPlayed("v" + i);
        Assert.Equal(PlayHistory.MaxRecent, h.Recent.Count);
        Assert.Equal("v" + (PlayHistory.MaxRecent + 24), h.Recent[^1]);
    }

    [Fact]
    public void DamagedOrMissingFile_MeansAnEmptyHistory_NotACrash()
    {
        Assert.Empty(PlayHistory.Load(File1).Recent);
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File1, "{ this is not json");
        Assert.Empty(PlayHistory.Load(File1).Recent);
        File.WriteAllText(File1, "null");
        Assert.Empty(PlayHistory.Load(File1).Recent);
    }

    [Fact]
    public void ClearForgetsRecentPlays_ButKeepsWhatHasReallyPlayedHere()
    {
        var h = new PlayHistory(File1);
        h.RecordPlayed("a");
        h.RecordVerified("a", 3840, 2160, 30);
        h.Clear();
        PlayHistory back = PlayHistory.Load(File1);
        Assert.Empty(back.Recent);
        Assert.Equal("3840x2160 @ 30 fps", back.VerifiedText("a"));
        Assert.Null(back.VerifiedText("zzz"));
    }

    [Fact]
    public void VerifiedText_NeedsARealSize_AndKeepsTheFrameRateOnceKnown()
    {
        var h = new PlayHistory(File1);
        h.RecordVerified("a", 0, 0, 30);
        Assert.Null(h.VerifiedText("a"));
        h.RecordVerified("a", 1920, 1080, 0);
        Assert.Equal("1920x1080", h.VerifiedText("a"));
        h.RecordVerified("a", 1920, 1080, 25);
        Assert.Equal("1920x1080 @ 25 fps", h.VerifiedText("a"));
        h.RecordVerified("a", 1920, 1080, 0); // a later size-only report must not erase the frame rate
        Assert.Equal("1920x1080 @ 25 fps", h.VerifiedText("a"));
    }
}

public sealed class PlaylistRecoveryTests
{
    private static PlaylistEntry E(string id) => new(id, @"C:\v\" + id + ".mp4", id, "", true);

    [Fact]
    public void EmptyPlaylist_GivesNothingAndDoesNotThrow()
    {
        var c = new PlaylistController(Array.Empty<PlaylistEntry>(), PlayOrders.Smart);
        Assert.Null(c.NextEntry());
        Assert.Equal(0, c.Count);
    }

    [Fact]
    public void MissingFilesAreSkipped_AndReported()
    {
        var c = new PlaylistController(new[] { E("a"), E("b"), E("c") }, PlayOrders.Sequential, null, null, p => !p.Contains("b.mp4"));
        Assert.Equal(new[] { "a", "c", "a", "c" }, Enumerable.Range(0, 4).Select(_ => c.NextEntry()!.Id));
        Assert.Contains(c.Skipped, s => s.Contains("b: the file is missing"));
    }

    [Fact]
    public void EveryFileMissing_IsAnAnswerOfNull_NotAnEndlessLoop()
    {
        var c = new PlaylistController(new[] { E("a"), E("b") }, PlayOrders.Smart, new Random(1), null, _ => false);
        Assert.Null(c.NextEntry());
        Assert.Equal(2, c.Skipped.Count);
    }

    [Fact]
    public void AVideoThatFailsTwice_IsLeftOutForTheRestOfTheSession_AndSuccessForgivesIt()
    {
        var c = new PlaylistController(new[] { E("a"), E("b") }, PlayOrders.Sequential, null, null, _ => true);
        Assert.False(c.ReportError("a", "decoder error"));
        Assert.Equal("a", c.NextEntry()!.Id); // one failure is forgiven
        c.ReportError("a", "decoder error again");
        Assert.All(Enumerable.Range(0, 4), _ => Assert.Equal("b", c.NextEntry()!.Id));
        c.ReportPlaying("a");
        Assert.Contains("a", Enumerable.Range(0, 4).Select(_ => c.NextEntry()!.Id));
    }

    [Fact]
    public void GivesUpWhenEveryVideoHasFailedInARow_AndReportsTheReasons()
    {
        var c = new PlaylistController(new[] { E("a"), E("b"), E("c") }, PlayOrders.Sequential, null, null, _ => true);
        Assert.False(c.ReportError("a", "x"));
        Assert.False(c.ReportError("b", "y"));
        Assert.True(c.ReportError("c", "z"));
        Assert.Equal(3, c.RecentFailures.Count);
        c.ReportPlaying("a");
        Assert.Empty(c.RecentFailures);
        Assert.Equal(0, c.ConsecutiveFailures);
    }

    [Fact]
    public void PlayingAVideo_IsRecordedInTheHistory()
    {
        var h = new PlayHistory(null);
        var c = new PlaylistController(new[] { E("a") }, PlayOrders.Smart, null, h, _ => true);
        c.ReportPlaying("a");
        Assert.Equal(new[] { "a" }, h.Recent);
    }

    [Fact]
    public void TheOlderConstructor_StillWorks_ShuffleMeansSmartShuffle()
    {
        Assert.Equal(3, new PlaylistController(new[] { E("a"), E("b"), E("c") }, false).Count);
        Assert.Equal(3, new PlaylistController(new[] { E("a"), E("b"), E("c") }, true).Count);
    }
}

public sealed class HealthTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mas-crash-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void Restarts_AreLimitedInAWindow_WithGrowingPauses_ThenAllowedAgain()
    {
        DateTime now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        var h = new PlaybackHealth(() => now);
        Assert.True(h.TryRestart(out TimeSpan d1));
        Assert.True(h.TryRestart(out TimeSpan d2));
        Assert.True(h.TryRestart(out TimeSpan d3));
        Assert.True(d1 < d2 && d2 < d3);
        Assert.False(h.TryRestart(out TimeSpan none)); // no endless retry loop
        Assert.Equal(TimeSpan.Zero, none);
        Assert.Equal(3, h.RestartsInWindow);
        now = now.AddMinutes(11);
        Assert.Equal(0, h.RestartsInWindow);
        Assert.True(h.TryRestart(out _));
    }

    [Fact]
    public void VideoFailures_AreCountedPerVideo()
    {
        var h = new PlaybackHealth();
        h.VideoFailed("a");
        Assert.False(h.ShouldSkip("a"));
        h.VideoFailed("a");
        Assert.True(h.ShouldSkip("a"));
        Assert.False(h.ShouldSkip("b"));
        h.VideoPlayed("a");
        Assert.False(h.ShouldSkip("a"));
    }

    [Fact]
    public void CrashGuard_CountsRunsThatDidNotCloseNormally_AndAnEndClearsIt()
    {
        var g = new CrashGuard(_folder);
        Assert.Equal(0, g.Begin());
        g.End();
        Assert.Equal(0, g.Begin());
        Assert.Equal(1, new CrashGuard(_folder).Begin()); // the previous run never called End
        Assert.False(CrashGuard.UseSafeMode(1));
        Assert.Equal(2, new CrashGuard(_folder).Begin());
        Assert.True(CrashGuard.UseSafeMode(2));
        new CrashGuard(_folder).End();
        Assert.Equal(0, new CrashGuard(_folder).Begin());
    }
}

public sealed class DisplayAndQualityTests
{
    [Fact]
    public void CropFraction_IsZeroForMatchingShapes_AndGrowsWithTheMismatch()
    {
        Assert.Equal(0, DisplayMath.CropFraction(3840, 2160, 1920, 1080), 6);
        Assert.Equal(0.25, DisplayMath.CropFraction(1920, 1080, 1440, 1080), 6); // a quarter of the picture is cut off
        Assert.True(DisplayMath.CropFraction(1080, 1920, 1920, 1080) > 0.6); // portrait on a landscape screen
        Assert.Equal(0, DisplayMath.CropFraction(0, 0, 100, 100));
    }

    [Fact]
    public void Fill_CoversTheScreen_NeverStretches_AndAnchorsTheCrop()
    {
        VideoRect centred = DisplayMath.Place(1600, 1200, 1920, 1080, DisplayModes.Fill);
        Assert.Equal(1920, centred.Width, 6);
        Assert.Equal(1200.0 * 1920 / 1600, centred.Height, 6);
        Assert.Equal(1600.0 / 1200.0, centred.Width / centred.Height, 6); // same shape as the source
        Assert.Equal((1080 - centred.Height) / 2, centred.Y, 6);
        VideoRect top = DisplayMath.Place(1600, 1200, 1920, 1080, DisplayModes.Fill, 50, 0);
        Assert.Equal(0, top.Y, 6);
        VideoRect bottom = DisplayMath.Place(1600, 1200, 1920, 1080, DisplayModes.Fill, 50, 100);
        Assert.Equal(1080 - bottom.Height, bottom.Y, 6);
        Assert.True(top.Width >= 1920 && top.Height >= 1080);
    }

    [Fact]
    public void Fit_ShowsTheWholePicture_Centred_WithBars()
    {
        VideoRect r = DisplayMath.Place(1000, 1000, 1920, 1080, DisplayModes.Fit);
        Assert.Equal(1080, r.Height, 6);
        Assert.Equal(1080, r.Width, 6);
        Assert.Equal((1920 - 1080) / 2.0, r.X, 6);
        Assert.Equal(0, r.Y, 6);
    }

    [Fact]
    public void Original_NeverEnlarges_ButShrinksToFitIfTooBig()
    {
        VideoRect small = DisplayMath.Place(640, 360, 1920, 1080, DisplayModes.Original);
        Assert.Equal((640d, 360d), (small.Width, small.Height));
        Assert.Equal((1920 - 640) / 2.0, small.X, 6);
        VideoRect big = DisplayMath.Place(3840, 2160, 1920, 1080, DisplayModes.Original);
        Assert.Equal(1920, big.Width, 6);
    }

    [Fact]
    public void SmartCrop_FillsWhenLittleIsLost_AndShowsWholeWhenMuchWouldBeLost()
    {
        Assert.Equal(DisplayModes.Fill, DisplayMath.Effective(DisplayModes.SmartCrop, 1920, 1080, 1920, 1200));
        Assert.Equal(DisplayModes.Fit, DisplayMath.Effective(DisplayModes.SmartCrop, 1080, 1920, 1920, 1080)); // portrait on landscape
        Assert.Equal(DisplayModes.Fill, DisplayMath.Effective(DisplayModes.Fill, 1080, 1920, 1920, 1080));
        VideoRect portrait = DisplayMath.Place(1080, 1920, 1920, 1080, DisplayModes.SmartCrop);
        Assert.Equal(1080, portrait.Height, 6);
    }

    [Fact]
    public void Placement_WithUnknownSizes_DoesNotThrowOrProduceNaN()
    {
        VideoRect r = DisplayMath.Place(0, 0, 1920, 1080, DisplayModes.Fill);
        Assert.Equal((0d, 0d, 1920d, 1080d), (r.X, r.Y, r.Width, r.Height));
        Assert.Equal(DisplayModes.Fill, DisplayModes.Normalize("junk", true));
        Assert.Equal(DisplayModes.Fit, DisplayModes.Normalize("", false));
    }

    [Fact]
    public void ColourFilter_IsEmptyWhenNothingChanges_AndUsesInvariantNumbers()
    {
        Assert.Equal("", DisplayMath.FilterCss(100, 100, 100, 0));
        Assert.Equal("brightness(1.1) saturate(0.8)", DisplayMath.FilterCss(110, 100, 80, 0));
        Assert.Equal("contrast(1.2) sepia(0.15)", DisplayMath.FilterCss(100, 120, 100, 15));
        System.Globalization.CultureInfo old = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("brightness(1.1)", DisplayMath.FilterCss(110, 100, 100, 0));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = old;
        }
    }

    [Theory]
    [InlineData(3840, 2160, "4K")]
    [InlineData(2560, 1440, "1440p")]
    [InlineData(1920, 1080, "1080p")]
    [InlineData(1280, 720, "720p")]
    [InlineData(640, 360, "SD")]
    [InlineData(0, 0, "")]
    public void ResolutionTiers(int w, int h, string tier) => Assert.Equal(tier, VideoQuality.Tier(w, h));

    [Fact]
    public void Describe_LeavesOutWhatIsUnknown()
    {
        Assert.Equal("3840x2160 (4K), 30 fps, H.264", VideoQuality.Describe(3840, 2160, 29.97, "h264"));
        Assert.Equal("No details known yet", VideoQuality.Describe(0, 0, 0, null));
        Assert.Equal("AV1", VideoQuality.Describe(0, 0, 0, "av1"));
    }

    [Fact]
    public void Compatibility_IsHonest_VerifiedOnlyWhenItReallyPlayed_AndNeverPromises4K()
    {
        Assert.Equal("verified", VideoQuality.Check(null, "av1", 3840, 2160, "3840x2160 @ 30 fps").Level);
        Compatibility h264 = VideoQuality.Check(null, "h264", 1920, 1080, null);
        Assert.Equal("good", h264.Level);
        Assert.Equal("depends", VideoQuality.Check(null, "av1", 1920, 1080, null).Level);
        Assert.Equal("depends", VideoQuality.Check(null, "hevc", 1920, 1080, null).Level);
        Assert.Equal("unknown", VideoQuality.Check(null, "", 1920, 1080, null).Level);
        Compatibility big = VideoQuality.Check(null, "h264", 3840, 2160, null);
        Assert.Contains("graphics card", big.Text);
        Assert.DoesNotContain("smooth", big.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("unsupported", VideoQuality.Check(@"C:\v\clip.xyz", "h264", 1920, 1080, null).Level);
    }

    [Fact]
    public void SettingsRows_CarryDetailsCompatibilityAndTheSilentFlag()
    {
        var history = new PlayHistory(null);
        history.RecordVerified("a", 1920, 1080, 24);
        PlaybackVideoRow row = PlaybackVideoRow.Create("a", "Clip", @"C:\v\a.mp4", 1920, 1080, 24, "h264", history, true);
        Assert.Equal("verified", row.CompatibilityLevel);
        Assert.Contains("1080p", row.Details);
        Assert.True(row.Silent);
        PlaybackVideoRow unknown = PlaybackVideoRow.Create("b", "Other", @"C:\v\b.mp4", 0, 0, 0, null, history, false);
        Assert.Equal("No details known yet", unknown.Details);
    }
}

public sealed class AudioAndSettingsTests
{
    [Fact]
    public void Audio_IsOffByDefault_AndSilentWhenMutedOnASecondaryMonitorOrListed()
    {
        var s = new SaverSettings();
        Assert.True(s.Muted); // sound stays off unless the user turns it on
        Assert.True(AudioPlan.IsSilent(s, "a", true));
        s.Muted = false;
        s.Volume = 0.6;
        Assert.False(AudioPlan.IsSilent(s, "a", true));
        Assert.True(AudioPlan.IsSilent(s, "a", false)); // only the main monitor plays sound
        s.SilentVideoIds.Add("A");
        Assert.True(AudioPlan.IsSilent(s, "a", true));
        Assert.Equal(0, AudioPlan.VolumeFor(s, "a", true));
        Assert.Equal(0.6, AudioPlan.VolumeFor(s, "b", true), 6);
    }

    [Fact]
    public void AudioStateText_SaysWhatIsHappening()
    {
        var s = new SaverSettings { Muted = true };
        Assert.Contains("off", AudioPlan.StateText(s));
        s.Muted = false;
        s.Volume = 0.25;
        s.SilentVideoIds.Add("a");
        string on = AudioPlan.StateText(s);
        Assert.Contains("25%", on);
        Assert.Contains("1 video", on);
    }

    [Fact]
    public void AudioFade_GoesFromZeroToOneAndNeverOvershoots()
    {
        Assert.Equal(0, AudioPlan.FadeLevel(0, 2));
        Assert.Equal(0.5, AudioPlan.FadeLevel(1, 2));
        Assert.Equal(1, AudioPlan.FadeLevel(5, 2));
        Assert.Equal(0, AudioPlan.FadeLevel(-1, 2));
        Assert.Equal(1, AudioPlan.FadeLevel(0, 0));
    }

    [Fact]
    public void AnOldSettingsFile_LoadsWithTheNewDefaults_AndKeepsTheOldChoices()
    {
        const string old = """{"VideoPaths":["C:\\a.mp4"],"FadeSeconds":3,"FillScreen":false,"Shuffle":false,"Muted":false,"Volume":0.4}""";
        SaverSettings s = JsonSerializer.Deserialize<SaverSettings>(old)!;
        s.Normalize();
        Assert.Equal(DisplayModes.Fit, s.FitMode); // FillScreen=false becomes "fit"
        Assert.Equal(PlayOrders.Sequential, s.PlayOrder); // Shuffle=false becomes "sequential"
        Assert.Equal(TransitionStyles.Crossfade, s.TransitionStyle);
        Assert.Equal(3, s.FadeSeconds);
        Assert.False(s.Muted);
        Assert.Equal(0.4, s.Volume);
        Assert.Equal((100d, 100d, 100d, 0d, 1d), (s.Brightness, s.Contrast, s.Saturation, s.Warmth, s.PlaybackSpeed));
        Assert.True(s.AutoRecover);
        Assert.True(s.AudioFade);
        Assert.Empty(s.SilentVideoIds);

        SaverSettings shuffled = JsonSerializer.Deserialize<SaverSettings>("""{"Shuffle":true,"FillScreen":true}""")!;
        shuffled.Normalize();
        Assert.Equal(PlayOrders.Smart, shuffled.PlayOrder);
        Assert.Equal(DisplayModes.Fill, shuffled.FitMode);
    }

    [Fact]
    public void Normalize_RepairsOutOfRangeAndBrokenValues()
    {
        var s = new SaverSettings
        {
            TransitionStyle = "spin", PlayOrder = "chaos", FitMode = "stretch", Brightness = 900, Contrast = double.NaN, Saturation = -4,
            Warmth = 99, PlaybackSpeed = 0, CropX = 400, CropY = double.PositiveInfinity, MinClipSeconds = -5, MaxClipSeconds = 2,
            SilentVideoIds = new List<string> { "a", "A", " ", "b" },
        };
        s.Normalize();
        Assert.Equal(TransitionStyles.Crossfade, s.TransitionStyle);
        Assert.Equal(PlayOrders.Smart, s.PlayOrder);
        Assert.Equal(140, s.Brightness);
        Assert.Equal(100, s.Contrast);
        Assert.Equal(0, s.Saturation);
        Assert.Equal(30, s.Warmth);
        Assert.Equal(0.5, s.PlaybackSpeed);
        Assert.Equal(100, s.CropX);
        Assert.Equal(50, s.CropY);
        Assert.Equal(0, s.MinClipSeconds);
        Assert.Equal(5, s.MaxClipSeconds);
        Assert.Equal(new[] { "a", "b" }, s.SilentVideoIds);
    }

    [Fact]
    public void NewSettings_SurviveASaveAndLoadRoundTrip()
    {
        var s = new SaverSettings
        {
            TransitionStyle = TransitionStyles.DipBlack, PlayOrder = PlayOrders.Random, FitMode = DisplayModes.SmartCrop, Brightness = 110,
            PlaybackSpeed = 0.75, MinClipSeconds = 20, MaxClipSeconds = 60, AudioFade = false, AutoRecover = false, SilentVideoIds = new List<string> { "x" },
        };
        s.Normalize();
        SaverSettings back = JsonSerializer.Deserialize<SaverSettings>(JsonSerializer.Serialize(s))!;
        back.Normalize();
        Assert.Equal(s.TransitionStyle, back.TransitionStyle);
        Assert.Equal(s.PlayOrder, back.PlayOrder);
        Assert.Equal(s.FitMode, back.FitMode);
        Assert.Equal(110, back.Brightness);
        Assert.Equal(0.75, back.PlaybackSpeed);
        Assert.Equal((20, 60), (back.MinClipSeconds, back.MaxClipSeconds));
        Assert.False(back.AudioFade);
        Assert.False(back.AutoRecover);
        Assert.Equal(new[] { "x" }, back.SilentVideoIds);
    }

    [Fact]
    public void PageConfig_CarriesThePlanPictureAudioAndLimits()
    {
        var s = new SaverSettings
        {
            TransitionStyle = TransitionStyles.FadeBlack, FadeSeconds = 2, FitMode = DisplayModes.Fit, Brightness = 120, PlaybackSpeed = 0.8,
            MinClipSeconds = 10, MaxClipSeconds = 30, Muted = false, Volume = 0.5,
        };
        s.Normalize();
        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(PlaybackConfig.ForPage(s, true, 6)));
        JsonElement r = doc.RootElement;
        Assert.Equal("fit", r.GetProperty("mode").GetString());
        Assert.False(r.GetProperty("fill").GetBoolean());
        Assert.False(r.GetProperty("muted").GetBoolean());
        Assert.Equal("brightness(1.2)", r.GetProperty("filter").GetString());
        Assert.Equal(0.8, r.GetProperty("speed").GetDouble());
        Assert.Equal(10, r.GetProperty("minClip").GetInt32());
        Assert.Equal(30, r.GetProperty("maxClip").GetInt32());
        JsonElement plan = r.GetProperty("plan");
        Assert.Equal("fadeblack", plan.GetProperty("style").GetString());
        Assert.False(plan.GetProperty("overlap").GetBoolean());
        Assert.Equal(1.0, plan.GetProperty("out").GetDouble());
        Assert.True(JsonSerializer.Serialize(PlaybackConfig.ForPage(s, false, 6)).Contains("\"muted\":true")); // a second monitor is always silent
    }

    [Fact]
    public void Playback_AndWidgets_AreIndependent_PlaybackSettingsCarryNoWidgetData_AndNothingInThePageConfigTouchesWidgets()
    {
        string settingsJson = JsonSerializer.Serialize(new SaverSettings());
        Assert.DoesNotContain("Widget", settingsJson);
        Assert.DoesNotContain("Layout", settingsJson);
        string config = JsonSerializer.Serialize(PlaybackConfig.ForPage(new SaverSettings(), true, 6));
        Assert.DoesNotContain("widget", config, StringComparison.OrdinalIgnoreCase);

        // A running stopwatch keeps its saved state while a transition preview plays and the playback settings change.
        Widgets.WidgetConfig stopwatch = Widgets.ClockStyles.Create(Widgets.WidgetKind.Stopwatch, Widgets.ClockStyle.Minimal);
        Widgets.TimerMath.Start(stopwatch, new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc));
        DateTime? started = stopwatch.TimerStartedUtc;
        TransitionTests.RunSta(() =>
        {
            var preview = new TransitionPreview();
            preview.Play(TransitionStyles.Dissolve, 3);
        });
        var settings = new SaverSettings { TransitionStyle = TransitionStyles.Cut, Brightness = 80 };
        settings.Normalize();
        Assert.Equal(started, stopwatch.TimerStartedUtc);
    }

    [Fact]
    public void PlayerMessages_IncludeTheMeasuredFrameRate()
    {
        PlayerMessage? m = PlayerMessageParser.Parse("""{"type":"stats","id":"clip","fps":29.8,"dropped":3,"total":300}""");
        StatsMessage stats = Assert.IsType<StatsMessage>(m);
        Assert.Equal("clip", stats.Id);
        Assert.Equal(29.8, stats.Fps);
        Assert.Equal((3, 300), (stats.Dropped, stats.Total));
        StatsMessage unknown = Assert.IsType<StatsMessage>(PlayerMessageParser.Parse("""{"type":"stats","id":"clip"}"""));
        Assert.Equal(0, unknown.Fps);
        Assert.Equal(-1, unknown.Dropped);
        Assert.Null(PlayerMessageParser.Parse("{ not json"));
    }
}
