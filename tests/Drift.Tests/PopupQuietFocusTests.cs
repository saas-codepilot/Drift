using System.IO;
using System.Text.Json;
using System.Windows;
using Drift.Audio;
using Drift.Dynamic;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

/// <summary>The track change popup: the decisions, on their own.</summary>
public sealed class TrackPopupLogicTests
{
    private static readonly DateTime T0 = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

    private static TrackPopup Warm(string firstSong = "A")
    {
        var p = new TrackPopup();
        Assert.Equal(PopupStep.None, p.Next(firstSong, true, true, false, false, T0, 5));
        return p; // the song that was already playing when Drift started
    }

    [Fact]
    public void TheSongAlreadyPlayingAtStartUp_IsNotANewTrack()
    {
        TrackPopup p = Warm("");
        Assert.Equal(PopupStep.None, p.Next("A", true, true, false, false, T0.AddSeconds(1), 5)); // Windows listed its players a moment late
        Assert.Equal(PopupStep.None, p.Next("A", true, true, false, false, T0.AddSeconds(8), 5));
        Assert.False(p.Active);
    }

    [Fact]
    public void ANewSong_OpensTheIsland_ThenClosesItAfterTheTime_Once()
    {
        TrackPopup p = Warm();
        DateTime t = T0.AddSeconds(10);
        Assert.Equal(PopupStep.Expand, p.Next("B", true, true, false, false, t, 5));
        Assert.True(p.Active);
        Assert.Equal(PopupStep.None, p.Next("B", true, true, true, false, t.AddSeconds(4.9), 5));
        Assert.Equal(PopupStep.Collapse, p.Next("B", true, true, true, false, t.AddSeconds(5), 5));
        Assert.False(p.Active);
        Assert.Equal(PopupStep.None, p.Next("B", true, true, false, false, t.AddSeconds(6), 5));
    }

    [Fact]
    public void APausedSong_ASettingOff_OrQuietTime_DoesNotPopUp()
    {
        TrackPopup paused = Warm();
        Assert.Equal(PopupStep.None, paused.Next("B", playing: false, true, false, false, T0.AddSeconds(10), 5));
        TrackPopup quiet = Warm();
        Assert.Equal(PopupStep.None, quiet.Next("B", true, allowed: false, false, false, T0.AddSeconds(10), 5));
    }

    [Fact]
    public void AnIslandTheUserAlreadyOpened_IsNeitherReopenedNorClosed()
    {
        TrackPopup p = Warm();
        DateTime t = T0.AddSeconds(10);
        Assert.Equal(PopupStep.None, p.Next("B", true, true, expanded: true, false, t, 5));
        Assert.False(p.Active);
        Assert.Equal(PopupStep.None, p.Next("B", true, true, true, false, t.AddSeconds(30), 5)); // it stays open: the user opened it
    }

    [Fact]
    public void WhenTheUserClosesThePopupThemselves_ItIsLeftClosed()
    {
        TrackPopup p = Warm();
        DateTime t = T0.AddSeconds(10);
        p.Next("B", true, true, false, false, t, 5);
        Assert.Equal(PopupStep.None, p.Next("B", true, true, expanded: false, false, t.AddSeconds(1), 5));
        Assert.False(p.Active);
    }

    [Fact]
    public void ASecondSongWhileItIsUp_ShowsTheNewOneForTheFullTime()
    {
        TrackPopup p = Warm();
        DateTime t = T0.AddSeconds(10);
        p.Next("B", true, true, false, false, t, 5);
        Assert.Equal(PopupStep.None, p.Next("C", true, true, true, false, t.AddSeconds(4), 5));
        Assert.Equal(PopupStep.None, p.Next("C", true, true, true, false, t.AddSeconds(8), 5)); // 4 s + 5 s from the second song
        Assert.Equal(PopupStep.Collapse, p.Next("C", true, true, true, false, t.AddSeconds(9.1), 5));
    }

    [Fact]
    public void WhileTheMouseIsOverIt_ItStaysOpen_AndClosesJustAfterTheMouseLeaves()
    {
        TrackPopup p = Warm();
        DateTime t = T0.AddSeconds(10);
        p.Next("B", true, true, false, false, t, 5);
        Assert.Equal(PopupStep.None, p.Next("B", true, true, true, hovered: true, t.AddSeconds(6), 5));
        Assert.Equal(PopupStep.None, p.Next("B", true, true, true, hovered: true, t.AddSeconds(20), 5));
        Assert.Equal(PopupStep.None, p.Next("B", true, true, true, hovered: false, t.AddSeconds(21), 5));
        Assert.Equal(PopupStep.Collapse, p.Next("B", true, true, true, hovered: false, t.AddSeconds(21.6), 5));
    }

