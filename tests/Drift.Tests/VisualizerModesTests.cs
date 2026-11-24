using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drift.Audio;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

public class VisualizerPresetLibraryTests
{
    private static VisualizerSettings Fresh() => new();

    [Fact]
    public void TheLibrary_HasPolishedDistinctPresets_ForEveryStyle()
    {
        Assert.True(VisualizerPresets.BuiltIn.Count >= 10);
        Assert.Equal(VisualizerPresets.BuiltIn.Count, VisualizerPresets.BuiltIn.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach ((string key, string _) in VisualizerSettings.Styles) Assert.Contains(VisualizerPresets.BuiltIn, p => p.Style == key);
        foreach (VisualizerPreset p in VisualizerPresets.BuiltIn)
        {
            Assert.True(VisualizerSettings.IsStyle(p.Style), p.Name);
            VisualizerPreset n = p.Normalized();
            Assert.Equal(p.Sensitivity, n.Sensitivity); // already inside the allowed ranges: nothing is silently changed
            Assert.Equal(p.Smoothing, n.Smoothing);
            Assert.Equal(p.MinHz, n.MinHz);
            Assert.Equal(p.MaxHz, n.MaxHz);
            Assert.Equal(p.Speed, n.Speed);
            Assert.Equal(p.BeatReaction, n.BeatReaction);
            Assert.Equal(p.ColorMode, n.ColorMode);
        }

        // distinct: no two presets are the same look
        foreach (VisualizerPreset a in VisualizerPresets.BuiltIn)
            foreach (VisualizerPreset b in VisualizerPresets.BuiltIn.Where(x => x != a)) Assert.False(a.SameAs(b.ToSettings()), a.Name + " = " + b.Name);
        Assert.True(VisualizerPresets.Find(Fresh(), VisualizerPresets.DefaultName)!.SameAs(Fresh())); // the Classic look is the default look
    }

    [Fact]
    public void ApplyingAPreset_CopiesEverythingItDefines_AndNothingElse()
    {
        VisualizerSettings v = Fresh();
        v.Fps = 30;
        v.PowerSaver = true;
        v.ShowInIsland = true;
        v.Custom.Add(new VisualizerPreset("Mine", "edge", 2, 0.1, 100, 9000, 2, 0.1, "single", "#00FF00", false));
        Assert.True(VisualizerPresets.Apply(v, "Deep Bass"));
        VisualizerPreset p = VisualizerPresets.Find(Fresh(), "Deep Bass")!;
        Assert.Equal("Deep Bass", v.Preset);
        Assert.Equal(p.Style, v.Style);
        Assert.Equal(p.Sensitivity, v.Sensitivity);
        Assert.Equal(p.Smoothing, v.Smoothing);
        Assert.Equal(p.MinHz, v.MinHz);
        Assert.Equal(p.MaxHz, v.MaxHz);
        Assert.Equal(p.Speed, v.Speed);
        Assert.Equal(p.BeatReaction, v.BeatReaction);
        Assert.Equal(p.ColorMode, v.ColorMode);
        Assert.Equal(p.SingleColor, v.SingleColor);
        Assert.Equal(p.ArtworkColors, v.ArtworkColors);
        Assert.Equal(30, v.Fps);
        Assert.True(v.PowerSaver);
        Assert.True(v.ShowInIsland);
        Assert.Single(v.Custom);
        Assert.False(VisualizerPresets.Apply(v, "No such preset"));
        Assert.Equal("Deep Bass", v.Preset);
    }

    [Fact]
    public void ChangingASetting_MarksThePresetChanged_AndResetBringsItBack()
    {
        VisualizerSettings v = Fresh();
        VisualizerPresets.Apply(v, "Aurora Night");
        Assert.False(VisualizerPresets.IsModified(v));
        v.Sensitivity += 0.5;
        Assert.True(VisualizerPresets.IsModified(v));
        VisualizerPresets.Reset(v);
        Assert.False(VisualizerPresets.IsModified(v));
        v.SingleColor = "#123456";
        v.ColorMode = "single";
        Assert.True(VisualizerPresets.IsModified(v));
    }

    [Fact]
    public void CustomPresets_AreCreated_Overwritten_AndKeepEveryValue()
    {
        VisualizerSettings v = Fresh();
        v.Style = "particles";
        v.Sensitivity = 2.5;
        v.Smoothing = 0.3;
        v.MinHz = 80;
        v.MaxHz = 9000;
        v.Speed = 1.7;
        v.BeatReaction = 0.2;
        v.ColorMode = "single";
        v.SingleColor = "#12AB34";
        v.ArtworkColors = false;
        Assert.Null(VisualizerPresets.SaveCustom(v, "  Party  "));
        Assert.Equal("Party", v.Preset);
        Assert.Single(v.Custom);
        VisualizerPresets.Apply(v, "Minimal Mono");
        Assert.True(VisualizerPresets.Apply(v, "Party"));
        Assert.Equal(("particles", 2.5, 0.3, 80.0, 9000.0, 1.7, 0.2, "single", "#12AB34", false),
            (v.Style, v.Sensitivity, v.Smoothing, v.MinHz, v.MaxHz, v.Speed, v.BeatReaction, v.ColorMode, v.SingleColor.ToUpperInvariant(), v.ArtworkColors));

        v.Sensitivity = 3;
        Assert.Null(VisualizerPresets.SaveCustom(v, "party")); // the same name (any case) overwrites
        Assert.Single(v.Custom);
        VisualizerPresets.Apply(v, "Minimal Mono");
        VisualizerPresets.Apply(v, "Party");
        Assert.Equal(3, v.Sensitivity);
    }

    [Fact]
    public void BadNames_AreRefused_AndBuiltInsAreProtected()
    {
        VisualizerSettings v = Fresh();
        Assert.NotNull(VisualizerPresets.SaveCustom(v, "   "));
        Assert.NotNull(VisualizerPresets.SaveCustom(v, new string('x', 33)));
        Assert.NotNull(VisualizerPresets.SaveCustom(v, "deep bass"));
        Assert.Empty(v.Custom);
        Assert.NotNull(VisualizerPresets.Delete(v, "Deep Bass"));
        Assert.NotNull(VisualizerPresets.Rename(v, "Deep Bass", "Other"));
        Assert.Equal(VisualizerPresets.BuiltIn.Count, VisualizerPresets.Names(v).Count());
    }

    [Fact]
    public void Duplicate_CopiesABuiltInPreset_ThatCanThenBeChangedWithoutTouchingTheOriginal()
    {
        VisualizerSettings v = Fresh();
        Assert.Null(VisualizerPresets.Duplicate(v, "Warp Tunnel", "My tunnel"));
        Assert.Equal("My tunnel", v.Preset);
        VisualizerPreset copy = v.Custom.Single();
        Assert.Equal("tunnel", copy.Style);
        copy.Sensitivity = 0.4;
        Assert.Equal(1.2, VisualizerPresets.Find(Fresh(), "Warp Tunnel")!.Sensitivity);
        Assert.NotNull(VisualizerPresets.Duplicate(v, "Warp Tunnel", "My tunnel")); // the name is taken
        Assert.NotNull(VisualizerPresets.Duplicate(v, "Warp Tunnel", "Deep Bass"));
        Assert.True(VisualizerPresets.Names(v).Contains("My tunnel"));
        Assert.NotNull(VisualizerPresets.Duplicate(v, "missing", "x"));
    }

    [Fact]
    public void SuggestedCopyNames_AreFree_AndShortEnough()
    {
        VisualizerSettings v = Fresh();
        Assert.Equal("Edge Glow copy", VisualizerPresets.SuggestCopyName(v, "Edge Glow"));
        VisualizerPresets.Duplicate(v, "Edge Glow", "Edge Glow copy");
        Assert.Equal("Edge Glow copy 2", VisualizerPresets.SuggestCopyName(v, "Edge Glow"));
        Assert.True(VisualizerPresets.SuggestCopyName(v, new string('y', 32)).Length <= VisualizerPresets.MaxNameLength);
    }

    [Fact]
    public void Rename_And_Delete_KeepTheSelectionConsistent()
    {
        VisualizerSettings v = Fresh();
        VisualizerPresets.SaveCustom(v, "One");
        VisualizerPresets.SaveCustom(v, "Two");
        Assert.NotNull(VisualizerPresets.Rename(v, "One", "two")); // taken
        Assert.Null(VisualizerPresets.Rename(v, "Two", "Three"));
        Assert.Equal("Three", v.Preset);
        Assert.Null(VisualizerPresets.Delete(v, "Three"));
        Assert.Equal(VisualizerPresets.DefaultName, v.Preset);
        Assert.Equal(new[] { "One" }, v.Custom.Select(p => p.Name));
        Assert.NotNull(VisualizerPresets.Delete(v, "Three"));
    }

    [Fact]
    public void Step_MovesThroughBuiltInAndCustomPresets_AndWraps()
    {
        VisualizerSettings v = Fresh();
        VisualizerPresets.SaveCustom(v, "Last");
        VisualizerPresets.Apply(v, "Last");
        Assert.Equal(VisualizerPresets.DefaultName, VisualizerPresets.Step(v, 1));
        Assert.Equal(VisualizerPresets.BuiltIn[^1].Name, VisualizerPresets.Step(v, -1));
        VisualizerPresets.Apply(v, VisualizerPresets.DefaultName);
        Assert.Equal("Last", VisualizerPresets.Step(v, -1));
    }

    [Fact]
    public void Presets_AndModes_AreSaved_AndComeBack()
    {
        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var store = new AudioStudioStore(path);
        VisualizerSettings v = store.Settings.Visualizer;
        v.Style = "aurora";
        VisualizerPresets.SaveCustom(v, "Saved");
        store.Settings.Floating = new FloatingModeSettings { Enabled = true, HasPosition = true, Left = -1800, Top = 40, Width = 400, Height = 150, Opacity = 0.7, AlwaysOnTop = false };
        store.Settings.Edge = new EdgeModeSettings { Enabled = true, AllMonitors = false, Opacity = 0.5 };
        store.Save();
        AudioStudioSettings back = new AudioStudioStore(path).Settings;
        Assert.Equal("Saved", back.Visualizer.Preset);
        Assert.Equal("aurora", back.Visualizer.Custom.Single().Style);
        Assert.Equal((true, true, -1800, 40, 400, 150, false), (back.Floating.Enabled, back.Floating.HasPosition, back.Floating.Left, back.Floating.Top, back.Floating.Width, back.Floating.Height, back.Floating.AlwaysOnTop));
        Assert.Equal(0.7, back.Floating.Opacity, 3);
        Assert.Equal((true, false), (back.Edge.Enabled, back.Edge.AllMonitors));
        Assert.Equal(0.5, back.Edge.Opacity, 3);
    }

    [Fact]
    public void BadSavedPresetsAndModes_AreCorrected()
    {
        var s = new AudioStudioSettings();
        s.Visualizer.Custom.Add(new VisualizerPreset("Deep Bass", "bars", 1, 0.5, 30, 16000, 1, 0.5, "drift", "#FFFFFF", true));
        s.Visualizer.Custom.Add(new VisualizerPreset("Ok", "nonsense", 99, 5, 1, 1, 50, 9, "weird", "not a colour", true));
        s.Visualizer.Custom.Add(new VisualizerPreset("ok", "bars", 1, 0.5, 30, 16000, 1, 0.5, "drift", "#FFFFFF", true));
        s.Visualizer.Custom.Add(new VisualizerPreset("", "bars", 1, 0.5, 30, 16000, 1, 0.5, "drift", "#FFFFFF", true));
        s.Visualizer.Preset = "  ";
        s.Floating = new FloatingModeSettings { Width = 5, Height = 999999, Left = int.MaxValue, Opacity = double.NaN };
        s.Edge = new EdgeModeSettings { Opacity = 7 };
        s.Normalize();
        Assert.Equal(new[] { "Ok" }, s.Visualizer.Custom.Select(p => p.Name));
        VisualizerPreset ok = s.Visualizer.Custom[0];
        Assert.Equal("bars", ok.Style);
        Assert.InRange(ok.Sensitivity, 0.25, 4);
        Assert.InRange(ok.Smoothing, 0, 0.95);
        Assert.Equal("drift", ok.ColorMode);
        Assert.Equal(VisualizerPresets.DefaultName, s.Visualizer.Preset);
        Assert.Equal(FloatingModeSettings.MinWidth, s.Floating.Width);
        Assert.Equal(8000, s.Floating.Height);
        Assert.InRange(s.Floating.Left, -40000, 40000);
        Assert.InRange(s.Floating.Opacity, 0.3, 1);
        Assert.Equal(1, s.Edge.Opacity);
    }

    [Fact]
    public void SwitchingPreset_DoesNotRestartTheAudioListener_OrTouchTheEqualizer()
    {
        int captures = 0;
        var service = new AudioAnalysisService(() => { captures++; return new FakeCap(); });
        var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), service);
        studio.Settings.Equalizer.Bands[3] = 5;
        studio.Edited();
        using IDisposable lease = service.Acquire();
        Assert.Equal(1, captures);
        int raised = 0;
        studio.VisualizerChanged += () => raised++;
        foreach (string name in VisualizerPresets.Names(studio.Settings.Visualizer).ToList()) Assert.True(studio.ApplyVisualizerPreset(name));
        Assert.Equal(VisualizerPresets.BuiltIn.Count, raised);
        Assert.Equal(1, captures); // the same listener the whole time
        Assert.True(service.Running);
        Assert.Equal(5, studio.Eq.Settings.Bands[3]);
        Assert.False(studio.ApplyVisualizerPreset("nope"));
    }

    private sealed class FakeCap : ILoopbackCapture
    {
        public int SampleRate => 48000;
        public int Channels => 2;
        public event Action<float[], int>? Samples { add { } remove { } }
        public event Action<Exception?>? Stopped { add { } remove { } }
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }
}

