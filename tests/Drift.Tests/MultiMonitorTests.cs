using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows;
using Drift.Library;
using Drift.MultiMonitor;
using Drift.Playback;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

internal static class Mon
{
    public static MonitorInfo M(int index, double x, double y, double w, double h, bool primary = false, string? name = null) =>
        new(new Rect(x, y, w, h), name ?? "\\\\.\\DISPLAY" + (index + 1), primary, index, 60, "");

    /// <summary>Three monitors: a 1920x1080 main one, a 2560x1440 to its right and a portrait 1080x1920 to its left (negative X, like Windows).</summary>
    public static IReadOnlyList<MonitorInfo> Three() => new[]
    {
        M(0, 0, 0, 1920, 1080, true),
        M(1, 1920, 0, 2560, 1440),
        M(2, -1080, -420, 1080, 1920),
    };

    public static SaverSettings Settings(string mode)
    {
        var s = new SaverSettings { MonitorMode = mode };
        s.Normalize();
        return s;
    }

    public static IReadOnlyList<PlaylistEntry> Videos(int n) =>
        Enumerable.Range(1, n).Select(i => new PlaylistEntry("v" + i, "C:\\v" + i + ".mp4", "Video " + i, "", true)).ToList();
}

public sealed class MonitorPlanTests
{
    [Theory]
    [InlineData("main")]
    [InlineData("independent")]
    [InlineData("panorama")]
    public void OneMonitor_AlwaysGivesOneVideoWindowWithSound_AsBefore(string mode)
    {
        MonitorPlan plan = MonitorPlan.Build(new[] { Mon.M(0, 0, 0, 1920, 1080, true) }, Mon.Settings(mode));
        PlannedWindow w = Assert.Single(plan.Windows);
        Assert.Equal(WindowKind.Video, w.Kind);
        Assert.True(w.Audio);
        Assert.Equal(new Rect(0, 0, 1920, 1080), w.Bounds);
        Assert.Empty(w.VideoIds);
    }