    [Fact]
    public void WhenQuietTimeOrFocusBeginsWhileItIsUp_ItClosesAtOnce()
    {
        TrackPopup p = Warm();
        DateTime t = T0.AddSeconds(10);
        p.Next("B", true, true, false, false, t, 5);
        Assert.Equal(PopupStep.Collapse, p.Next("B", true, allowed: false, true, false, t.AddSeconds(1), 5));
        Assert.False(p.Active);
    }
}

/// <summary>Quiet Hours and the one policy that Quiet Hours and Focus Mode share.</summary>
[Collection("IslandStore")]
public sealed class QuietHoursTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public QuietHoursTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    private static TimeSpan At(int h, int m = 0) => new(h, m, 0);

    [Theory]
    [InlineData("22:00", true, 22, 0)]
    [InlineData("7:05", true, 7, 5)]
    [InlineData("07:05", true, 7, 5)]
    [InlineData(" 00:00 ", true, 0, 0)]
    [InlineData("23:59", true, 23, 59)]
    [InlineData("24:00", false, 0, 0)]
    [InlineData("12:60", false, 0, 0)]
    [InlineData("12:5", false, 0, 0)]
    [InlineData("noon", false, 0, 0)]
    [InlineData("", false, 0, 0)]
    [InlineData("1200", false, 0, 0)]
    [InlineData("-1:00", false, 0, 0)]
    public void TimesAreRead_Strictly(string text, bool ok, int h, int m)
    {
        Assert.Equal(ok, QuietHours.TryParse(text, out TimeSpan t));
        if (ok) Assert.Equal(At(h, m), t);
    }

    [Fact]
    public void AWindowAcrossMidnight_IsQuietLateAndEarly_NotInTheDay()
    {
        var q = new QuietHoursSettings { Enabled = true }; // 22:00 to 07:00
        Assert.True(QuietHours.IsActive(q, At(22)));   // the start is included
        Assert.True(QuietHours.IsActive(q, At(23, 30)));
        Assert.True(QuietHours.IsActive(q, At(0)));
        Assert.True(QuietHours.IsActive(q, At(6, 59)));
        Assert.False(QuietHours.IsActive(q, At(7)));   // the end is not
        Assert.False(QuietHours.IsActive(q, At(12)));
        Assert.False(QuietHours.IsActive(q, At(21, 59)));
    }

    [Fact]
    public void ADaytimeWindow_Works_AndEqualTimesMeanNoWindow_AndOffMeansOff()
    {
        var day = new QuietHoursSettings { Enabled = true, Start = "09:00", End = "17:00" };
        Assert.True(QuietHours.IsActive(day, At(9)));
        Assert.True(QuietHours.IsActive(day, At(16, 59)));
        Assert.False(QuietHours.IsActive(day, At(17)));
        Assert.False(QuietHours.IsActive(day, At(3)));
        var same = new QuietHoursSettings { Enabled = true, Start = "10:00", End = "10:00" };
        Assert.False(QuietHours.IsActive(same, At(10)));
        Assert.False(QuietHours.IsActive(same, At(15)));
        Assert.False(QuietHours.IsActive(new QuietHoursSettings { Enabled = false }, At(23)));
    }

    [Fact]
    public void PopupsAndEffects_CanBeMutedSeparately()
    {
        var q = new QuietHoursSettings { Enabled = true, MutePopups = true, MuteEffects = false };
        Assert.True(QuietHours.PopupsMuted(q, At(23)));
        Assert.False(QuietHours.EffectsMuted(q, At(23)));
        q.MutePopups = false;
        q.MuteEffects = true;
        Assert.False(QuietHours.PopupsMuted(q, At(23)));
        Assert.True(QuietHours.EffectsMuted(q, At(23)));
        Assert.False(QuietHours.EffectsMuted(q, At(12)));
    }

    [Fact]
    public void Settings_AreRepaired_AndOlderFilesGetTheDefaults()
    {
        var bad = new IslandSettings { TrackPopupSeconds = 0, QuietHours = new QuietHoursSettings { Start = "25:99", End = "later" }, Focus = new FocusModeSettings { Minutes = 9999, AmbientOpacity = double.NaN } };
        bad.Normalize();
        Assert.Equal(2, bad.TrackPopupSeconds);
        Assert.Equal("22:00", bad.QuietHours.Start);
        Assert.Equal("07:00", bad.QuietHours.End);
        Assert.Equal(FocusModeSettings.MaxMinutes, bad.Focus.Minutes);
        Assert.Equal(FocusModeSettings.DefaultAmbient, bad.Focus.AmbientOpacity);
        var loose = new IslandSettings { TrackPopupSeconds = 500, QuietHours = new QuietHoursSettings { Start = "7:05", End = "9:00" }, Focus = new FocusModeSettings { Minutes = 0, AmbientOpacity = 5 } };
        loose.Normalize();
        Assert.Equal(20, loose.TrackPopupSeconds);
        Assert.Equal("07:05", loose.QuietHours.Start);
        Assert.Equal(FocusModeSettings.MinMinutes, loose.Focus.Minutes);
        Assert.Equal(FocusModeSettings.MaxAmbient, loose.Focus.AmbientOpacity);

        var old = JsonSerializer.Deserialize<IslandSettings>("{\"DesktopEnabled\":true,\"PlayPauseShortcut\":\"Ctrl+Alt+P\"}")!; // a file from before these features
        old.Normalize();
        Assert.True(old.DesktopEnabled);
        Assert.True(old.TrackPopupEnabled);
        Assert.Equal(5, old.TrackPopupSeconds);
        Assert.False(old.QuietHours.Enabled);
        Assert.Equal(FocusModeSettings.DefaultMinutes, old.Focus.Minutes);
        Assert.True(old.Focus.HideIsland);
        Assert.False(old.Focus.KeepAmbient);
        var nulls = JsonSerializer.Deserialize<IslandSettings>("{\"QuietHours\":null,\"Focus\":null}")!;
        nulls.Normalize();
        Assert.NotNull(nulls.QuietHours);
        Assert.NotNull(nulls.Focus);
    }

    [Fact]
    public void TheNewSettings_AreSavedAndReadBack()
    {
        var s = new IslandSettings { TrackPopupEnabled = false, TrackPopupSeconds = 9 };
        s.QuietHours = new QuietHoursSettings { Enabled = true, Start = "23:15", End = "06:30", MutePopups = false, MuteEffects = true };
        s.Focus = new FocusModeSettings { Minutes = 50, LayoutId = "abc", HideIsland = false, KeepAmbient = true, AmbientOpacity = 0.5, EndWhenTimerEnds = false, AddTimer = false };
        IslandStore.Save(s);
        IslandSettings back = IslandStore.Load();
        Assert.False(back.TrackPopupEnabled);
        Assert.Equal(9, back.TrackPopupSeconds);
        Assert.True(back.QuietHours.Enabled);
        Assert.Equal("23:15", back.QuietHours.Start);
        Assert.Equal("06:30", back.QuietHours.End);
        Assert.False(back.QuietHours.MutePopups);
        Assert.Equal(50, back.Focus.Minutes);
        Assert.Equal("abc", back.Focus.LayoutId);
        Assert.False(back.Focus.HideIsland);
        Assert.True(back.Focus.KeepAmbient);
        Assert.Equal(0.5, back.Focus.AmbientOpacity);
        Assert.False(back.Focus.EndWhenTimerEnds);
        Assert.False(back.Focus.AddTimer);
    }

    private static FocusMode FocusFor(IslandSettings s) => new(() => s, WidgetSettings.CreateDefault, _ => Array.Empty<IDisposable>());

    [Fact]
    public void PopupsAreAllowed_OnlyWhenOn_NotQuiet_AndNotFocusing()
    {
        var s = new IslandSettings { QuietHours = new QuietHoursSettings { Enabled = true } };
        FocusMode focus = FocusFor(s);
        DateTime day = new(2026, 12, 6, 12, 0, 0), night = new(2026, 12, 6, 23, 0, 0);
        Assert.True(EffectsPolicy.PopupsAllowed(s, focus, day));
        Assert.False(EffectsPolicy.PopupsAllowed(s, focus, night));
        s.QuietHours.MutePopups = false;
        Assert.True(EffectsPolicy.PopupsAllowed(s, focus, night)); // quiet hours that do not mute popups
        s.TrackPopupEnabled = false;
        Assert.False(EffectsPolicy.PopupsAllowed(s, focus, day));
        s.TrackPopupEnabled = true;
        focus.Start();
        Assert.False(EffectsPolicy.PopupsAllowed(s, focus, day)); // never while focusing
        focus.Stop();
        Assert.True(EffectsPolicy.PopupsAllowed(s, null, day));
    }

    [Fact]
    public void Effects_FollowQuietHours_UnlessFocusModeDecides()
    {
        var s = new IslandSettings { QuietHours = new QuietHoursSettings { Enabled = true } };
        FocusMode focus = FocusFor(s);
        DateTime day = new(2026, 12, 6, 12, 0, 0), night = new(2026, 12, 6, 23, 0, 0);
        Assert.False(EffectsPolicy.EffectsOff(s, focus, day));
        Assert.True(EffectsPolicy.EffectsOff(s, focus, night));

        focus.Start(); // focusing without ambient visuals: off, even in the day
        Assert.True(EffectsPolicy.EffectsOff(s, focus, day));
        focus.Stop();

        s.Focus.KeepAmbient = true;
        focus.Start(); // focusing WITH ambient visuals: the user's explicit choice wins, even at night
        Assert.False(EffectsPolicy.EffectsOff(s, focus, night));
        Assert.False(EffectsPolicy.EffectsOff(s, focus, day));
        focus.Stop();
        Assert.True(EffectsPolicy.EffectsOff(s, focus, night)); // and quiet hours apply again afterwards
    }
}