public class VisualizerLayoutTests
{
    private static readonly Rect Main = new(0, 0, 1920, 1080);
    private static readonly Rect Right = new(1920, 0, 2560, 1440);
    private static readonly Rect Left = new(-1280, -200, 1280, 1024);

    [Fact]
    public void AWindowInsideAMonitor_StaysWhereItIs()
    {
        var w = new Rect(100, 100, 360, 120);
        Assert.Equal(w, VisualizerLayout.Fit(w, new[] { Main, Right }));
    }

    [Fact]
    public void AWindowPartlyOffTheScreen_IsPulledBackInside()
    {
        Assert.Equal(new Rect(1560, 960, 360, 120), VisualizerLayout.Fit(new Rect(1800, 1000, 360, 120), new[] { Main }));
        Assert.Equal(new Rect(0, 0, 360, 120), VisualizerLayout.Fit(new Rect(-50, -30, 360, 120), new[] { Main }));
    }

    [Fact]
    public void AMonitorLeftOfTheMainOne_HasNegativeCoordinates_ThatAreKept()
    {
        var w = new Rect(-1000, 100, 360, 120);
        Assert.Equal(w, VisualizerLayout.Fit(w, new[] { Left, Main }));
    }

    [Fact]
    public void WhenTheMonitorIsUnplugged_TheWindowMovesToTheNearestOneThatExists()
    {
        Rect fit = VisualizerLayout.Fit(new Rect(3000, 300, 360, 120), new[] { Main }); // it was on the right monitor
        Assert.Equal(new Rect(1560, 300, 360, 120), fit);
        Rect leftGone = VisualizerLayout.Fit(new Rect(-1000, 100, 360, 120), new[] { Main });
        Assert.Equal(new Rect(0, 100, 360, 120), leftGone);
    }

