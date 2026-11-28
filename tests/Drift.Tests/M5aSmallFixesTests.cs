using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using Drift.Audio;
using Drift.Dynamic;
using NAudio.Wave;
using Xunit;

namespace Drift.Tests;

// ---------------------------------------------------------------- P2-2: stopping the Drift Player never freezes it

public sealed class DriftPlayerStopFromAnyThreadTests
{
    /// <summary>
    /// Behaves like NAudio's WasapiOut when there is no UI dispatcher: Dispose waits for its playback thread, and that thread raises PlaybackStopped
    /// (whose handler takes the player's lock) before it ends.
    /// </summary>
    private sealed class OutputWithPlaybackThread : IWavePlayer
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public float Volume { get; set; } = 1;
        public PlaybackState PlaybackState { get; private set; } = PlaybackState.Playing;
        public WaveFormat OutputWaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        public void Init(IWaveProvider waveProvider) { }
        public void Play() => PlaybackState = PlaybackState.Playing;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public void Stop() => PlaybackState = PlaybackState.Stopped;

        public void Dispose()
        {
            var playbackThread = new Thread(() => PlaybackStopped?.Invoke(this, new StoppedEventArgs()));
            playbackThread.Start();
            playbackThread.Join(); // like WasapiOut.Dispose -> Stop: waits for the playback thread to end
        }
    }

    private static bool CompletesWithin(Action action, TimeSpan time)
    {
        var t = new Thread(() => action()) { IsBackground = true }; // a thread without a UI dispatcher
        t.Start();
        return t.Join(time);
    }

    [Fact]
    public void Stop_FromABackgroundThread_Finishes_AndReportsStoppedOnce()
    {
        var player = new DriftPlayer(new EqEngine(), new PlayerTap());
        int stops = 0;
        player.Stopped += () => Interlocked.Increment(ref stops);
        player.BeginOutputForTests("song.mp3", new OutputWithPlaybackThread());

        Assert.True(CompletesWithin(player.Stop, TimeSpan.FromSeconds(5)), "Stop froze: the output was closed while the player's lock was held");
        Assert.False(player.IsPlaying);
        Assert.Equal(1, stops);
    }

    [Fact]
    public void StartingAnotherSong_FromABackgroundThread_ClosesTheOldOutputWithoutFreezing()
    {
        var player = new DriftPlayer(new EqEngine(), new PlayerTap());
        player.BeginOutputForTests("first.mp3", new OutputWithPlaybackThread());

        // Replacing the output closes the old one the same way Start does.
        Assert.True(CompletesWithin(() => player.BeginOutputForTests("second.mp3", new OutputWithPlaybackThread()), TimeSpan.FromSeconds(5)));
        Assert.True(player.IsPlaying);
        Assert.Equal("second.mp3", player.Title);
        Assert.True(CompletesWithin(player.Dispose, TimeSpan.FromSeconds(5)));
    }
}

// ---------------------------------------------------------------- P2-10: the default-device check

public sealed class LoopbackDeviceCheckTests
{
    [Fact]
    public void ASwitchOfTheDefaultDevice_EndsTheCaptureOnce()
    {
        string now = "speakers";
        int calls = 0;
        var capture = new NAudioLoopback(() =>
        {
            calls++;
            return now;
        });
        capture.ListenToForTests("speakers");
        var reports = new List<Exception?>();
        capture.Stopped += reports.Add;

        capture.CheckDevice();
        Assert.Empty(reports); // the same device: nothing happens

        now = "headphones";
        capture.CheckDevice();
        capture.CheckDevice(); // the timer keeps firing until the service has closed it
        Assert.Equal(new Exception?[] { null }, reports); // reported once, as a normal stop (the service reopens it on the new device)
        Assert.Equal(2, calls); // after the report it does not ask Windows again
    }

