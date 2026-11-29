using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Drift.Audio;
using Drift.Dynamic;
using Drift.Favourites;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

internal static class M3Ui
{
    /// <summary>Lets the dispatcher run what is queued (Loaded, IsVisibleChanged, BeginInvoke).</summary>
    public static void Settle()
    {
        for (int i = 0; i < 8; i++)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(15);
        }
    }

    public static Window Host(UIElement content) => new()
    {
        Width = 900, Height = 700, Left = 20, Top = 20, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = content,
    };

    public static AudioFrame Music()
    {
        var a = new SpectrumAnalyzer(48000);
        var s = new float[4096];
        foreach ((double hz, double amp) in new[] { (70.0, 0.45), (110.0, 0.25), (900.0, 0.22), (2500.0, 0.16), (6000.0, 0.12) })
            for (int i = 0; i < s.Length; i++) s[i] += (float)(amp * Math.Sin(2 * Math.PI * hz * i / 48000.0));
        a.Write(s, s.Length, 1);
        AudioFrame f = a.Latest!;
        return new AudioFrame(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, Environment.TickCount64); // fresh, so it counts as live
    }
}

// ---------------------------------------------------------------- P1-4: the edge visualizer steps aside

public sealed class EdgeStepAsideTests
{
    private sealed class Surface : IModeSurface
    {
        public bool Aside, Disposed;
        public int StepAsideCalls;
        public void Place(Rect pixels) { }
        public void Show() { }
        public void Refresh() { }
        public void StepAside(bool aside) { Aside = aside; StepAsideCalls++; }
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig
    {
        public readonly List<MonitorInfo> Monitors = new() { new MonitorInfo(new Rect(0, 0, 1920, 1080), "A", true, 0) };
        public readonly List<Surface> Edges = new();
        public readonly AudioStudio Studio;
        public readonly VisualizerModes Modes;
        public bool InFront;
        public bool SaverRunning;
        public int Checks;

        public Rig(Func<bool>? front = null)
        {
            Studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            Modes = new VisualizerModes(Studio, () => Monitors.ToList(), (_, _) => new Surface(), () =>
            {
                var s = new Surface();
                Edges.Add(s);
                return s;
            }, front ?? (() =>
            {
                Checks++;
                return InFront;
            }), () => SaverRunning);
        }

        public IEnumerable<Surface> Open => Edges.Where(e => !e.Disposed);
    }

    [Fact]
    public void HideInFullscreen_IsOnByDefault_AndOlderFilesKeepIt()
    {
        Assert.True(new EdgeModeSettings().HideInFullscreen);
        var old = System.Text.Json.JsonSerializer.Deserialize<EdgeModeSettings>("{\"Enabled\":true,\"Opacity\":0.5}")!;
        Assert.True(old.HideInFullscreen);
    }

    [Fact]
    public void HideInFullscreen_IsSaved_AndReadBack()
    {
        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var store = new AudioStudioStore(path);
        store.Settings.Edge.HideInFullscreen = false;
        store.Save();
        Assert.False(new AudioStudioStore(path).Settings.Edge.HideInFullscreen);
    }

    [Fact]
    public void WithHidingOff_AFullScreenAppDoesNotHideTheEdgeWindows()
    {
        var r = new Rig();
        r.Studio.Settings.Edge.Enabled = true;
        r.Studio.Settings.Edge.HideInFullscreen = false;
        r.Modes.Apply();
        r.InFront = true;
        r.Modes.CheckFront();
        Assert.False(r.Modes.EdgeSteppedAside);
        Assert.All(r.Open, s => Assert.False(s.Aside));
    }

    [Fact]
    public void WithHidingOff_TheScreenSaverStillHidesTheEdgeWindows()
    {
        var r = new Rig();
        r.Studio.Settings.Edge.Enabled = true;
        r.Studio.Settings.Edge.HideInFullscreen = false;
        r.Modes.Apply();
        r.InFront = true;
        r.SaverRunning = true;
        r.Modes.CheckFront();
        Assert.True(r.Modes.EdgeSteppedAside);
        r.SaverRunning = false;
        r.Modes.CheckFront();
        r.Modes.CheckFront();
        Assert.False(r.Modes.EdgeSteppedAside);
    }