[Collection("IslandStore")]
public sealed class FocusModeTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public FocusModeTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    private sealed class Gate : IDisposable
    {
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig
    {
        public IslandSettings Island = new();
        public WidgetSettings Widgets = WidgetSettings.CreateDefault();
        public DateTime Now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        public List<WidgetSettings> Shown = new();
        public List<Gate> Gates = new();
        public int EffectsCalls;
        public FocusMode Focus;

        public Rig()
        {
            Focus = new FocusMode(() => Island, () => Widgets, w =>
            {
                Shown.Add(w);
                var g = new Gate();
                Gates.Add(g);
                return new[] { g };
            }, () => Now, () => EffectsCalls++);
        }
    }

    [Fact]
    public void OneClick_ShowsAClockAndAFocusTimer_RunningNow_ForTheChosenTime()
    {
        var r = new Rig();
        r.Island.Focus.Minutes = 40;
        r.Focus.Start();
        Assert.True(r.Focus.Active);
        WidgetSettings shown = Assert.Single(r.Shown);
        Assert.False(shown.CleanMode);
        IReadOnlyList<WidgetConfig> widgets = shown.EffectiveWidgets(null);
        Assert.Contains(widgets, w => w.Kind == WidgetKind.Clock);
        WidgetConfig timer = Assert.Single(widgets, w => w.Kind == WidgetKind.FocusTimer);
        Assert.Equal(40, timer.FocusMinutes);
        Assert.True(TimerMath.IsRunning(timer));
        Assert.Equal(TimeSpan.FromMinutes(40), r.Focus.Remaining);
        Assert.Equal(r.Now.AddMinutes(40), r.Focus.EndsUtc);
    }

    [Fact]
    public void TheUsersOwnLayout_IsShownFromACopy_AndNeverChanged()
    {
        var r = new Rig();
        WidgetConfig date = ClockStyles.Create(WidgetKind.Date, ClockStyle.Minimal);
        WidgetConfig hidden = ClockStyles.Create(WidgetKind.Weather, ClockStyle.Digital);
        hidden.Visible = false;
        WidgetConfig ownTimer = ClockStyles.Create(WidgetKind.FocusTimer, ClockStyle.Digital);
        ownTimer.FocusMinutes = 10;
        var layout = new WidgetLayout { Name = "Work", Widgets = { date, hidden, ownTimer } };
        r.Widgets.Layouts.Add(layout);
        r.Island.Focus.LayoutId = layout.Id;
        r.Island.Focus.Minutes = 30;

        r.Focus.Start();
        IReadOnlyList<WidgetConfig> widgets = r.Shown.Single().EffectiveWidgets(null);
        Assert.Contains(widgets, w => w.Kind == WidgetKind.Date);
        Assert.DoesNotContain(widgets, w => w.Kind == WidgetKind.Weather); // a widget the user hid stays hidden
        Assert.DoesNotContain(widgets, w => w.Kind == WidgetKind.Clock);   // only what the layout has
        WidgetConfig timer = Assert.Single(widgets, w => w.Kind == WidgetKind.FocusTimer);
        Assert.Equal(30, timer.FocusMinutes);
        Assert.True(TimerMath.IsRunning(timer));

        // the saved layout is exactly as it was
        Assert.Equal(10, ownTimer.FocusMinutes);
        Assert.False(TimerMath.IsRunning(ownTimer));
        Assert.Equal(3, layout.Widgets.Count);
        Assert.Same(layout, r.Widgets.Layouts.Last());
    }

    [Fact]
    public void ATimerIsAdded_OnlyWhenTheLayoutHasNone_AndOnlyWhenAsked()
    {
        var r = new Rig();
        var layout = new WidgetLayout { Name = "Plain", Widgets = { ClockStyles.Create(WidgetKind.Date, ClockStyle.Minimal) } };
        r.Widgets.Layouts.Add(layout);
        r.Island.Focus.LayoutId = layout.Id;
        r.Island.Focus.AddTimer = false;
        r.Focus.Start();
        Assert.DoesNotContain(r.Shown.Single().EffectiveWidgets(null), w => w.Kind == WidgetKind.FocusTimer);
        r.Focus.Stop();

        r.Island.Focus.AddTimer = true;
        r.Focus.Start();
        Assert.Single(r.Shown.Last().EffectiveWidgets(null), w => w.Kind == WidgetKind.FocusTimer);
        Assert.Single(layout.Widgets); // still just the date in the saved layout
    }

    [Fact]
    public void AnUnknownLayoutId_FallsBackToTheBuiltInOne()
    {
        var r = new Rig();
        r.Island.Focus.LayoutId = "deleted-layout";
        r.Focus.Start();
        IReadOnlyList<WidgetConfig> widgets = r.Shown.Single().EffectiveWidgets(null);
        Assert.Contains(widgets, w => w.Kind == WidgetKind.Clock);
        Assert.Contains(widgets, w => w.Kind == WidgetKind.FocusTimer);
    }

    [Fact]
    public void StartAndStop_ShowAndCloseTheWidgets_TellTheEffects_AndRaiseChanged()
    {
        var r = new Rig();
        int changed = 0;
        r.Focus.Changed += () => changed++;
        r.Focus.Start();
        r.Focus.Start(); // a second click while on does nothing more
        Assert.Single(r.Gates);
        Assert.Equal(1, r.EffectsCalls);
        Assert.Equal(1, changed);
        Assert.False(r.Gates[0].Disposed);

        r.Focus.Stop();
        Assert.False(r.Focus.Active);
        Assert.True(r.Gates[0].Disposed);
        Assert.Equal(2, r.EffectsCalls);
        Assert.Equal(2, changed);
        Assert.Null(r.Focus.EndsUtc);
        Assert.Equal(TimeSpan.Zero, r.Focus.Remaining);
        r.Focus.Stop(); // and ending twice is harmless
        Assert.Equal(2, changed);

        r.Focus.Toggle();
        Assert.True(r.Focus.Active);
        r.Focus.Toggle();
        Assert.False(r.Focus.Active);
    }

    [Fact]
    public void WhenTheTimeIsUp_ItEndsByItself_Once_AndSaysSo()
    {
        var r = new Rig();
        r.Island.Focus.Minutes = 25;
        int finished = 0;
        r.Focus.Finished += () => finished++;
        r.Focus.Start();
        r.Now = r.Now.AddMinutes(24).AddSeconds(59);
        r.Focus.Tick();
        Assert.True(r.Focus.Active);
        Assert.Equal(TimeSpan.FromSeconds(1), r.Focus.Remaining);
        r.Now = r.Now.AddSeconds(1);
        r.Focus.Tick();
        Assert.False(r.Focus.Active);
        Assert.True(r.Gates[0].Disposed);
        Assert.Equal(1, finished);
        r.Focus.Tick();
        Assert.Equal(1, finished);
    }

    [Fact]
    public void WithTheAutoEndSwitchedOff_TheTimeRunningOutDoesNotEndIt()
    {
        var r = new Rig();
        r.Island.Focus.EndWhenTimerEnds = false;
        r.Focus.Start();
        r.Now = r.Now.AddHours(3);
        r.Focus.Tick();
        Assert.True(r.Focus.Active);
        Assert.Equal(TimeSpan.Zero, r.Focus.Remaining);
        r.Focus.Stop();
        Assert.False(r.Focus.Active);
    }

    [Fact]
    public void WhatItHides_AndHowStrongTheAmbientVisualsAre_FollowTheSettings()
    {
        var r = new Rig();
        Assert.False(r.Focus.HidesIsland); // not focusing: nothing is hidden
        Assert.False(r.Focus.KeepsAmbient);
        Assert.Equal(1.0, r.Focus.AmbientScale);

        r.Focus.Start();
        Assert.True(r.Focus.HidesIsland);
        Assert.False(r.Focus.KeepsAmbient);
        Assert.Equal(1.0, r.Focus.AmbientScale);
        r.Focus.Stop();

        r.Island.Focus.HideIsland = false;
        r.Island.Focus.KeepAmbient = true;
        r.Island.Focus.AmbientOpacity = 0.4;
        r.Focus.Start();
        Assert.False(r.Focus.HidesIsland);
        Assert.True(r.Focus.KeepsAmbient);
        Assert.Equal(0.4, r.Focus.AmbientScale);
        int before = r.EffectsCalls;
        r.Focus.SettingsEdited(); // the strength was changed while it is on
        Assert.Equal(before + 1, r.EffectsCalls);
        r.Focus.Stop();
        Assert.Equal(1.0, r.Focus.AmbientScale);
        before = r.EffectsCalls;
        r.Focus.SettingsEdited(); // not focusing: nothing to refresh
        Assert.Equal(before, r.EffectsCalls);
    }

    [Fact]
    public void IfTheWidgetsCannotBeShown_TheModeStillWorks()
    {
        var island = new IslandSettings();
        var f = new FocusMode(() => island, WidgetSettings.CreateDefault, _ => throw new InvalidOperationException("no screen"));
        f.Start();
        Assert.True(f.Active);
        Assert.True(f.HidesIsland);
        f.Stop();
        Assert.False(f.Active);
    }

    [Fact]
    public void ABrokenIslandFileValue_NeverBreaksStartingIt()
    {
        var r = new Rig();
        r.Island.Focus.Minutes = 0; // normalised on start
        r.Focus.Start();
        Assert.Equal(TimeSpan.FromMinutes(FocusModeSettings.MinMinutes), r.Focus.Remaining);
    }
}