    [Fact]
    public void WhenTheResolutionShrinks_TheWindowShrinksAndStaysVisible()
    {
        var small = new Rect(0, 0, 640, 480);
        Rect fit = VisualizerLayout.Fit(new Rect(1500, 900, 900, 700), new[] { small });
        Assert.True(fit.Right <= 640 && fit.Bottom <= 480 && fit.Left >= 0 && fit.Top >= 0);
        Assert.Equal(new Rect(0, 0, 640, 480), VisualizerLayout.Fit(new Rect(10, 10, 5000, 5000), new[] { small }));
    }

    [Fact]
    public void ATinyWindow_IsGivenTheMinimumSize()
    {
        Rect fit = VisualizerLayout.Fit(new Rect(10, 10, 5, 5), new[] { Main });
        Assert.Equal(FloatingModeSettings.MinWidth, fit.Width);
        Assert.Equal(FloatingModeSettings.MinHeight, fit.Height);
    }

    [Fact]
    public void AWindowAcrossTwoMonitors_GoesToTheOneHoldingMostOfIt()
    {
        Rect fit = VisualizerLayout.Fit(new Rect(1800, 100, 400, 120), new[] { Main, Right }); // 120 px on the main, 280 on the right
        Assert.True(fit.Left >= 1920);
        Assert.True(fit.Right <= 4480);
    }