    [Fact]
    public void TurningHidingOff_WhileHidden_BringsTheEdgeWindowsBack_AndOnHidesThemAgain()
    {
        var r = new Rig();
        r.Studio.Settings.Edge.Enabled = true;
        r.Modes.Apply();
        r.InFront = true;
        r.Modes.CheckFront();
        Assert.True(r.Modes.EdgeSteppedAside);

        r.Studio.Settings.Edge.HideInFullscreen = false;
        r.Modes.CheckFront(showAtOnce: true); // the user just changed the setting: no waiting
        Assert.False(r.Modes.EdgeSteppedAside);
        Assert.All(r.Open, s => Assert.False(s.Aside));

        r.Studio.Settings.Edge.HideInFullscreen = true;
        r.Modes.CheckFront();
        Assert.True(r.Modes.EdgeSteppedAside);
    }

    [Fact]
    public void AFullScreenAppOrTheScreenSaver_HidesTheEdgeWindows_AndTheyComeBackAfter()
    {
        var r = new Rig();
        r.Studio.Settings.Edge.Enabled = true;
        r.Modes.Apply();
        Assert.Single(r.Open);
        Assert.False(r.Modes.EdgeSteppedAside);

        r.InFront = true;
        r.Modes.CheckFront();
        Assert.True(r.Modes.EdgeSteppedAside);
        Assert.All(r.Open, s => Assert.True(s.Aside));

        r.Modes.CheckFront(); // still in front: nothing is done again
        Assert.All(r.Open, s => Assert.Equal(1, s.StepAsideCalls));

        r.InFront = false;
        r.Modes.CheckFront();
        Assert.True(r.Modes.EdgeSteppedAside); // one clear check is not enough to show it again
        r.Modes.CheckFront();
        Assert.False(r.Modes.EdgeSteppedAside);
        Assert.All(r.Open, s => Assert.False(s.Aside));
    }

    [Fact]
    public void AFullScreenReportThatFlipsOnAndOff_DoesNotBlinkTheEdgeWindows()
    {
        var r = new Rig();
        r.Studio.Settings.Edge.Enabled = true;
        r.Modes.Apply();
        r.InFront = true;
        r.Modes.CheckFront();
        Assert.All(r.Open, s => Assert.Equal(1, s.StepAsideCalls));
        for (int i = 0; i < 20; i++)
        {
            r.InFront = i % 2 == 1; // clear, in front, clear, in front ...
            r.Modes.CheckFront();
            Assert.True(r.Modes.EdgeSteppedAside, "it stays hidden instead of blinking");
        }

        Assert.All(r.Open, s => Assert.Equal(1, s.StepAsideCalls)); // hidden once, never shown in between
        r.InFront = false;
        r.Modes.CheckFront();
        r.Modes.CheckFront();
        Assert.False(r.Modes.EdgeSteppedAside); // steadily clear: it comes back
    }

    [Fact]
    public void EdgeWindowsOpenedWhileAGameRuns_StartHidden()
    {
        var r = new Rig { InFront = true };
        r.Studio.Settings.Edge.Enabled = true;
        r.Studio.Settings.Edge.AllMonitors = true;
        r.Modes.Apply();
        r.Monitors.Add(new MonitorInfo(new Rect(1920, 0, 2560, 1440), "B", false, 1)); // a monitor is plugged in during the game
        r.Modes.Apply();

        Assert.Equal(2, r.Open.Count());
        Assert.All(r.Open, s => Assert.True(s.Aside));
    }

    [Fact]
    public void WithTheEdgeOff_NothingIsChecked_AndAFailingCheckNeverHidesIt()
    {
        var r = new Rig();
        r.Modes.Apply();
        r.Modes.CheckFront();
        Assert.Equal(0, r.Checks); // no edge windows: no work every two seconds

        var failing = new Rig(() => throw new InvalidOperationException("shell not ready"));
        failing.Studio.Settings.Edge.Enabled = true;
        failing.Modes.Apply();
        failing.Modes.CheckFront();
        Assert.False(failing.Modes.EdgeSteppedAside);
        Assert.All(failing.Open, s => Assert.False(s.Aside));
    }