    [Fact]
    public void NoDeviceAtAll_IsReportedOnceWithTheReason()
    {
        var capture = new NAudioLoopback(() => throw new COMException("Element not found.", unchecked((int)0x80070490)));
        capture.ListenToForTests("speakers");
        var reports = new List<Exception?>();
        capture.Stopped += reports.Add;

        capture.CheckDevice();
        capture.CheckDevice();

        Assert.IsType<COMException>(Assert.Single(reports));
    }

    [Fact]
    public void BeforeACaptureStarted_NothingIsChecked()
    {
        int calls = 0;
        var capture = new NAudioLoopback(() =>
        {
            calls++;
            return "x";
        });
        capture.CheckDevice();
        Assert.Equal(0, calls);
    }
}

// ---------------------------------------------------------------- P2-9: the Island is raised only when something covers it

public sealed class IslandZOrderTests
{
    private static IslandZOrder.Above W(double x, double y, double w, double h, bool visible = true, bool topmost = true, bool cloaked = false) =>
        new(new Rect(x, y, w, h), visible, topmost, cloaked);

    private static readonly Rect Island = new(800, 20, 400, 80);

    [Fact]
    public void NothingAbove_OrNothingOverlapping_MeansNoRaise()
    {
        Assert.False(IslandZOrder.CoveredBy(Array.Empty<IslandZOrder.Above>(), Island));
        Assert.False(IslandZOrder.CoveredBy(new[] { W(0, 500, 300, 300) }, Island)); // a topmost tool elsewhere on the screen
        Assert.False(IslandZOrder.CoveredBy(new[] { W(1200, 20, 100, 80) }, Island)); // only touching the edge
    }

    [Fact]
    public void AVisibleTopmostWindowOverIt_MeansRaise()
    {
        Assert.True(IslandZOrder.CoveredBy(new[] { W(0, 500, 300, 300), W(0, 0, 1920, 1080) }, Island)); // e.g. the screen saver window
    }