    [Fact]
    public void NoMonitors_LeavesTheWindowAlone()
    {
        var w = new Rect(5, 5, 300, 100);
        Assert.Equal(w, VisualizerLayout.Fit(w, Array.Empty<Rect>()));
    }

    [Fact]
    public void TheDefaultPlace_IsTheMainMonitorsBottomRight()
    {
        Rect d = VisualizerLayout.DefaultFloating(new[] { Left, Main, Right }, 1);
        Assert.True(Main.Contains(d));
        Assert.True(d.X > Main.Width / 2 && d.Y > Main.Height / 2);
    }

    [Fact]
    public void TheEdgeAreas_AreEveryMonitor_OrOnlyTheMainOne()
    {
        Assert.Equal(new[] { Left, Main, Right }, VisualizerLayout.EdgeAreas(new[] { Left, Main, Right }, 1, true));
        Assert.Equal(new[] { Main }, VisualizerLayout.EdgeAreas(new[] { Left, Main, Right }, 1, false));
        Assert.Empty(VisualizerLayout.EdgeAreas(Array.Empty<Rect>(), 0, true));
        Assert.Equal(new[] { Main }, VisualizerLayout.EdgeAreas(new[] { Main, new Rect(0, 0, 0, 0) }, 0, true));
        Assert.True(VisualizerLayout.SameAreas(new[] { Main }, new[] { Main }));
        Assert.False(VisualizerLayout.SameAreas(new[] { Main }, new[] { Main, Right }));
        Assert.False(VisualizerLayout.SameAreas(new[] { Main }, new[] { new Rect(0, 0, 1280, 720) }));
    }
}