    [Fact]
    public void TurningTheEdgeOff_ForgetsThatItSteppedAside()
    {
        var r = new Rig { InFront = true };
        r.Studio.Settings.Edge.Enabled = true;
        r.Modes.Apply();
        Assert.True(r.Modes.EdgeSteppedAside);
        r.Studio.Settings.Edge.Enabled = false;
        r.Modes.Apply();
        Assert.False(r.Modes.EdgeSteppedAside);
        Assert.Empty(r.Open);
    }
}

// ---------------------------------------------------------------- P1-4: no redrawing of an edge with nothing to show

public sealed class EdgeIdleRedrawTests
{
    [Fact]
    public void ASilentEdge_IsDrawnEmptyOnce_ThenNotAgain_UntilTheSoundComesBack()
    {
        DynamicFixtures.Sta(() =>
        {
            AudioFrame? frame = null;
            var viz = new VisualizerControl { Settings = new VisualizerSettings(), StyleOverride = "edge", AutoCapture = false, FrameSource = () => frame };

            var silent = Enumerable.Range(0, 30 * 6).Select(_ => viz.Advance(1 / 30.0)).ToList(); // six seconds of silence
            Assert.True(silent[0]);                    // the first frame is drawn
            Assert.True(viz.Edge.IsResting);
            int firstSkipped = silent.IndexOf(false);
            Assert.True(firstSkipped > 0, "a resting edge must stop being redrawn");
            Assert.All(silent.Skip(firstSkipped), Assert.False); // once at rest and drawn empty, never redrawn while it stays silent

            var music = new List<bool>();
            for (int i = 0; i < 30; i++)
            {
                frame = M3Ui.Music();
                music.Add(viz.Advance(1 / 30.0));
            }

            Assert.True(viz.Edge.HasMotion);
            Assert.All(music.Skip(5), Assert.True); // with sound every frame is drawn
        });
    }

    [Fact]
    public void StylesThatMoveByThemselves_AlwaysRedraw_EvenInSilence()
    {
        DynamicFixtures.Sta(() =>
        {
            var viz = new VisualizerControl { Settings = new VisualizerSettings { Style = "aurora" }, AutoCapture = false, FrameSource = () => null };
            Assert.All(Enumerable.Range(0, 120).Select(_ => viz.Advance(1 / 30.0)), Assert.True);
        });
    }
}

// ---------------------------------------------------------------- P2-6: app volume is not read from Windows every second

public sealed class CachedAppVolumeTests
{
    private sealed class CountingVolume : IAppVolume
    {
        public int Gets, Sets;
        public double? Level = 0.4;
        public bool SetWorks = true;

        public double? Get(IReadOnlyList<string> processNames)
        {
            Gets++;
            return Level;
        }

        public bool Set(IReadOnlyList<string> processNames, double level)
        {
            Sets++;
            if (SetWorks) Level = level;
            return SetWorks;
        }
    }

    [Fact]
    public void AVolumeIsReadFromWindowsAtMostEveryFewSeconds()
    {
        var inner = new CountingVolume();
        DateTime now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var cached = new CachedAppVolume(inner, TimeSpan.FromSeconds(5), () => now);
        string[] spotify = { "spotify" };

        for (int second = 0; second < 5; second++) // the Island lists the sessions every second
        {
            Assert.Equal(0.4, cached.Get(spotify));
            now = now.AddSeconds(1);
        }

        Assert.Equal(1, inner.Gets);
        inner.Level = 0.7; // changed in Windows' own volume mixer
        Assert.Equal(0.7, cached.Get(spotify)); // seen once the few seconds are up
        Assert.Equal(2, inner.Gets);
        cached.Get(new[] { "chrome", "msedge" }); // another app is read on its own
        Assert.Equal(3, inner.Gets);
    }

    [Fact]
    public void AVolumeSetFromTheIsland_IsShownAtOnce_WithoutAskingWindowsAgain()
    {
        var inner = new CountingVolume();
        DateTime now = DateTime.UtcNow;
        var cached = new CachedAppVolume(inner, TimeSpan.FromSeconds(5), () => now);
        string[] app = { "spotify" };
        cached.Get(app);

        Assert.True(cached.Set(app, 0.25));
        Assert.Equal(0.25, cached.Get(app));
        Assert.Equal(1, inner.Gets);

        inner.SetWorks = false; // the app went quiet and has no volume entry any more
        Assert.False(cached.Set(app, 0.9));
        cached.Get(app);
        Assert.Equal(2, inner.Gets); // a failed change is read again, not guessed
    }

