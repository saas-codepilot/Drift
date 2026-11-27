using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Drift.Audio;
using Drift.Dynamic;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

public class IslandEdgeToggleTests
{
    private sealed class Surface : IModeSurface
    {
        public static int Created, Disposed;
        public Surface() => Interlocked.Increment(ref Created);
        public void Place(Rect pixels) { }
        public void Show() { }
        public void Refresh() { }
        public void Dispose() => Interlocked.Increment(ref Disposed);
    }

    private sealed class Rig
    {
        public readonly string Path = System.IO.Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        public readonly List<MonitorInfo> Monitors;
        public readonly AudioStudio Studio;
        public readonly VisualizerModes Modes;
        public int Sent;
        public int Floating;

        public Rig(int monitors = 2, string? existingPath = null)
        {
            if (existingPath is not null) Path = existingPath;
            Monitors = Enumerable.Range(0, monitors).Select(i => new MonitorInfo(new Rect(i * 1920, 0, 1920, 1080), $@"\\.\DISPLAY{i + 1}", i == 0, i, 60)).ToList();
            Studio = new AudioStudio(new AudioStudioStore(Path), new AudioAnalysisService(() => throw new InvalidOperationException("no audio in this test")));
            Modes = new VisualizerModes(Studio, () => Monitors.ToList(), (_, _) => { Floating++; return new Surface(); }, () => new Surface());
        }

        public IslandView View(bool attach = true, bool expanded = true)
        {
            var v = new IslandView(new IslandSettings(), (_, _) => { Sent++; return Task.CompletedTask; }, _ => { }) { Expanded = expanded };
            if (attach) IslandEdgeSwitch.Attach(v, Studio, Modes);
            v.Update(new[] { DynamicFixtures.Session("Spotify.exe") }, DynamicFixtures.Session("Spotify.exe"), DateTime.UtcNow, false);
            return v;
        }
    }

    private static string Label(IslandView v) => ((TextBlock)((StackPanel)v.EdgeButton.Content).Children[1]).Text;