/// <summary>The visual effects (edge glow, floating visualizer) stepping aside for Quiet Hours or Focus Mode.</summary>
public sealed class EffectsSteppingAsideTests
{
    private sealed class Surface : IModeSurface
    {
        public bool Aside, Shown;
        public int Refreshes, AsideCalls;
        public void Place(Rect pixels) { }
        public void Show() => Shown = true;
        public void Refresh() => Refreshes++;
        public void StepAside(bool aside) { Aside = aside; AsideCalls++; }
        public void Dispose() { }
    }

    private static (AudioStudio Studio, VisualizerModes Modes, List<Surface> Edges, Surface Floating, bool[] Off) Rig(bool edge, bool floating)
    {
        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        studio.Settings.Edge.Enabled = edge;
        studio.Settings.Edge.AllMonitors = false;
        studio.Settings.Floating.Enabled = floating;
        var edges = new List<Surface>();
        var float1 = new Surface();
        var off = new[] { false };
        var monitors = new List<MonitorInfo> { new(new Rect(0, 0, 1920, 1080), @"\\.\DISPLAY1", true, 0, 60) };
        var modes = new VisualizerModes(studio, () => monitors, (_, _) => float1, () => { var s = new Surface(); edges.Add(s); return s; },
            somethingInFront: () => false, screenSaverRunning: () => false, effectsOff: () => off[0]);
        modes.Apply();
        return (studio, modes, edges, float1, off);
    }