public class VisualizerModesManagerTests
{
    private sealed class FakeSurface : IModeSurface
    {
        public Rect Placed;
        public int PlaceCalls, Refreshes;
        public bool Shown, Disposed;
        public Action<Rect>? Moved;
        public Action? Closed;
        public void Place(Rect pixels) { Placed = pixels; PlaceCalls++; }
        public void Show() => Shown = true;
        public void Refresh() => Refreshes++;
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig
    {
        public readonly AudioStudio Studio;
        public readonly List<MonitorInfo> Monitors = new();
        public readonly List<FakeSurface> Floating = new(), Edges = new();
        public readonly VisualizerModes Modes;
        public bool FailFloating, FailEdge;

        public Rig()
        {
            Studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            Monitors.Add(new MonitorInfo(new Rect(0, 0, 1920, 1080), "A", true, 0));
            Modes = new VisualizerModes(Studio, () => Monitors.ToList(),
                (moved, closed) =>
                {
                    if (FailFloating) throw new InvalidOperationException("no window");
                    var s = new FakeSurface { Moved = moved, Closed = closed };
                    Floating.Add(s);
                    return s;
                },
                () =>
                {
                    if (FailEdge) throw new InvalidOperationException("no window");
                    var s = new FakeSurface();
                    Edges.Add(s);
                    return s;
                });
        }

        public void AddRight() => Monitors.Add(new MonitorInfo(new Rect(1920, 0, 2560, 1440), "B", false, 1));
        public IEnumerable<FakeSurface> OpenEdges => Edges.Where(e => !e.Disposed);
    }

    [Fact]
    public void WithBothModesOff_NothingOpens()
    {
        var r = new Rig();
        r.Modes.Apply();
        Assert.Empty(r.Floating);
        Assert.Empty(r.Edges);
        Assert.False(r.Modes.FloatingOpen);
    }

    [Fact]
    public void TheFloatingWindow_OpensOnTheMainMonitor_AndClosesWhenSwitchedOff()
    {
        var r = new Rig();
        r.AddRight();
        r.Modes.SetFloating(true);
        FakeSurface f = Assert.Single(r.Floating);
        Assert.True(f.Shown);
        Assert.True(new Rect(0, 0, 1920, 1080).Contains(f.Placed));
        Assert.True(r.Modes.FloatingOpen);
        r.Modes.SetFloating(false);
        Assert.True(f.Disposed);
        Assert.False(r.Modes.FloatingOpen);
        r.Modes.Apply();
        Assert.Single(r.Floating); // not reopened
    }

    [Fact]
    public void ASavedPosition_IsRestored_AndKeptWhenNothingChanged()
    {
        var r = new Rig();
        r.Studio.Settings.Floating = new FloatingModeSettings { Enabled = true, HasPosition = true, Left = 300, Top = 200, Width = 400, Height = 150 };
        r.Modes.Apply();
        Assert.Equal(new Rect(300, 200, 400, 150), r.Floating[0].Placed);
        int calls = r.Floating[0].PlaceCalls;
        r.Modes.Apply();
        r.Modes.Apply();
        Assert.Equal(calls, r.Floating[0].PlaceCalls); // no needless moving
        Assert.Single(r.Floating);
    }