    [Fact]
    public void EachAppKeepsItsOwnVolume()
    {
        var inner = new CountingVolume();
        DateTime now = DateTime.UtcNow;
        var cached = new CachedAppVolume(inner, TimeSpan.FromSeconds(5), () => now);
        cached.Set(new[] { "spotify" }, 0.2);
        cached.Set(new[] { "chrome" }, 0.9);
        Assert.Equal(0.2, cached.Get(new[] { "Spotify" }));
        Assert.Equal(0.9, cached.Get(new[] { "chrome" }));
        Assert.Equal(0, inner.Gets);
    }
}

// ---------------------------------------------------------------- P2-7: a hidden settings window does no periodic work

public sealed class HiddenWindowTimerTests
{
    private static bool TimerOf(object owner, string field) =>
        ((DispatcherTimer)owner.GetType().GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(owner)!).IsEnabled;

    [Fact]
    public void ATimerRunsOnlyWhileItsElementIsOnScreen()
    {
        DynamicFixtures.Sta(() =>
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            var content = new Border();
            int shown = 0;
            VisibleTimer.Bind(content, timer, shown: () => shown++);
            Window w = M3Ui.Host(content);

            Assert.False(timer.IsEnabled); // not on screen yet
            w.Show();
            M3Ui.Settle();
            Assert.True(timer.IsEnabled);
            Assert.Equal(1, shown);

            w.Hide(); // closing the settings window only hides it (Drift stays in the tray)
            M3Ui.Settle();
            Assert.False(timer.IsEnabled);

            w.Show();
            M3Ui.Settle();
            Assert.True(timer.IsEnabled);
            Assert.Equal(2, shown); // brought up to date at once when shown again

            w.Close();
            M3Ui.Settle();
            Assert.False(timer.IsEnabled);
        });
    }

    [Fact]
    public void TheWidgetClocksAndTheWidgetGallery_StopWhileTheWindowIsHidden()
    {
        DynamicFixtures.Sta(() =>
        {
            var host = new WidgetHost { Width = 300, Height = 200 };
            var shared = new WidgetHost { Width = 300, Height = 200, ManualTicks = true }; // ticked by its owner: never its own timer
            var tray = new WidgetTray();
            var panel = new StackPanel();
            panel.Children.Add(host);
            panel.Children.Add(shared);
            panel.Children.Add(tray);
            Window w = M3Ui.Host(panel);
            try
            {
                w.Show();
                M3Ui.Settle();
                Assert.True(TimerOf(host, "_timer"));
                Assert.False(TimerOf(shared, "_timer"));
                Assert.True(TimerOf(tray, "_timer"));

                w.Hide();
                M3Ui.Settle();
                Assert.False(TimerOf(host, "_timer"));
                Assert.False(TimerOf(tray, "_timer"));

                w.Show();
                M3Ui.Settle();
                Assert.True(TimerOf(host, "_timer"));
                Assert.True(TimerOf(tray, "_timer"));
            }
            finally
            {
                w.Close();
            }
        });
    }

    [Fact]
    public void TheFavouritesList_IsRedrawnWhenShown_NotWhileHidden()
    {
        DynamicFixtures.Sta(() =>
        {
            string dir = FavFixtures.TempFolder();
            var store = new FavouriteStore(Path.Combine(dir, "favourites.json"));
            store.Settings.AutoDownload = false;
            var svc = new FavouriteService(store, Array.Empty<IFreeCopySource>(), new FavouriteDownloader(new HttpClient(new FakeHttp())));
            svc.Toggle(FavFixtures.Song("One"));
            var view = new FavouritesView(svc);
            Window w = M3Ui.Host(view);
            try
            {
                w.Show();
                M3Ui.Settle();
                Assert.Equal(1, view.RowCount);

                svc.Toggle(FavFixtures.Song("Two")); // shown: drawn straight away
                M3Ui.Settle();
                Assert.Equal(2, view.RowCount);

                w.Hide();
                M3Ui.Settle();
                svc.Toggle(FavFixtures.Song("Three")); // hidden: nothing is drawn for nobody
                M3Ui.Settle();
                Assert.Equal(2, view.RowCount);

                w.Show();
                M3Ui.Settle();
                Assert.Equal(3, view.RowCount); // drawn once on showing
            }
            finally
            {
                w.Close();
            }
        });
    }
}

// ---------------------------------------------------------------- P2-4: choosing an application to listen to never freezes the window