    [Fact]
    public void WhenEffectsAreOff_TheEdgeAndTheFloatingWindowStepAside()
    {
        var (_, modes, edges, floating, off) = Rig(edge: true, floating: true);
        Assert.Single(edges);
        Assert.False(edges[0].Aside);
        Assert.False(floating.Aside);
        Assert.False(modes.EdgeSteppedAside);

        off[0] = true; // quiet hours begin
        modes.CheckFront();
        Assert.True(edges[0].Aside);
        Assert.True(floating.Aside);
        Assert.True(modes.EdgeSteppedAside);
    }

    [Fact]
    public void WhenQuietHoursEnd_TheEffectsComeBack_AtOnceWhenAskedTo()
    {
        var (_, modes, edges, floating, off) = Rig(edge: true, floating: true);
        off[0] = true;
        modes.CheckFront();
        off[0] = false;
        modes.EffectsChanged(); // Focus Mode ended or the user changed the hours
        Assert.False(edges[0].Aside);
        Assert.False(floating.Aside);
        Assert.False(modes.EdgeSteppedAside);
        Assert.True(edges[0].Refreshes > 0);
        Assert.True(floating.Refreshes > 0);
    }

    [Fact]
    public void WhenQuietHoursEndOnTheirOwn_TheEdgeWaitsForTwoClearChecks_ThenReturns()
    {
        var (_, modes, edges, _, off) = Rig(edge: true, floating: false);
        off[0] = true;
        modes.CheckFront();
        off[0] = false;
        modes.CheckFront();
        Assert.True(edges[0].Aside); // one clear check is not enough (the same rule as for a full-screen app)
        modes.CheckFront();
        Assert.False(edges[0].Aside);
    }