    [Fact]
    public void MovingOrResizing_IsRemembered()
    {
        var r = new Rig();
        r.Modes.SetFloating(true);
        r.Floating[0].Moved!(new Rect(500, 400, 420, 160));
        FloatingModeSettings f = r.Studio.Settings.Floating;
        Assert.Equal((true, 500, 400, 420, 160), (f.HasPosition, f.Left, f.Top, f.Width, f.Height));
        int calls = r.Floating[0].PlaceCalls;
        r.Modes.Apply();
        Assert.Equal(calls, r.Floating[0].PlaceCalls); // the window is already there
    }

    [Fact]
    public void ClosingTheWindowYourself_SwitchesTheModeOff_AndTellsTheSettingsWindow()
    {
        var r = new Rig();
        r.Modes.SetFloating(true);
        int changed = 0;
        r.Modes.Changed += () => changed++;
        r.Floating[0].Closed!();
        Assert.False(r.Studio.Settings.Floating.Enabled);
        Assert.False(r.Modes.FloatingOpen);
        Assert.Equal(1, changed);
        r.Modes.Apply();
        Assert.Single(r.Floating);
    }

    [Fact]
    public void WhenTheMonitorItWasOnIsUnplugged_TheWindowMovesToAMonitorThatExists_AndIsRemembered()
    {
        var r = new Rig();
        r.AddRight();
        r.Studio.Settings.Floating = new FloatingModeSettings { Enabled = true, HasPosition = true, Left = 3000, Top = 300, Width = 400, Height = 150 };
        r.Modes.Apply();
        Assert.Equal(new Rect(3000, 300, 400, 150), r.Floating[0].Placed);
        r.Monitors.RemoveAt(1); // the cable is pulled
        r.Modes.Apply();
        Assert.Same(r.Floating[0], r.Floating.Single()); // the same window, moved
        Assert.True(new Rect(0, 0, 1920, 1080).Contains(r.Floating[0].Placed));
        Assert.True(r.Studio.Settings.Floating.Left < 1920);
    }

    [Fact]
    public void AResolutionChange_KeepsTheFloatingWindowVisible()
    {
        var r = new Rig();
        r.Studio.Settings.Floating = new FloatingModeSettings { Enabled = true, HasPosition = true, Left = 1500, Top = 900, Width = 400, Height = 150 };
        r.Modes.Apply();
        r.Monitors[0] = new MonitorInfo(new Rect(0, 0, 1024, 768), "A", true, 0);
        r.Modes.Apply();
        Rect p = r.Floating[0].Placed;
        Assert.True(p.Right <= 1024 && p.Bottom <= 768);
    }

    [Fact]
    public void TheEdgeVisualizer_CoversEveryMonitor_OrOnlyTheMainOne()
    {
        var r = new Rig();
        r.AddRight();
        r.Modes.SetEdge(true);
        Assert.Equal(2, r.OpenEdges.Count());
        Assert.Equal(new[] { new Rect(0, 0, 1920, 1080), new Rect(1920, 0, 2560, 1440) }, r.Edges.Select(e => e.Placed));
        Assert.All(r.Edges, e => Assert.True(e.Shown));
        r.Studio.Settings.Edge.AllMonitors = false;
        r.Modes.Apply();
        Assert.Single(r.OpenEdges);
        Assert.Equal(new Rect(0, 0, 1920, 1080), r.OpenEdges.Single().Placed);
        r.Modes.SetEdge(false);
        Assert.Empty(r.OpenEdges);
    }

    [Fact]
    public void ADisplayChange_RebuildsTheEdgeWindows_ButAnUnchangedLayoutDoesNot()
    {
        var r = new Rig();
        r.Modes.SetEdge(true);
        r.Modes.Apply();
        r.Modes.Apply();
        Assert.Single(r.Edges); // nothing was recreated
        r.AddRight();
        r.Modes.Apply();
        Assert.Equal(2, r.OpenEdges.Count());
        Assert.True(r.Edges[0].Disposed); // the old one was replaced, not leaked
        r.Monitors.RemoveAt(1);
        r.Modes.Apply();
        Assert.Single(r.OpenEdges);
        r.Monitors[0] = new MonitorInfo(new Rect(0, 0, 2560, 1440), "A", true, 0);
        r.Modes.Apply();
        Assert.Equal(new Rect(0, 0, 2560, 1440), r.OpenEdges.Single().Placed);
        Assert.All(r.Edges.Where(e => e != r.OpenEdges.Single()), e => Assert.True(e.Disposed));
    }