    [Fact]
    public void MainMode_PlaysOnTheMainMonitorOnly_WhicheverPositionItHasInTheList()
    {
        IReadOnlyList<MonitorInfo> monitors = new[] { Mon.M(0, -1920, 0, 1920, 1080), Mon.M(1, 0, 0, 1920, 1080, true) };
        MonitorPlan plan = MonitorPlan.Build(monitors, Mon.Settings("main"));
        Assert.Equal(2, plan.Windows.Count);
        Assert.Equal(WindowKind.Black, plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY1")).Kind);
        PlannedWindow main = plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY2"));
        Assert.Equal(WindowKind.Video, main.Kind);
        Assert.True(main.Audio);
    }

    [Fact]
    public void OldSettingsFiles_KeepTheirMeaning()
    {
        var oldOn = JsonSerializer.Deserialize<SaverSettings>("{\"AllMonitors\":true}")!;
        oldOn.Normalize();
        Assert.Equal("independent", oldOn.MonitorMode);
        var oldOff = JsonSerializer.Deserialize<SaverSettings>("{\"AllMonitors\":false}")!;
        oldOff.Normalize();
        Assert.Equal("main", oldOff.MonitorMode);
        Assert.False(oldOff.AllMonitors);
        var empty = JsonSerializer.Deserialize<SaverSettings>("{}")!;
        empty.Normalize();
        Assert.Equal("main", empty.MonitorMode);
        Assert.Empty(empty.Monitors);
        Assert.False(empty.SharedShuffle);
    }

    [Fact]
    public void Independent_GivesEveryMonitorItsOwnWindowAtItsOwnPosition()
    {
        MonitorPlan plan = MonitorPlan.Build(Mon.Three(), Mon.Settings("independent"));
        Assert.Equal(3, plan.Windows.Count);
        Assert.All(plan.Windows, w => Assert.Equal(WindowKind.Video, w.Kind));
        Assert.Equal(new Rect(-1080, -420, 1080, 1920), plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY3")).Bounds);
        Assert.Equal(new Rect(1920, 0, 2560, 1440), plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY2")).Bounds);
        Assert.Single(plan.Windows, w => w.Audio); // never two windows with sound
        Assert.True(plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY1")).Audio); // the main monitor
        Assert.Equal(3, plan.Windows.Select(w => w.Id).Distinct().Count());
    }

    [Fact]
    public void EachMonitorGetsItsOwnPlaylistAndMode()
    {
        SaverSettings s = Mon.Settings("independent");
        MonitorProfiles.GetOrAdd(s, "DISPLAY2").VideoIds.AddRange(new[] { "v1", "v2" });
        MonitorProfiles.GetOrAdd(s, "display3").Mode = MonitorProfile.Off;
        MonitorPlan plan = MonitorPlan.Build(Mon.Three(), s);
        Assert.Equal(new[] { "v1", "v2" }, plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY2")).VideoIds);
        Assert.Empty(plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY1")).VideoIds);
        PlannedWindow off = plan.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY3"));
        Assert.Equal(WindowKind.Black, off.Kind);
        Assert.Empty(off.VideoIds);
    }

    [Fact]
    public void SavedSettingsOfAnUnpluggedMonitor_AreKept_AndComeBackWhenItReturns()
    {
        SaverSettings s = Mon.Settings("independent");
        MonitorProfile p = MonitorProfiles.GetOrAdd(s, "DISPLAY3");
        p.VideoIds.Add("v7");
        p.Mode = MonitorProfile.Off;
        s.Normalize();

        IReadOnlyList<MonitorInfo> two = Mon.Three().Take(2).ToList();
        MonitorPlan without = MonitorPlan.Build(two, s);
        Assert.Equal(2, without.Windows.Count);
        s.Normalize();
        Assert.True(s.Monitors.ContainsKey("DISPLAY3"));
        Assert.Equal(new[] { "v7" }, s.Monitors["DISPLAY3"].VideoIds);

        MonitorPlan back = MonitorPlan.Build(Mon.Three(), s);
        PlannedWindow w = back.Windows.Single(x => x.MonitorKeys.Contains("DISPLAY3"));
        Assert.Equal(WindowKind.Black, w.Kind);
    }

    [Fact]
    public void Settings_RoundTripAndRepair()
    {
        SaverSettings s = Mon.Settings("panorama");
        s.SharedShuffle = true;
        s.PanoramaMonitors.AddRange(new[] { "display1", "DISPLAY2", "display2", " " });
        MonitorProfiles.GetOrAdd(s, "display2").VideoIds.AddRange(new[] { "a", "A", "", "b" });
        s.Monitors["  "] = new MonitorProfile();
        string json = JsonSerializer.Serialize(s);
        var back = JsonSerializer.Deserialize<SaverSettings>(json)!;
        back.Normalize();
        Assert.Equal("panorama", back.MonitorMode);
        Assert.True(back.SharedShuffle);
        Assert.Equal(new[] { "DISPLAY1", "DISPLAY2" }, back.PanoramaMonitors);
        Assert.Equal(new[] { "a", "b" }, back.Monitors["DISPLAY2"].VideoIds);
        Assert.DoesNotContain(back.Monitors.Keys, k => string.IsNullOrWhiteSpace(k));
    }

    [Fact]
    public void Panorama_MakesOneWindowOverTheChosenMonitors_AndTheRestPlayOnTheirOwn()
    {
        SaverSettings s = Mon.Settings("panorama");
        s.PanoramaMonitors.AddRange(new[] { "DISPLAY1", "DISPLAY2" });
        MonitorPlan plan = MonitorPlan.Build(Mon.Three(), s);
        PlannedWindow pano = Assert.Single(plan.Windows, w => w.Kind == WindowKind.Panorama);
        Assert.Equal(new Rect(0, 0, 4480, 1440), pano.Bounds);
        Assert.True(pano.Audio); // it covers the main monitor
        Assert.Equal(2, plan.Windows.Count);
        PlannedWindow portrait = plan.Windows.Single(w => w.Kind == WindowKind.Video);
        Assert.Equal(new[] { "DISPLAY3" }, portrait.MonitorKeys);
        Assert.Null(plan.PanoramaNote);
    }

    [Fact]
    public void Panorama_ACoveredMonitorBecomesPartOfThePicture_NotASecondWindowOnTop()
    {
        // The middle monitor is not chosen but lies inside the span of the outer two.
        IReadOnlyList<MonitorInfo> row = new[] { Mon.M(0, 0, 0, 1920, 1080, true), Mon.M(1, 1920, 0, 1920, 1080), Mon.M(2, 3840, 0, 1920, 1080) };
        SaverSettings s = Mon.Settings("panorama");
        s.PanoramaMonitors.AddRange(new[] { "DISPLAY1", "DISPLAY3" });
        MonitorPlan plan = MonitorPlan.Build(row, s);
        PlannedWindow pano = Assert.Single(plan.Windows);
        Assert.Equal(new Rect(0, 0, 5760, 1080), pano.Bounds);
        Assert.Equal(3, pano.MonitorKeys.Count);
    }

    [Fact]
    public void Panorama_WithTooFewConnectedMonitors_SaysSoAndFallsBack()
    {
        SaverSettings s = Mon.Settings("panorama");
        s.PanoramaMonitors.AddRange(new[] { "DISPLAY1", "DISPLAY9" }); // DISPLAY9 is not connected
        MonitorPlan plan = MonitorPlan.Build(Mon.Three(), s);
        Assert.False(plan.PlansPanorama);
        Assert.Equal(3, plan.Windows.Count);
        Assert.Contains("at least two", plan.PanoramaNote);
        Assert.Contains("at least two", MonitorPlan.Build(Mon.Three(), Mon.Settings("panorama")).PanoramaNote);
    }

    [Fact]
    public void TwoMonitorsReportedUnderOneName_NeverMakeTwoWindows()
    {
        IReadOnlyList<MonitorInfo> dupes = new[] { Mon.M(0, 0, 0, 1920, 1080, true, "\\\\.\\DISPLAY1"), Mon.M(5, 1920, 0, 1920, 1080, false, "\\\\.\\DISPLAY1") };
        Assert.Single(MonitorPlan.Build(dupes, Mon.Settings("independent")).Windows);
    }

    [Fact]
    public void NoMonitors_GiveNoWindows()
    {
        Assert.Empty(MonitorPlan.Build(Array.Empty<MonitorInfo>(), Mon.Settings("independent")).Windows);
    }
}

public sealed class PanoramaMathTests
{
    [Fact]
    public void Union_HandlesNegativeCoordinatesAndMixedSizes()
    {
        Rect u = PanoramaMath.Union(Mon.Three().Select(m => m.Bounds));
        Assert.Equal(new Rect(-1080, -420, 5560, 1920), u);
        Assert.True(PanoramaMath.Union(Array.Empty<Rect>()).IsEmpty);
    }

    [Fact]
    public void Gaps_AreMeasuredNotGuessed()
    {
        Assert.Equal(0, PanoramaMath.GapShare(new[] { new Rect(0, 0, 1920, 1080), new Rect(1920, 0, 1920, 1080) }), 6);
        // Two monitors side by side, the second one lower by half its height: a third of the span is empty.
        double offset = PanoramaMath.GapShare(new[] { new Rect(0, 0, 1000, 1000), new Rect(1000, 500, 1000, 1000) });
        Assert.Equal(1.0 / 3.0, offset, 6);
        // Two monitors with a hole between them.
        Assert.Equal(1000.0 / 3000.0, PanoramaMath.GapShare(new[] { new Rect(0, 0, 1000, 1000), new Rect(2000, 0, 1000, 1000) }), 6);
        // Overlapping rectangles are counted once: 0..2000 by 1000.
        Assert.Equal(2_000_000, PanoramaMath.CoveredArea(new[] { new Rect(0, 0, 1000, 1000), new Rect(500, 0, 1500, 1000) }), 3);
    }

    [Fact]
    public void Placement_NeverStretches()
    {
        Rect span = new(0, 0, 3840, 1080);
        foreach (bool fill in new[] { true, false })
        {
            foreach ((double w, double h) in new[] { (1920.0, 1080.0), (3840.0, 2160.0), (1080.0, 1920.0), (7680.0, 1080.0) })
            {
                Rect p = PanoramaMath.Placement(span, w, h, fill);
                Assert.Equal(w / h, p.Width / p.Height, 6);
                Assert.Equal(span.Left + span.Width / 2, p.Left + p.Width / 2, 6);
                Assert.Equal(span.Top + span.Height / 2, p.Top + p.Height / 2, 6);
                if (fill) Assert.True(p.Width >= span.Width - 0.001 && p.Height >= span.Height - 0.001);
                else Assert.True(p.Width <= span.Width + 0.001 && p.Height <= span.Height + 0.001);
            }
        }
    }

    [Fact]
    public void EachMonitorShowsItsOwnSliceOfOneContinuousPicture()
    {
        Rect left = new(0, 0, 1920, 1080), right = new(1920, 0, 1920, 1080);
        Rect span = PanoramaMath.Union(new[] { left, right });
        Rect placement = PanoramaMath.Placement(span, 3840, 1080, fill: true); // a 32:9 video exactly fits
        Rect l = PanoramaMath.VisiblePart(placement, left), r = PanoramaMath.VisiblePart(placement, right);
        Assert.Equal(new Rect(0, 0, 0.5, 1), l);
        Assert.Equal(new Rect(0.5, 0, 0.5, 1), r);
        Assert.Equal(1.0, l.Width + r.Width, 9);
        Assert.Equal(l.Right, r.Left, 9); // no overlap and no missing strip between them
    }

    [Fact]
    public void FitMode_ShowsBarsInsteadOfCropping_AndAMonitorCanShowOnlyBars()
    {
        Rect left = new(0, 0, 1920, 1080), right = new(1920, 0, 1920, 1080);
        Rect span = PanoramaMath.Union(new[] { left, right });
        Rect placement = PanoramaMath.Placement(span, 1080, 1920, fill: false); // a portrait video in a very wide span
        Rect l = PanoramaMath.VisiblePart(placement, left), r = PanoramaMath.VisiblePart(placement, right);
        Assert.Equal(1.0, l.Height, 6);
        Assert.Equal(1.0, l.Width + r.Width, 6); // the whole picture is shown, nothing cropped
        // A video narrower than one monitor leaves the far monitor black.
        Rect narrow = PanoramaMath.Placement(new Rect(0, 0, 5760, 1080), 1080, 1080, fill: false);
        Assert.True(PanoramaMath.VisiblePart(narrow, new Rect(0, 0, 1920, 1080)).IsEmpty);
        Assert.False(PanoramaMath.VisiblePart(narrow, new Rect(1920, 0, 1920, 1080)).IsEmpty);
    }

    [Fact]
    public void MixedHeights_ShowThePartOfThePictureThatLiesOnEachMonitor()
    {
        // A 1080p and a 1440p monitor, top edges aligned: the span is 4480 x 1440 and the 1080p one cannot show the bottom 360 pixels.
        Rect a = new(0, 0, 1920, 1080), b = new(1920, 0, 2560, 1440);
        Rect span = PanoramaMath.Union(new[] { a, b });
        Rect placement = PanoramaMath.Placement(span, 4480, 1440, fill: true);
        Rect va = PanoramaMath.VisiblePart(placement, a), vb = PanoramaMath.VisiblePart(placement, b);
        Assert.Equal(1080.0 / 1440.0, va.Height, 6);
        Assert.Equal(1.0, vb.Height, 6);
    }

    [Fact]
    public void Limits_ListWhatWillNotBePerfect()
    {
        Assert.Contains("at least two", PanoramaMath.Limits(new[] { Mon.M(0, 0, 0, 1920, 1080) }).Single());
        IReadOnlyList<string> offset = PanoramaMath.Limits(new[] { Mon.M(0, 0, 0, 1920, 1080), Mon.M(1, 1920, 600, 2560, 1440) });
        Assert.Contains(offset, n => n.Contains("not on any monitor"));
        Assert.Contains(offset, n => n.Contains("different resolutions"));
        Assert.Contains(offset, n => n.Contains("never stretched"));
        IReadOnlyList<string> clean = PanoramaMath.Limits(new[] { Mon.M(0, 0, 0, 1920, 1080), Mon.M(1, 1920, 0, 1920, 1080) });
        Assert.DoesNotContain(clean, n => n.Contains("not on any monitor") || n.Contains("different resolutions"));
        Assert.Contains(clean, n => n.Contains("Bezels"));
    }
}

public sealed class DisplayRecoveryTests
{
    private static IReadOnlyList<WindowSlot> Open(MonitorPlan plan) => plan.Windows.Select(w => new WindowSlot(w.Id, w.Bounds)).ToList();

    [Fact]
    public void NothingChanged_MeansNothingIsTouched()
    {
        MonitorPlan plan = MonitorPlan.Build(Mon.Three(), Mon.Settings("independent"));
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(Open(plan), plan);
        Assert.False(DisplayRecovery.HasChanges(changes));
        Assert.Equal(3, changes.Count(c => c.Action == SlotAction.Keep));
    }

    [Fact]
    public void UnpluggingAMonitor_ClosesOnlyItsWindow()
    {
        SaverSettings s = Mon.Settings("independent");
        IReadOnlyList<WindowSlot> open = Open(MonitorPlan.Build(Mon.Three(), s));
        MonitorPlan after = MonitorPlan.Build(Mon.Three().Take(2).ToList(), s);
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(open, after);
        SlotChange removed = Assert.Single(changes, c => c.Action == SlotAction.Remove);
        Assert.StartsWith("video:DISPLAY3", removed.Id);
        Assert.Equal(2, changes.Count(c => c.Action == SlotAction.Keep));
    }

    [Fact]
    public void PluggingAMonitorIn_OpensExactlyOneNewWindow()
    {
        SaverSettings s = Mon.Settings("independent");
        IReadOnlyList<WindowSlot> open = Open(MonitorPlan.Build(Mon.Three().Take(2).ToList(), s));
        MonitorPlan after = MonitorPlan.Build(Mon.Three(), s);
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(open, after);
        Assert.Equal(new[] { SlotAction.Add }, changes.Where(c => c.Action != SlotAction.Keep).Select(c => c.Action).ToArray());
        // Applying the result and checking again finds nothing more to do: no duplicates.
        Assert.False(DisplayRecovery.HasChanges(DisplayRecovery.Diff(Open(after), after)));
    }

    [Fact]
    public void AResolutionChange_MovesTheWindowInsteadOfRestartingIt()
    {
        SaverSettings s = Mon.Settings("independent");
        IReadOnlyList<MonitorInfo> before = new[] { Mon.M(0, 0, 0, 1920, 1080, true), Mon.M(1, 1920, 0, 1920, 1080) };
        IReadOnlyList<MonitorInfo> after = new[] { Mon.M(0, 0, 0, 2560, 1440, true), Mon.M(1, 2560, 0, 1920, 1080) };
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(Open(MonitorPlan.Build(before, s)), MonitorPlan.Build(after, s));
        Assert.Equal(2, changes.Count(c => c.Action == SlotAction.Move));
        Assert.DoesNotContain(changes, c => c.Action is SlotAction.Add or SlotAction.Remove);
        Assert.Equal(new Rect(0, 0, 2560, 1440), changes.Single(c => c.Id.StartsWith("video:DISPLAY1")).Planned!.Bounds);
    }

    [Fact]
    public void ANewMainDisplay_MovesTheSoundToThatMonitorsWindow()
    {
        SaverSettings s = Mon.Settings("independent");
        IReadOnlyList<MonitorInfo> before = new[] { Mon.M(0, 0, 0, 1920, 1080, true), Mon.M(1, 1920, 0, 1920, 1080) };
        IReadOnlyList<MonitorInfo> after = new[] { Mon.M(0, 0, 0, 1920, 1080), Mon.M(1, 1920, 0, 1920, 1080, true) };
        MonitorPlan planAfter = MonitorPlan.Build(after, s);
        Assert.Single(planAfter.Windows, w => w.Audio);
        Assert.True(planAfter.Windows.Single(w => w.MonitorKeys.Contains("DISPLAY2")).Audio);
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(Open(MonitorPlan.Build(before, s)), planAfter);
        Assert.Equal(2, changes.Count(c => c.Action == SlotAction.Remove)); // both windows are reopened: their sound setting changed
        Assert.Equal(2, changes.Count(c => c.Action == SlotAction.Add));
        Assert.All(changes.Where(c => c.Action == SlotAction.Add), c => Assert.Single(planAfter.Windows, w => w.Id == c.Id));
    }

    [Fact]
    public void SwitchingToPanorama_ReplacesTheCoveredWindowsWithOne()
    {
        SaverSettings s = Mon.Settings("independent");
        IReadOnlyList<MonitorInfo> two = new[] { Mon.M(0, 0, 0, 1920, 1080, true), Mon.M(1, 1920, 0, 1920, 1080) };
        IReadOnlyList<WindowSlot> open = Open(MonitorPlan.Build(two, s));
        s.MonitorMode = "panorama";
        s.PanoramaMonitors.AddRange(new[] { "DISPLAY1", "DISPLAY2" });
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(open, MonitorPlan.Build(two, s));
        Assert.Equal(2, changes.Count(c => c.Action == SlotAction.Remove));
        Assert.Single(changes, c => c.Action == SlotAction.Add);
    }

    [Fact]
    public void WhenAMonitorOfThePanoramaIsUnplugged_ThePanoramaIsReplacedByNormalWindows()
    {
        SaverSettings s = Mon.Settings("panorama");
        s.PanoramaMonitors.AddRange(new[] { "DISPLAY1", "DISPLAY2" });
        IReadOnlyList<MonitorInfo> two = new[] { Mon.M(0, 0, 0, 1920, 1080, true), Mon.M(1, 1920, 0, 1920, 1080) };
        IReadOnlyList<WindowSlot> open = Open(MonitorPlan.Build(two, s));
        MonitorPlan one = MonitorPlan.Build(two.Take(1).ToList(), s);
        Assert.False(one.PlansPanorama);
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(open, one);
        Assert.Single(changes, c => c.Action == SlotAction.Remove);
        Assert.Single(changes, c => c.Action == SlotAction.Add);
        Assert.NotEmpty(one.Windows); // never a black screen with no window
    }

    [Fact]
    public void ARepeatedIdInThePlan_IsOpenedOnlyOnce()
    {
        PlannedWindow w = new("video:X", WindowKind.Video, new Rect(0, 0, 100, 100), new[] { "X" }, "X", Array.Empty<string>(), false);
        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(Array.Empty<WindowSlot>(), new MonitorPlan(new[] { w, w }, null));
        Assert.Single(changes, c => c.Action == SlotAction.Add);
    }
}

public sealed class IndependentPlaybackTests
{
    [Fact]
    public void SharedShuffle_KeepsMonitorsOnDifferentVideos()
    {
        var shared = new SharedPlayback();
        var rnd = new Random(7);
        IReadOnlyList<PlaylistEntry> videos = Mon.Videos(6);
        PlaylistController Make(string id)
        {
            var c = new PlaylistController(videos, PlayOrders.Random, rnd, null, _ => true)
            {
                IsFreeElsewhere = v => shared.IsFree(id, v),
                OnPlaying = v => shared.Set(id, v),
            };
            return c;
        }

        PlaylistController a = Make("a"), b = Make("b"), c = Make("c");
        for (int round = 0; round < 40; round++)
        {
            string va = a.NextEntry()!.Id; a.ReportPlaying(va);
            string vb = b.NextEntry()!.Id; b.ReportPlaying(vb);
            string vc = c.NextEntry()!.Id; c.ReportPlaying(vc);
            Assert.Equal(3, new[] { va, vb, vc }.Distinct().Count());
        }
    }

    [Fact]
    public void SharedShuffle_WithFewerVideosThanMonitors_StillPlays()
    {
        var shared = new SharedPlayback();
        IReadOnlyList<PlaylistEntry> one = Mon.Videos(1);
        PlaylistController Make(string id) => new(one, PlayOrders.Random, new Random(1), null, _ => true) { IsFreeElsewhere = v => shared.IsFree(id, v), OnPlaying = v => shared.Set(id, v) };
        PlaylistController a = Make("a"), b = Make("b");
        a.ReportPlaying(a.NextEntry()!.Id);
        PlaylistEntry? next = b.NextEntry();
        Assert.NotNull(next); // the same video on two monitors beats a black one
    }

    [Fact]
    public void IndependentShuffle_NeedsNoCoordination()
    {
        IReadOnlyList<PlaylistEntry> videos = Mon.Videos(5);
        var a = new PlaylistController(videos, PlayOrders.Random, new Random(1), null, _ => true);
        var b = new PlaylistController(videos, PlayOrders.Random, new Random(2), null, _ => true);
        Assert.Null(a.IsFreeElsewhere);
        Assert.NotNull(a.NextEntry());
        Assert.NotNull(b.NextEntry());
    }

    [Fact]
    public void AFailingMonitor_DoesNotAffectTheOthers()
    {
        IReadOnlyList<PlaylistEntry> videos = Mon.Videos(3);
        var broken = new PlaylistController(videos, PlayOrders.Sequential, new Random(1), null, _ => true);
        var healthy = new PlaylistController(videos, PlayOrders.Sequential, new Random(1), null, _ => true);
        bool gaveUp = false;
        for (int i = 0; i < 6 && !gaveUp; i++) gaveUp = broken.ReportError(videos[i % 3].Id, "decode error");
        Assert.True(gaveUp);
        Assert.Equal(0, healthy.ConsecutiveFailures);
        PlaylistEntry? next = healthy.NextEntry();
        Assert.NotNull(next);
        Assert.False(healthy.Health.ShouldSkip(next!.Id));
    }

    [Fact]
    public void AMonitorWithItsOwnList_OnlyEverGetsThoseVideos()
    {
        IReadOnlyList<PlaylistEntry> all = Mon.Videos(6);
        IReadOnlyList<PlaylistEntry> mine = all.Where(e => e.Id is "v2" or "v5").ToList();
        var c = new PlaylistController(mine, PlayOrders.Smart, new Random(3), null, _ => true);
        for (int i = 0; i < 30; i++) Assert.Contains(c.NextEntry()!.Id, new[] { "v2", "v5" });
    }
}

public sealed class MonitorWidgetAssignmentTests
{
    [Fact]
    public void WidgetLayoutsPerMonitor_SurviveTheMonitorBeingUnplugged()
    {
        WidgetSettings w = WidgetSettings.CreateDefault();
        w.CleanMode = false;
        WidgetLayout second = LayoutOps.NewLayout(w, "Second screen");
        LayoutOps.AssignMonitor(w, MonitorKeys.Make("\\\\.\\DISPLAY2", 1), second.Id);
        string json = JsonSerializer.Serialize(w);

        var loaded = JsonSerializer.Deserialize<WidgetSettings>(json)!;
        loaded.Normalize(); // the saver runs with only DISPLAY1 connected; nothing is dropped
        Assert.Equal(second.Id, loaded.MonitorLayouts["DISPLAY2"]);
        Assert.Equal("Second screen", loaded.LayoutFor("DISPLAY2").Name);
        Assert.Equal(loaded.ActiveLayout.Id, loaded.LayoutFor("DISPLAY1").Id);
    }

    [Fact]
    public void DifferentMonitors_ShowDifferentWidgets_AndAnUnknownMonitorUsesTheActiveLayout()
    {
        WidgetSettings w = WidgetSettings.CreateDefault();
        w.CleanMode = false;
        WidgetLayout second = LayoutOps.NewLayout(w, "Wall");
        LayoutOps.AddWidget(second, WidgetKind.Weather, ClockStyle.Minimal);
        LayoutOps.AssignMonitor(w, "DISPLAY2", second.Id);
        Assert.Contains(w.EffectiveWidgets("DISPLAY2"), x => x.Kind == WidgetKind.Weather);
        Assert.DoesNotContain(w.EffectiveWidgets("DISPLAY1"), x => x.Kind == WidgetKind.Weather);
        Assert.DoesNotContain(w.EffectiveWidgets("DISPLAY9"), x => x.Kind == WidgetKind.Weather);
    }

    [Fact]
    public void MonitorDetails_AreShownHonestly()
    {
        var m = new MonitorInfo(new Rect(0, 0, 2560, 1440), "\\\\.\\DISPLAY1", true, 0, 144, "DELL U2720Q");
        Assert.Equal("DELL U2720Q", m.DisplayName);
        Assert.Equal("2560 x 1440, 144 Hz, main", m.Detail());
        var unknown = new MonitorInfo(new Rect(0, 0, 1920, 1080), "\\\\.\\DISPLAY2", false, 1);
        Assert.Equal("DISPLAY2", unknown.DisplayName);
        Assert.Contains("refresh rate unknown", unknown.Detail());
        Assert.Equal("DISPLAY2", unknown.Key);
    }
}

public sealed class InputRulesTests
{
    [Theory]
    [InlineData(System.Windows.Input.Key.MediaPlayPause)]
    [InlineData(System.Windows.Input.Key.MediaNextTrack)]
    [InlineData(System.Windows.Input.Key.MediaPreviousTrack)]
    [InlineData(System.Windows.Input.Key.MediaStop)]
    [InlineData(System.Windows.Input.Key.VolumeUp)]
    [InlineData(System.Windows.Input.Key.VolumeDown)]
    [InlineData(System.Windows.Input.Key.VolumeMute)]
    public void MediaKeys_DoNotEndTheScreenSaver(System.Windows.Input.Key key) => Assert.True(InputRules.IsMediaKey(key));

    [Theory]
    [InlineData(System.Windows.Input.Key.A)]
    [InlineData(System.Windows.Input.Key.Space)]
    [InlineData(System.Windows.Input.Key.Escape)]
    [InlineData(System.Windows.Input.Key.Enter)]
    [InlineData(System.Windows.Input.Key.LeftCtrl)]
    public void EveryOtherKey_StillEndsIt(System.Windows.Input.Key key) => Assert.False(InputRules.IsMediaKey(key));
}

public sealed class SaverInputPolicyTests
{
    [Theory]
    [InlineData("mouse-move")]
    [InlineData("mousemove")]
    [InlineData("keydown:MediaPlayPause")]
    [InlineData("keydown:MediaTrackNext")]
    [InlineData("keydown:MediaTrackPrevious")]
    [InlineData("keydown:AudioVolumeUp")]
    public void PageInput_ThatMustNotEndTheSaver(string kind) => Assert.False(InputRules.PageInputEndsSaver(kind));

    [Theory]
    [InlineData("keydown:a")]
    [InlineData("keydown:Escape")]
    [InlineData("keydown: ")]
    [InlineData("mousedown")]
    [InlineData("wheel")]
    [InlineData("touchstart")]
    public void PageInput_ThatEndsTheSaver(string kind) => Assert.True(InputRules.PageInputEndsSaver(kind));

    [Theory]
    [InlineData(System.Windows.Input.Key.Escape)]
    [InlineData(System.Windows.Input.Key.A)]
    [InlineData(System.Windows.Input.Key.Space)]
    public void NormalKeysAndEscape_End(System.Windows.Input.Key key) => Assert.True(InputRules.KeyEndsSaver(key));

    [Fact]
    public void MediaKeys_DoNotEnd() => Assert.False(InputRules.KeyEndsSaver(System.Windows.Input.Key.MediaNextTrack));

    [Fact]
    public void ControlsMarkedKeepAlive_AndTheirChildren_DoNotEnd()
    {
        bool? result = null;
        var t = new System.Threading.Thread(() =>
        {
            var panel = new System.Windows.Controls.StackPanel();
            var button = new System.Windows.Controls.Button();
            panel.Children.Add(button);
            Assert.False(InputRules.IsOverKeepAlive(button));
            InputRules.SetKeepAlive(panel, true);
            result = InputRules.IsOverKeepAlive(button);
        });
        t.SetApartmentState(System.Threading.ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.True(result);
    }

    private static string Source(params string[] parts)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Drift"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir!, "src", "Drift" }.Concat(parts).ToArray()));
    }

    private static string Method(string code, string signature)
    {
        int start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start > 0, signature);
        int end = code.IndexOf("\n    }", start, StringComparison.Ordinal);
        int arrow = code.IndexOf("=>", start, StringComparison.Ordinal);
        int semi = code.IndexOf(';', start);
        return arrow > 0 && arrow < code.IndexOf('{', start) ? code[start..(semi + 1)] : code[start..end];
    }

    [Fact]
    public void TheSaverWindow_MouseMoveOnlyChangesTheCursor_UnlessTheUserChoseToEndOnMouseMove()
    {
        string code = Source("ScreenSaverWindow.xaml.cs");
        Assert.DoesNotContain("MouseMove +=", code);
        foreach (string signature in new[] { "private void OnCursorActivity", "private void WakeCursor" })
        {
            Assert.DoesNotContain("Exit", Method(code, signature));
        }

        // The pointer poll may end the saver only behind the user's option (off by default, so the Island can be used with the mouse).
        string poll = Method(code, "private void PollPointer");
        Assert.Single(Regex.Matches(poll, "Exit"));
        Assert.Contains("if (_settings.EndOnMouseMove && _mouseEnd.Observe(", poll);

        string wake = Method(code, "private void WakeCursor");
        Assert.Contains("Cursors.Arrow", wake);
        Assert.Contains("aeroCursor", wake);       // the page is told too, in case it is not given the mouse events
        Assert.Contains("Cursors.None", code);       // hidden again after a pause
        Assert.Contains("_cursorPoll.Start()", code); // the app watches the pointer itself
    }

    [Theory]
    [InlineData(int.MinValue, int.MinValue, 10, 10, false)] // the first reading is only a starting point
    [InlineData(10, 10, 10, 10, false)]
    [InlineData(10, 10, 11, 10, true)]
    [InlineData(10, 10, 10, 400, true)]
    public void ThePointerCountsAsMoved_OnlyWhenItIsSomewhereNew(int x0, int y0, int x1, int y1, bool expected) =>
        Assert.Equal(expected, CursorPolicy.Moved((x0, y0), (x1, y1)));

    [Fact]
    public void ThePointerHidesAfterTheSameTime_InTheWindowAndInThePage()
    {
        Assert.Equal(TimeSpan.FromSeconds(2.5), CursorPolicy.HideAfter);
        Assert.Contains("2500", Source("Playback", "PlayerHtml.cs"));
    }

    [Fact]
    public void TheVideoPageDoesNotRelayMouseMovement_ItOnlyTogglesTheCursor()
    {
        string page = Source("Playback", "PlayerHtml.cs");
        int a = page.IndexOf("// ---- cursor", StringComparison.Ordinal);
        int b = page.IndexOf("// ---- end cursor ----", StringComparison.Ordinal);
        Assert.True(a > 0 && b > a);
        string cursor = page[a..b];
        Assert.DoesNotContain("input(", cursor);
        Assert.DoesNotContain("hostPost", cursor);
        Assert.Contains("'default'", cursor);
        Assert.Contains("'none'", cursor);
        Assert.DoesNotContain("mouse-move", page);
        Assert.Contains("data-keep-alive", page);
    }
}