    [Fact]
    public void WithEffectsAllowed_NothingIsHiddenAndNothingIsCalled()
    {
        var (_, modes, edges, floating, _) = Rig(edge: true, floating: true);
        modes.CheckFront();
        modes.CheckFront();
        Assert.Equal(0, edges[0].AsideCalls);
        Assert.Equal(0, floating.AsideCalls);
    }

    [Fact]
    public void ALoneFloatingWindow_IsHiddenToo()
    {
        var (_, modes, edges, floating, off) = Rig(edge: false, floating: true);
        Assert.Empty(edges);
        off[0] = true;
        modes.CheckFront();
        Assert.True(floating.Aside);
        off[0] = false;
        modes.CheckFront();
        Assert.False(floating.Aside); // the floating window has no wait: it comes straight back
    }

    [Fact]
    public void AmbientScale_DefaultsToNoChange()
    {
        Assert.Equal(1.0, ModeEffects.AmbientScale());
    }
}

/// <summary>The popup, Quiet Hours and Focus Mode acting on a real Island window.</summary>
[Collection("IslandStore")]
public sealed class IslandPopupWindowTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public IslandPopupWindowTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    private sealed class Rig
    {
        public readonly IslandSettings Settings = new() { HideWhenNoMedia = false, AutoHide = false, TrackPopupSeconds = 5 };
        public readonly FakeBackend Backend = new();
        public readonly MediaSessionService Service;
        public readonly FocusMode Focus;
        public readonly IslandWindow Window;
        public DateTime T = DateTime.UtcNow;
        public DateTime Local = new(2026, 12, 6, 12, 0, 0);

        public Rig()
        {
            Service = new MediaSessionService(Backend, TimeSpan.Zero);
            Focus = new FocusMode(() => Settings, WidgetSettings.CreateDefault, _ => Array.Empty<IDisposable>(), () => T);
            Window = new IslandWindow(new Rect(0, 0, 1920, 1080), Settings, Service, true) { Focus = Focus, Clock = () => T, LocalClock = () => Local, HoverForTest = false };
        }

        public bool Expanded => Window.View.Expanded;

        public void Play(string title)
        {
            Backend.Sessions = new List<MediaSessionInfo> { DynamicFixtures.Session("Spotify.exe", title) };
            Service.RefreshAsync().GetAwaiter().GetResult();
        }

        public void Tick(double advanceSeconds = 0)
        {
            T = T.AddSeconds(advanceSeconds);
            Window.TickForTest();
        }

        /// <summary>The first look at a song that was already playing, then a few seconds, so the next song counts as new.</summary>
        public void StartUpWith(string title)
        {
            Play(title);
            Tick();
            Tick(TrackPopup.WarmupSeconds + 1);
        }
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void ANewSong_OpensTheIsland_ThenItGoesBackToCompact()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.StartUpWith("Song A");
            Assert.False(r.Expanded); // the song already playing is not a popup

            r.Play("Song B");
            r.Tick(1);
            Assert.True(r.Expanded);
            Assert.Contains("Song B", r.Window.View.TitleText); // the new song is what the opened Island shows

            r.Tick(3);
            Assert.True(r.Expanded);
            r.Tick(2.5);
            Assert.False(r.Expanded);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void WithThePopupSwitchedOff_NothingOpens()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.Settings.TrackPopupEnabled = false;
            r.StartUpWith("Song A");
            r.Play("Song B");
            r.Tick(1);
            Assert.False(r.Expanded);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void SwitchingThePopupOff_WhileItIsOpen_ClosesIt()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.StartUpWith("Song A");
            r.Play("Song B");
            r.Tick(1);
            Assert.True(r.Expanded);
            r.Settings.TrackPopupEnabled = false; // switched off in Dynamic Studio meanwhile
            r.Tick(0.5);
            Assert.False(r.Expanded);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void DuringQuietHours_NothingOpens_AndAfterThemItDoes()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.Settings.QuietHours = new QuietHoursSettings { Enabled = true }; // 22:00 to 07:00
            r.Local = new DateTime(2026, 12, 6, 23, 0, 0);
            r.StartUpWith("Song A");
            r.Play("Song B");
            r.Tick(1);
            Assert.False(r.Expanded);

            r.Local = new DateTime(2026, 12, 7, 8, 0, 0);
            r.Play("Song C");
            r.Tick(1);
            Assert.True(r.Expanded);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void WhenQuietHoursBeginWhileItIsOpen_ItClosesAtOnce()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.Settings.QuietHours = new QuietHoursSettings { Enabled = true };
            r.Local = new DateTime(2026, 12, 6, 21, 59, 30);
            r.StartUpWith("Song A");
            r.Play("Song B");
            r.Tick(1);
            Assert.True(r.Expanded);
            r.Local = new DateTime(2026, 12, 6, 22, 0, 30);
            r.Tick(0.5);
            Assert.False(r.Expanded);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void AnIslandTheUserOpened_StaysOpen_AfterANewSong()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.StartUpWith("Song A");
            r.Window.View.Expanded = true; // the user opened it
            r.Play("Song B");
            r.Tick(1);
            r.Tick(30);
            Assert.True(r.Expanded);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void IfTheUserClosesThePopup_ItStaysClosed()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.StartUpWith("Song A");
            r.Play("Song B");
            r.Tick(1);
            Assert.True(r.Expanded);
            r.Window.View.Expanded = false; // clicked closed
            r.Tick(1);
            r.Tick(10);
            Assert.False(r.Expanded);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void FocusMode_HidesTheIsland_AndNoPopupOpens_AndTheShortcutStillBringsItBack()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.StartUpWith("Song A");
            r.Tick();
            Assert.True(r.Window.IsShown);

            r.Focus.Start();
            r.Play("Song B");
            r.Tick(1);
            Assert.False(r.Window.IsShown);
            Assert.False(r.Expanded);

            r.Window.ForceShown(); // the user asks for the Island with the shortcut: that is explicit
            r.Tick();
            Assert.True(r.Window.IsShown);

            r.Focus.Stop();
            r.Tick(1);
            Assert.True(r.Window.IsShown);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void FocusModeThatKeepsTheIsland_LeavesItVisible_ButStillNoPopup()
    {
        DynamicFixtures.Sta(() =>
        {
            var r = new Rig();
            r.Settings.Focus.HideIsland = false;
            r.StartUpWith("Song A");
            r.Focus.Start();
            r.Play("Song B");
            r.Tick(1);
            Assert.True(r.Window.IsShown);
            Assert.False(r.Expanded);
        });
    }
}