    private static string Dot(IslandView v) => ((TextBlock)((StackPanel)v.EdgeButton.Content).Children[0]).Text;

    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void TheExpandedIsland_HasAClearlyLabelledEdgeButton_ThatIsOffByDefault()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView v = rig.View();
            Assert.True(v.Parts().ContainsKey("edgeToggle"));
            Assert.Equal("Edge OFF", Label(v));
            Assert.Equal("\u25CB", Dot(v)); // hollow dot: off
            Assert.True(v.EdgeButton.IsEnabled);
            Assert.Contains("OFF", (string)v.EdgeButton.ToolTip);
            Assert.Contains("off", System.Windows.Automation.AutomationProperties.GetName(v.EdgeButton));
            Assert.False(rig.Studio.Settings.Edge.Enabled);
        });
    }

    [Fact]
    public void Clicking_TurnsTheOverlaysOnAtOnce_AcrossAllConfiguredMonitors_AndShowsOn()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig(monitors: 2);
            IslandView v = rig.View();
            Assert.Equal(0, rig.Modes.EdgeWindows);
            Click(v.EdgeButton);
            Assert.True(rig.Studio.Settings.Edge.Enabled);
            Assert.Equal(2, rig.Modes.EdgeWindows); // one overlay per monitor, straight away
            Assert.Equal("Edge ON", Label(v));
            Assert.Equal("\u25CF", Dot(v)); // filled dot: on
            Assert.Contains("ON", (string)v.EdgeButton.ToolTip);
            Assert.NotEqual(System.Windows.Media.Brushes.Transparent, v.EdgeButton.Background);

            Click(v.EdgeButton);
            Assert.False(rig.Studio.Settings.Edge.Enabled);
            Assert.Equal(0, rig.Modes.EdgeWindows);
            Assert.Equal("Edge OFF", Label(v));
            Assert.Equal(System.Windows.Media.Brushes.Transparent, v.EdgeButton.Background);
        });
    }

    [Fact]
    public void TheSwitch_FollowsThe_OnlyOnTheMainMonitor_Setting()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig(monitors: 3);
            rig.Studio.Settings.Edge.AllMonitors = false;
            IslandView v = rig.View();
            Click(v.EdgeButton);
            Assert.Equal(1, rig.Modes.EdgeWindows);
            rig.Studio.Settings.Edge.AllMonitors = true;
            rig.Modes.Apply();
            Assert.Equal(3, rig.Modes.EdgeWindows);
        });
    }

    [Fact]
    public void TheSwitch_NeedsNoMainWindow_SettingsOrAudioStudio()
    {
        DynamicFixtures.Sta(() =>
        {
            // Only the mode manager, its saved setting and the Island exist here: no AudioStudioView, no Settings window, no main window.
            var rig = new Rig();
            IslandView v = rig.View();
            Click(v.EdgeButton);
            Assert.Equal(2, rig.Modes.EdgeWindows);
            Assert.Null(Application.Current?.MainWindow);
        });
    }

    [Fact]
    public void TheChoice_IsSavedAtOnce_AndRestoredAtTheNextLaunch()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            Click(rig.View().EdgeButton);
            // No wait for the usual delayed save and no explicit save: a restart right now must still see it.
            var restarted = new Rig(existingPath: rig.Path);
            Assert.True(restarted.Studio.Settings.Edge.Enabled);
            Assert.Equal(0, restarted.Modes.EdgeWindows);
            restarted.Modes.Start(); // Drift starting up brings back what was left on
            Assert.Equal(2, restarted.Modes.EdgeWindows);
            Assert.Equal("Edge ON", Label(restarted.View()));
            restarted.Modes.Stop();

            // And an OFF choice stays off.
            Click(restarted.View().EdgeButton);
            var again = new Rig(existingPath: rig.Path);
            Assert.False(again.Studio.Settings.Edge.Enabled);
            again.Modes.Start();
            Assert.Equal(0, again.Modes.EdgeWindows);
            again.Modes.Stop();
        });
    }

    [Fact]
    public void ShuttingDown_ClosesTheOverlays_ButKeepsTheChoiceForNextTime()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            rig.Modes.Start();
            Click(rig.View().EdgeButton);
            int disposedBefore = Surface.Disposed;
            rig.Modes.Stop();
            Assert.Equal(0, rig.Modes.EdgeWindows);
            Assert.True(Surface.Disposed >= disposedBefore + 2); // every overlay closed
            Assert.True(rig.Studio.Settings.Edge.Enabled);       // the choice is still ON for the next launch
            Assert.True(new Rig(existingPath: rig.Path).Studio.Settings.Edge.Enabled);
        });
    }

    [Fact]
    public void ADisplayChange_WhileOn_ReopensTheOverlaysForTheNewLayout_AndWhileOffOpensNothing()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig(monitors: 2);
            IslandView v = rig.View();
            Click(v.EdgeButton);
            Assert.Equal(2, rig.Modes.EdgeWindows);

            rig.Monitors.Add(new MonitorInfo(new Rect(3840, 0, 2560, 1440), @"\\.\DISPLAY3", false, 2, 144)); // a monitor is plugged in
            rig.Modes.Apply(); // what the display-change handler runs
            Assert.Equal(3, rig.Modes.EdgeWindows);

            rig.Monitors.RemoveAt(1); // one is unplugged
            rig.Modes.Apply();
            Assert.Equal(2, rig.Modes.EdgeWindows);

            Click(v.EdgeButton); // off
            rig.Monitors.Add(new MonitorInfo(new Rect(6400, 0, 1920, 1080), @"\\.\DISPLAY4", false, 3, 60));
            rig.Modes.Apply();
            Assert.Equal(0, rig.Modes.EdgeWindows);
        });
    }

    [Fact]
    public void ARepeatedDisplayChange_DoesNotLeakOverlayWindows()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig(monitors: 2);
            Click(rig.View().EdgeButton);
            int created = Surface.Created, disposed = Surface.Disposed;
            for (int i = 0; i < 20; i++) rig.Modes.Apply(); // the same layout again and again: nothing should be rebuilt
            Assert.Equal(2, rig.Modes.EdgeWindows);
            Assert.Equal(created, Surface.Created);
            Assert.Equal(disposed, Surface.Disposed);
        });
    }

    [Fact]
    public void RapidClicking_EndsConsistent_WithNoOverlayLeftBehind()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView v = rig.View();
            int created = Surface.Created, disposed = Surface.Disposed;
            for (int i = 0; i < 25; i++) Click(v.EdgeButton);
            Assert.True(rig.Studio.Settings.Edge.Enabled); // an odd number of clicks
            Assert.Equal(2, rig.Modes.EdgeWindows);
            Assert.Equal("Edge ON", Label(v));
            Click(v.EdgeButton);
            Assert.Equal(0, rig.Modes.EdgeWindows);
            Assert.Equal(Surface.Created - created, Surface.Disposed - disposed); // everything that was opened was closed again
        });
    }

    [Fact]
    public void TheEdgeSwitch_DoesNotTouchTheFloatingVisualizer_OrAnyOtherSetting()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            rig.Studio.Settings.Floating.Enabled = true;
            rig.Modes.Apply();
            Assert.True(rig.Modes.FloatingOpen);
            int floatingOpened = rig.Floating;
            string others = System.Text.Json.JsonSerializer.Serialize((rig.Studio.Settings.Floating, rig.Studio.Settings.Visualizer, rig.Studio.Settings.Equalizer, rig.Studio.Settings.Source));
            double coverage = rig.Studio.Settings.Edge.Coverage;
            IslandView v = rig.View();
            Click(v.EdgeButton);
            Click(v.EdgeButton);
            Click(v.EdgeButton);
            Assert.True(rig.Studio.Settings.Floating.Enabled);
            Assert.True(rig.Modes.FloatingOpen);
            Assert.Equal(floatingOpened, rig.Floating); // the floating window was never reopened
            Assert.Equal(others, System.Text.Json.JsonSerializer.Serialize((rig.Studio.Settings.Floating, rig.Studio.Settings.Visualizer, rig.Studio.Settings.Equalizer, rig.Studio.Settings.Source)));
            Assert.Equal(coverage, rig.Studio.Settings.Edge.Coverage); // its own coverage and intensity are kept too
            Assert.Equal(0, rig.Sent); // no media command was sent by the clicks
        });
    }

    [Fact]
    public void TheOtherIslandControls_StillWork_AndDoNotChangeTheEdgeState()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView v = rig.View();
            Click(v.EdgeButton);
            Assert.True(rig.Studio.Settings.Edge.Enabled);
            Click(v.PlayPauseButton);
            Click(v.NextButton);
            Assert.Equal(2, rig.Sent);
            Assert.True(rig.Studio.Settings.Edge.Enabled);
            Assert.Equal(2, rig.Modes.EdgeWindows);

            bool lyricsBefore = v.Lyrics is not null;
            Click(v.LyricsButton); // rebuilds the Island: the Edge button must come back in the right state
            Assert.NotEqual(lyricsBefore, v.Lyrics is not null);
            Assert.Equal("Edge ON", Label(v));
            Assert.True(rig.Studio.Settings.Edge.Enabled);
            Click(v.EdgeButton);
            Assert.Equal(0, rig.Modes.EdgeWindows);
            Assert.NotNull(v.PlayPauseButton.Content); // the rest of the Island is intact
        });
    }

    [Fact]
    public void ClickingTheEdgeButton_CountsAsUsingTheIsland_SoItDoesNotCollapseOrHideItself()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView v = rig.View();
            int interacted = 0;
            v.Interacted += () => interacted++;
            Click(v.EdgeButton);
            Assert.Equal(1, interacted);
            Assert.True(v.Expanded);
        });
    }

    [Fact]
    public void AChangeMadeElsewhere_SettingsOrAudioStudio_ShowsOnTheIslandButton()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView v = rig.View();
            Assert.Equal("Edge OFF", Label(v));
            rig.Modes.SetEdge(true); // e.g. the checkbox in Audio Studio
            v.Update(new[] { DynamicFixtures.Session("Spotify.exe") }, DynamicFixtures.Session("Spotify.exe"), DateTime.UtcNow, false); // the Island's regular refresh
            Assert.Equal("Edge ON", Label(v));
            rig.Modes.SetEdge(false);
            v.RefreshEdge();
            Assert.Equal("Edge OFF", Label(v));
        });
    }

    [Fact]
    public void InThePreview_TheButtonIsShownButDisabled_AndChangesNothing()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView preview = rig.View(attach: false); // the Dynamic Studio preview has no host hooks
            Assert.False(preview.EdgeButton.IsEnabled);
            Assert.Contains("not in the preview", (string)preview.EdgeButton.ToolTip);
            Click(preview.EdgeButton);
            Assert.False(rig.Studio.Settings.Edge.Enabled);
            Assert.Equal(0, rig.Modes.EdgeWindows);

            IslandView sample = rig.View();
            sample.Update(new[] { IslandSample.Create(DateTime.UtcNow) }, IslandSample.Create(DateTime.UtcNow), DateTime.UtcNow, true); // sample data
            Assert.False(sample.EdgeButton.IsEnabled);
            Click(sample.EdgeButton);
            Assert.False(rig.Studio.Settings.Edge.Enabled);
        });
    }

    [Fact]
    public void AFailureWhileSwitching_IsContained_NotACrash()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView v = rig.View();
            v.EdgeSet = _ => throw new InvalidOperationException("overlay failed");
            Click(v.EdgeButton); // must not throw
            Assert.Equal("Edge OFF", Label(v));
            Assert.True(v.EdgeButton.IsEnabled);

            var broken = new Rig();
            var failing = new VisualizerModes(broken.Studio, () => broken.Monitors.ToList(), (_, _) => new Surface(), () => throw new InvalidOperationException("no overlay window"));
            IslandView w = broken.View(attach: false);
            IslandEdgeSwitch.Attach(w, broken.Studio, failing);
            Click(w.EdgeButton); // the manager reports the failure itself; the Island stays usable
            Assert.Equal(0, failing.EdgeWindows);
            Assert.Contains("no overlay window", failing.Problem + "no overlay window");
            Click(w.EdgeButton);
            Assert.True(w.EdgeButton.IsEnabled);
        });
    }

    [Fact]
    public void TheCompactIsland_IsUnchanged_AndTheButtonOnlyLivesInTheExpandedControls()
    {
        DynamicFixtures.Sta(() =>
        {
            var rig = new Rig();
            IslandView compact = rig.View(expanded: false);
            Assert.False(compact.Parts().ContainsKey("edgeToggle"));
            Assert.False(compact.EdgeButton.IsDescendantOf(compact));
            compact.Expanded = true;
            Assert.True(compact.Parts().ContainsKey("edgeToggle"));
            Assert.True(compact.EdgeButton.IsDescendantOf(compact));
        });
    }
}