    [Fact]
    public void HiddenOrCloakedWindows_DoNotCount()
    {
        Assert.False(IslandZOrder.CoveredBy(new[] { W(0, 0, 1920, 1080, visible: false), W(0, 0, 1920, 1080, cloaked: true) }, Island));
        Assert.False(IslandZOrder.CoveredBy(new[] { W(0, 0, 1920, 1080) }, Rect.Empty)); // not placed yet
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void RealWindows_AreRecognisedInWindowsOwnOrder()
    {
        DynamicFixtures.Sta(() =>
        {
            Window Make(double left) => new()
            {
                Left = left, Top = 100, Width = 300, Height = 200, Topmost = true, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
            };

            Window below = Make(100), over = Make(250), apart = Make(1000);
            try
            {
                below.Show();
                over.Show(); // shown later: above
                apart.Show();
                M3Ui.Settle();
                IntPtr hBelow = new WindowInteropHelper(below).Handle, hOver = new WindowInteropHelper(over).Handle;
                Rect Px(IntPtr h)
                {
                    Assert.True(GetWindowRect(h, out RECT r));
                    return new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                }

                Assert.True(IslandZOrder.IsCovered(hBelow, Px(hBelow)));  // the window shown later overlaps it
                Assert.False(IslandZOrder.IsCovered(hOver, Px(hOver)));   // nothing overlapping is above this one
                over.Hide();
                M3Ui.Settle();
                Assert.False(IslandZOrder.IsCovered(hBelow, Px(hBelow))); // a hidden window does not count
            }
            finally
            {
                below.Close();
                over.Close();
                apart.Close();
            }
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
}

// ---------------------------------------------------------------- P2-5: the log keeps its history and loses no lines

[Collection("SettingsFolder")]
public sealed class AppLogTests : IDisposable
{
    private readonly string _original = SettingsStore.FolderPath;
    private readonly string _folder = M1Folders.New();

    public AppLogTests() => SettingsStore.FolderPath = _folder;

    public void Dispose()
    {
        SettingsStore.FolderPath = _original;
        M1Folders.Delete(_folder);
    }

    private static string[] Lines(string path) => File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();

    [Fact]
    public void LinesFromManyThreadsAtOnce_AreAllWrittenWhole()
    {
        string marker = "m5a-" + Guid.NewGuid().ToString("N");
        Thread[] writers = Enumerable.Range(0, 8).Select(t => new Thread(() =>
        {
            for (int i = 0; i < 200; i++) AppLog.Info($"{marker} thread {t} line {i} end");
        })).ToArray();
        foreach (Thread w in writers) w.Start();
        foreach (Thread w in writers) w.Join();

        string[] mine = Lines(AppLog.LogFilePath).Concat(Lines(AppLog.PreviousLogFilePath)).Where(l => l.Contains(marker)).ToArray();
        Assert.Equal(8 * 200, mine.Length);
        Assert.All(mine, l => Assert.Matches(new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} INFO  m5a-\w+ thread \d line \d+ end$"), l));
    }

    [Fact]
    public void AFullLog_RollsOverToApp1_InsteadOfBeingDeleted()
    {
        string marker = "roll-" + Guid.NewGuid().ToString("N");
        string filler = new('x', 1000);
        int written = 0;
        while (new FileInfo(AppLog.PreviousLogFilePath) is { Exists: false } && written < 2000)
        {
            AppLog.Error($"{marker} {written} {filler}");
            written++;
        }

        Assert.True(File.Exists(AppLog.PreviousLogFilePath), "the log never rolled over");
        AppLog.Info($"{marker} after");
        string[] all = Lines(AppLog.PreviousLogFilePath).Concat(Lines(AppLog.LogFilePath)).Where(l => l.Contains(marker)).ToArray();
        Assert.Equal(written + 1, all.Length); // nothing that led up to the roll-over was lost
        Assert.Contains($"{marker} 0 ", Lines(AppLog.PreviousLogFilePath).First(l => l.Contains(marker))); // the oldest lines are in app.1.log
        Assert.True(new FileInfo(AppLog.LogFilePath).Length < AppLog.MaxBytes);
    }
}

// ---------------------------------------------------------------- P3: lyrics, screen size, desktop work area, the ad helper's connections

public sealed class LyricsSmallFixesTests
{
    [Fact]
    public void WordTimingMarks_AreNotShownAsText()
    {
        IReadOnlyList<LyricLine> lines = LrcParser.Parse("[00:12.00]<00:12.00>Hello <00:12.40>bright <00:12.90>world\n[00:15.50] <00:15.50>Again");
        Assert.Equal(new[] { "Hello bright world", "Again" }, lines.Select(l => l.Text));
        Assert.Equal(TimeSpan.FromSeconds(12), lines[0].Time);
    }

    [Fact]
    public void ASongUsedAgain_IsNotForgottenBeforeOlderOnes()
    {
        var cache = new RecentCache<string>(3);
        cache.Set("a", "A");
        cache.Set("a", "A again"); // remembered twice (found, then chosen by the user): the old cache queued it twice
        cache.Set("b", "B");
        cache.Set("c", "C");

        Assert.Equal(3, cache.Count);
        Assert.True(cache.TryGetValue("a", out string? a));
        Assert.Equal("A again", a);

        cache.Set("a", "A once more"); // used again: now the newest
        cache.Set("d", "D");
        Assert.False(cache.TryGetValue("b", out _)); // the oldest one goes
        Assert.True(cache.TryGetValue("a", out _));
        Assert.True(cache.Remove("c"));
        Assert.Equal(2, cache.Count);
    }
}

public sealed class ScreenSizeFallbackTests
{
    [Fact]
    [Trait("Category", "Windows")]
    public void TheFallback_IsTheMainMonitorInPixels()
    {
        Rect fallback = MonitorHelper.PrimaryFallback();
        Widgets.MonitorInfo main = MonitorHelper.GetMonitors().First(m => m.IsPrimary);
        Assert.Equal(main.Bounds.Width, fallback.Width);
        Assert.Equal(main.Bounds.Height, fallback.Height);
    }
}

[Collection("IslandStore")]
public sealed class DesktopIslandWorkAreaTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public DesktopIslandWorkAreaTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void MovingTheTaskbar_MovesTheDesktopIsland_AndNothingElseDoes()
    {
        DynamicFixtures.Sta(() =>
        {
            Rect area = new(0, 0, 1280, 680); // taskbar at the bottom
            var controller = new DesktopIslandController(() => area);
            controller.SetEnabled(true);
            try
            {
                IslandWindow first = controller.Window!;
                Assert.Equal(area, controller.Area);

                Assert.False(controller.WorkAreaMaybeChanged()); // another desktop preference changed (a wallpaper, say): left alone
                Assert.Same(first, controller.Window);

                area = new Rect(0, 40, 1280, 680); // the taskbar moved to the top
                Assert.True(controller.WorkAreaMaybeChanged());
                Assert.NotSame(first, controller.Window);
                Assert.Equal(area, controller.Area);
                Assert.True(controller.IsRunning);
            }
            finally
            {
                controller.SetEnabled(false);
            }
        });
    }
}

public sealed class AdBridgeConnectionTests
{
    private static async Task<bool> ClosedByServerWithin(TcpClient client, TimeSpan time)
    {
        using var cts = new CancellationTokenSource(time);
        try
        {
            int n = await client.GetStream().ReadAsync(new byte[16], cts.Token);
            return n == 0; // the server closed it
        }
        catch (OperationCanceledException)
        {
            return false; // still open
        }
        catch (IOException)
        {
            return true; // reset by the server
        }
    }

    [Fact]
    public async Task IdleConnections_AreClosed_AndCannotCrowdOutTheExtension()
    {
        var monitor = new AdMonitor();
        using var server = new AdBridgeServer(monitor, 0, () => DateTime.UtcNow);
        if (!server.Start()) return; // a sandbox without sockets

        var idle = new List<TcpClient>();
        try
        {
            for (int i = 0; i < AdBridgeServer.MaxConnections + 4; i++)
            {
                var c = new TcpClient();
                await c.ConnectAsync("127.0.0.1", server.Port);
                idle.Add(c);
            }

            // Beyond the limit, connections are closed straight away instead of each holding a task and a buffer for ever.
            bool[] extra = await Task.WhenAll(idle.Skip(AdBridgeServer.MaxConnections).Select(c => ClosedByServerWithin(c, TimeSpan.FromSeconds(1))));
            Assert.All(extra, Assert.True);

            // The ones within the limit are closed once the request deadline passes without a request.
            var clock = Stopwatch.StartNew();
            bool[] held = await Task.WhenAll(idle.Take(AdBridgeServer.MaxConnections).Select(c => ClosedByServerWithin(c, AdBridgeServer.RequestDeadline + TimeSpan.FromSeconds(3))));
            Assert.All(held, Assert.True);
            Assert.True(clock.Elapsed < AdBridgeServer.RequestDeadline + TimeSpan.FromSeconds(3));

            // ...and the extension is answered again.
            using var ok = new TcpClient();
            await ok.ConnectAsync("127.0.0.1", server.Port);
            string json = "{\"adPlaying\":true,\"canSkip\":false}";
            byte[] request = Encoding.ASCII.GetBytes($"POST /v1/state HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\nX-Drift: 1\r\nContent-Length: {json.Length}\r\n\r\n{json}");
            await ok.GetStream().WriteAsync(request);
            var buf = new byte[512];
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            int n = await ok.GetStream().ReadAsync(buf, cts.Token);
            Assert.StartsWith("HTTP/1.1 200", Encoding.ASCII.GetString(buf, 0, n));
        }
        finally
        {
            foreach (TcpClient c in idle) c.Dispose();
        }
    }
}