    [Fact]
    public void AWindowThatCannotOpen_IsReported_NotThrown_AndLeavesNothingBehind()
    {
        var r = new Rig { FailFloating = true, FailEdge = true };
        r.AddRight();
        r.Studio.Settings.Floating.Enabled = true;
        r.Studio.Settings.Edge.Enabled = true;
        r.Modes.Apply();
        Assert.False(r.Modes.FloatingOpen);
        Assert.Equal(0, r.Modes.EdgeWindows);
        Assert.NotEqual("", r.Modes.Problem);
    }

    [Fact]
    public void AnEdgeWindowThatFailsHalfWay_IsCleanedUp()
    {
        var r = new Rig();
        r.AddRight();
        int made = 0;
        var modes = new VisualizerModes(r.Studio, () => r.Monitors.ToList(), (_, _) => new FakeSurface(), () =>
        {
            if (++made == 2) throw new InvalidOperationException("second monitor failed");
            var s = new FakeSurface();
            r.Edges.Add(s);
            return s;
        });
        r.Studio.Settings.Edge.Enabled = true;
        modes.Apply();
        Assert.Equal(0, modes.EdgeWindows);
        Assert.All(r.Edges, e => Assert.True(e.Disposed));
    }

    [Fact]
    public void Stop_ClosesEverything_ButKeepsTheModesOnForTheNextStart()
    {
        var r = new Rig();
        r.Modes.SetFloating(true);
        r.Modes.SetEdge(true);
        r.Modes.Stop();
        Assert.True(r.Floating[0].Disposed);
        Assert.All(r.Edges, e => Assert.True(e.Disposed));
        Assert.True(r.Studio.Settings.Floating.Enabled);
        Assert.True(r.Studio.Settings.Edge.Enabled);
        r.Modes.Apply(); // the next start
        Assert.Equal(2, r.Floating.Count);
    }

    [Fact]
    public void ReadingTheMonitorsFailing_DoesNotThrow()
    {
        var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        studio.Settings.Floating.Enabled = true;
        var modes = new VisualizerModes(studio, () => throw new InvalidOperationException("display driver"), (_, _) => new FakeSurface(), () => new FakeSurface());
        modes.Apply();
        Assert.False(modes.FloatingOpen);
        Assert.Contains("display driver", modes.Problem);
    }
}

public class VisualizerModeWindowTests
{
    private static int Lit(BitmapSource bmp)
    {
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        int lit = 0;
        for (int i = 0; i < px.Length; i += 4) if (px[i] > 40 || px[i + 1] > 40 || px[i + 2] > 40) lit++;
        return lit;
    }

    private static AudioFrame Now(AudioFrame f, long age = 0) => AudioFixtures.At(f, Environment.TickCount64 - age);

    private static VisualizerControl Edge(Func<AudioFrame?> source)
    {
        var s = new VisualizerSettings();
        var v = new VisualizerControl { Settings = s, StyleOverride = "edge", AutoCapture = false, FpsCap = 30, FrameSource = source };
        return v;
    }

    [Fact]
    public void TheEdgePicture_IsEmptyWithoutSound_AndFollowsTheRealSpectrumWhenThereIsSome()
    {
        DynamicFixtures.Sta(() =>
        {
            AudioFrame? frame = null;
            VisualizerControl v = Edge(() => frame);
            for (int i = 0; i < 30; i++) v.Tick(1 / 60.0);
            Assert.Equal(0, Lit(v.Snapshot(400, 240))); // no signal: no glow, no fake animation
            frame = Now(AudioFixtures.FrameOf(200, 0.6));
            for (int i = 0; i < 60; i++) v.Tick(1 / 60.0);
            int loud = Lit(v.Snapshot(400, 240));
            Assert.True(loud > 500, $"{loud} lit pixels");
            frame = Now(AudioFixtures.FrameOf(200, 0.6), age: 5000); // the sound stopped: the newest frame is old
            for (int i = 0; i < 240; i++) v.Tick(1 / 60.0);
            Assert.Equal(0, Lit(v.Snapshot(400, 240)));
        });
    }