public sealed class PerAppCaptureStartTests
{
    private sealed class Cap : ILoopbackCapture
    {
        public int SampleRate => 48000;
        public int Channels => 2;
        public event Action<float[], int>? Samples;
        public event Action<Exception?>? Stopped;
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
        public void Fail(Exception? ex) => Stopped?.Invoke(ex);
        public void Emit() => Samples?.Invoke(AudioFixtures.Sine(440, 48000, 2048), 4096);
    }

    [Fact]
    public void ACaptureThatFailsLate_ShowsWhy_AndIsTriedAgainLater()
    {
        var made = new List<Cap>();
        var svc = new AudioAnalysisService(_ => { var c = new Cap(); lock (made) made.Add(c); return c; }, TimeSpan.FromMilliseconds(300));
        using IDisposable lease = svc.Acquire();
        Assert.True(svc.Running);

        svc.HandleStopped(made[0], new AudioSourceUnavailableException("Windows did not let Drift listen to this application: refused"));
        Assert.False(svc.Running);
        Assert.Contains("did not let Drift listen", svc.Problem);

        var clock = Stopwatch.StartNew();
        while (made.Count < 2 && clock.Elapsed < TimeSpan.FromSeconds(5)) Thread.Sleep(20);
        Assert.Equal(2, made.Count); // tried again
        Assert.True(svc.Running);
        Assert.Equal("", svc.Problem);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void StartingAnApplicationCapture_ReturnsAtOnce_AndALateRefusalArrivesAsStopped()
    {
        var activated = new ManualResetEventSlim();
        Func<int, TimeSpan, IAudioClient> slow = (_, _) =>
        {
            Thread.Sleep(1500); // Windows taking its time
            activated.Set();
            throw new COMException("refused", unchecked((int)0x80070005));
        };
        using var cap = new ProcessLoopbackCapture(Environment.ProcessId, slow);
        Exception? stoppedWith = null;
        using var stopped = new ManualResetEventSlim();
        cap.Stopped += ex =>
        {
            stoppedWith = ex;
            stopped.Set();
        };

        var clock = Stopwatch.StartNew();
        cap.Start();
        Assert.True(clock.ElapsedMilliseconds < 500, $"Start blocked for {clock.ElapsedMilliseconds} ms");

        Assert.True(stopped.Wait(TimeSpan.FromSeconds(10)));
        Assert.IsType<AudioSourceUnavailableException>(stoppedWith);
        Assert.Contains("refused", stoppedWith!.Message);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void ClosingWhileWindowsIsStillAnswering_IsQuick_AndReportsNothing()
    {
        Func<int, TimeSpan, IAudioClient> slow = (_, _) =>
        {
            Thread.Sleep(3000);
            throw new TimeoutException("Windows did not answer the request to listen to the application.");
        };
        var cap = new ProcessLoopbackCapture(Environment.ProcessId, slow);
        bool stopped = false;
        cap.Stopped += _ => stopped = true;
        cap.Start();

        var clock = Stopwatch.StartNew();
        cap.Dispose(); // the visualizer was closed or the source switched again
        Assert.True(clock.ElapsedMilliseconds < 2000, $"Dispose took {clock.ElapsedMilliseconds} ms");
        Thread.Sleep(3500);
        Assert.False(stopped); // a capture that was closed does not report its late failure
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheService_StaysResponsive_WhileAnApplicationCaptureIsStarting()
    {
        int activations = 0;
        Func<int, TimeSpan, IAudioClient> slow = (_, _) =>
        {
            Interlocked.Increment(ref activations);
            Thread.Sleep(1500);
            throw new COMException("refused", unchecked((int)0x80070005));
        };
        var svc = new AudioAnalysisService(_ => new ProcessLoopbackCapture(Environment.ProcessId, slow), TimeSpan.FromSeconds(3));

        var clock = Stopwatch.StartNew();
        using IDisposable lease = svc.Acquire(); // what opening a visualizer does, on the window's thread
        Assert.True(clock.ElapsedMilliseconds < 500, $"Acquire blocked for {clock.ElapsedMilliseconds} ms");

        while (svc.Problem.Length == 0 && clock.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(20);
        Assert.Contains("refused", svc.Problem);
        Assert.False(svc.Running);
        Thread.Sleep(1000);
        Assert.Equal(1, Volatile.Read(ref activations)); // the next try waits for the normal retry time, it is not hammered
    }
}