/// <summary>The three Dynamic Studio sections.</summary>
[Collection("IslandStore")]
public sealed class ComfortRowsTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public ComfortRowsTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheStudio_HasAllThreeSections()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new DynamicStudioView();
            Assert.NotNull(studio.PopupRow);
            Assert.NotNull(studio.QuietRow);
            Assert.NotNull(studio.FocusRow);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void ThePopupRow_ShowsAndSaves_TheSwitchAndTheTime()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings();
            var row = new TrackPopupRow(() => s);
            row.Reload();
            Assert.True(row.IsOn);
            Assert.Equal(5, row.SecondsShown);

            row.ApplyForTest(true, 12);
            Assert.Equal(12, s.TrackPopupSeconds);
            Assert.Equal(12, IslandStore.Load().TrackPopupSeconds);

            row.ApplyForTest(false, 12);
            Assert.False(s.TrackPopupEnabled);
            Assert.False(IslandStore.Load().TrackPopupEnabled);
            Assert.False(row.SecondsEnabled);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheQuietHoursRow_SavesGoodTimes_AndRefusesBadOnes_WithoutLosingTheOldOnes()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings();
            int refreshed = 0;
            var now = new DateTime(2026, 12, 6, 23, 0, 0);
            var row = new QuietHoursRow(() => s, () => now, () => refreshed++);
            row.Reload();
            Assert.Equal("22:00", row.StartText);
            Assert.Contains("off", row.NoteText);

            Assert.True(row.ApplyForTest(true, "21:30", "6:15", mutePopups: true, muteEffects: false));
            Assert.True(s.QuietHours.Enabled);
            Assert.Equal("21:30", s.QuietHours.Start);
            Assert.Equal("06:15", s.QuietHours.End);
            Assert.False(s.QuietHours.MuteEffects);
            Assert.Equal("06:15", row.EndText); // shown the way it is saved
            Assert.Equal("21:30", IslandStore.Load().QuietHours.Start);
            Assert.Equal(1, refreshed); // the glow was told
            Assert.Contains("Quiet right now", row.NoteText);

            Assert.False(row.ApplyForTest(true, "25:00", "07:00"));
            Assert.Equal("21:30", s.QuietHours.Start); // the old times are kept
            Assert.Contains("24-hour", row.NoteText);
            Assert.Equal(1, refreshed);

            now = new DateTime(2026, 12, 6, 12, 0, 0);
            Assert.True(row.ApplyForTest(true, "21:30", "06:15"));
            Assert.Contains("Not quiet right now", row.NoteText);
            Assert.True(row.ApplyForTest(true, "10:00", "10:00"));
            Assert.Contains("no quiet hours", row.NoteText);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheFocusRow_ListsTheLayouts_SavesTheChoices_AndStartsAndEndsFocus()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings();
            var layout = new WidgetLayout { Name = "Deep work", Widgets = { ClockStyles.Create(WidgetKind.Date, ClockStyle.Minimal) } };
            var widgets = new WidgetSettings { Layouts = { layout }, ActiveLayoutId = layout.Id };
            int shown = 0;
            var focus = new FocusMode(() => s, () => widgets, _ => { shown++; return Array.Empty<IDisposable>(); });
            var row = new FocusModeRow(() => s, () => focus, () => widgets.Layouts);
            row.Reload();
            Assert.Equal(new[] { "Clock and timer (built in)", "Deep work" }, row.LayoutNames);
            Assert.Equal("Start Focus Mode", row.ButtonText);

            row.ChooseLayoutForTest("Deep work");
            Assert.Equal(layout.Id, s.Focus.LayoutId);
            row.SetForTest(minutes: 45, hideIsland: false, ambient: true, strengthPercent: 50, end: false, addTimer: false);
            FocusModeSettings saved = IslandStore.Load().Focus;
            Assert.Equal(45, saved.Minutes);
            Assert.False(saved.HideIsland);
            Assert.True(saved.KeepAmbient);
            Assert.Equal(0.5, saved.AmbientOpacity);
            Assert.False(saved.EndWhenTimerEnds);
            Assert.False(saved.AddTimer);
            Assert.Equal(layout.Id, saved.LayoutId);

            row.Toggle();
            Assert.True(focus.Active);
            Assert.Equal(1, shown);
            Assert.Equal("End Focus Mode", row.ButtonText);
            Assert.Contains("Focus Mode is on", row.NoteText);
            row.Toggle();
            Assert.False(focus.Active);
            Assert.Equal("Start Focus Mode", row.ButtonText);

            row.Reload(); // the saved choice comes back
            Assert.Equal(layout.Id, s.Focus.LayoutId);
        });
    }
}