    [Fact]
    public void TheEdgePicture_ReactsToBassAndToHighs_Differently()
    {
        DynamicFixtures.Sta(() =>
        {
            float[] Run(double hz)
            {
                VisualizerControl v = Edge(() => Now(AudioFixtures.FrameOf(hz, 0.5)));
                for (int i = 0; i < 90; i++) v.Tick(1 / 60.0);
                return (float[])v.Mapper.Bands.Clone();
            }

            float[] bass = Run(80), high = Run(8000);
            int n = bass.Length;
            Assert.True(bass.Take(n / 3).Max() > bass.Skip(2 * n / 3).Max());
            Assert.True(high.Skip(2 * n / 3).Max() > high.Take(n / 3).Max());
        });
    }

    [Fact]
    public void TheStyleOverride_DoesNotChangeTheSavedStyle()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new VisualizerSettings { Style = "circular" };
            var v = new VisualizerControl { Settings = s, StyleOverride = "edge", AutoCapture = false, FrameSource = () => Now(AudioFixtures.FrameOf(300, 0.6)) };
            for (int i = 0; i < 60; i++) v.Tick(1 / 60.0);
            BitmapSource edge = v.Snapshot(300, 300);
            v.StyleOverride = null;
            BitmapSource circular = v.Snapshot(300, 300);
            Assert.Equal("circular", s.Style);
            Assert.NotEqual(Lit(edge), Lit(circular));
        });
    }

    [Fact]
    public void TheWindows_AreBuiltFromTheSharedSettings_WithoutOpeningAnything()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            studio.Settings.Floating.Opacity = 0.6;
            studio.Settings.Floating.AlwaysOnTop = false;
            studio.Settings.Edge.Opacity = 0.4;
            var floating = new FloatingVisualizerWindow(studio, _ => { }, () => { });
            var edge = new EdgeVisualizerWindow(studio);
            Assert.Equal(0.6, floating.Opacity, 3);
            Assert.False(floating.Topmost);
            Assert.False(floating.ShowInTaskbar);
            Assert.Null(floating.Owner); // independent of Drift's main window
            Assert.Equal(0.4, edge.Opacity, 3);
            Assert.True(edge.Topmost);
            Assert.False(edge.IsHitTestVisible);
            Assert.False(edge.ShowInTaskbar);
            Assert.IsType<VisualizerControl>(edge.Content);
            Assert.Equal("edge", ((VisualizerControl)edge.Content).StyleOverride);
            studio.Settings.Floating.Opacity = 0.9;
            studio.Settings.Floating.AlwaysOnTop = true;
            ((IModeSurface)floating).Refresh();
            Assert.Equal(0.9, floating.Opacity, 3);
            Assert.True(floating.Topmost);
            floating.Dispose();
            edge.Dispose();
        });
    }

    [Fact]
    public void TheView_ShowsPresets_SwitchesThemLive_AndTogglesTheModes()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var made = new List<string>();
            var modes = new VisualizerModes(studio, () => new[] { new MonitorInfo(new Rect(0, 0, 1920, 1080), "A", true, 0) },
                (_, _) => { made.Add("floating"); return new NullSurface(); }, () => { made.Add("edge"); return new NullSurface(); });
            var view = new AudioStudioView(studio, modes);
            Assert.Equal(VisualizerPresets.BuiltIn.Count, view.VizPresetBox.Items.Count);
            Assert.Equal(VisualizerPresets.DefaultName, view.VizPresetBox.SelectedItem);
            view.VizPresetBox.SelectedItem = "Warp Tunnel";
            Assert.Equal("tunnel", studio.Settings.Visualizer.Style);
            Assert.Equal("tunnel", view.Preview.Settings.Style); // the preview is the same live settings
            Assert.Equal(6, view.StyleBox.SelectedIndex);
            view.SaveVizPresetForTest("Mine");
            Assert.Equal(VisualizerPresets.BuiltIn.Count + 1, view.VizPresetBox.Items.Count);
            Assert.Equal("Mine", view.VizPresetBox.SelectedItem);
            view.VizPresetBox.SelectedItem = "Minimal Mono";
            view.VizPresetBox.SelectedItem = "Mine";
            Assert.Equal("tunnel", studio.Settings.Visualizer.Style);

            view.FloatingBox.IsChecked = true;
            view.FloatingBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(studio.Settings.Floating.Enabled);
            Assert.Contains("floating", made);
            view.EdgeBox.IsChecked = true;
            view.EdgeBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Contains("edge", made);
            modes.Stop();
        });
    }

    private sealed class NullSurface : IModeSurface
    {
        public void Place(Rect pixels) { }
        public void Show() { }
        public void Refresh() { }
        public void Dispose() { }
    }
}
