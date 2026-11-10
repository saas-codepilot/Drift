using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using MacAerialScreenSaver.Library;
using MacAerialScreenSaver.Playback;

namespace MacAerialScreenSaver;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppIdentity.Apply();
        ThemeManager.Apply(SettingsStore.Load().Theme);

        // A screen saver must never get stuck fullscreen, so any crash logs and exits.
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Unhandled UI exception", args.Exception);
            args.Handled = true;
            Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Unhandled exception", args.ExceptionObject as Exception);

        LaunchOptions options = LaunchOptions.Parse(e.Args);
        AppLog.Info(options.Mode == LaunchMode.Run
            ? (options.IsManualTest
                ? "Started in screen saver mode as a manual TEST from the settings window."
                : "Started in screen saver mode (from Windows after the idle time, or from a command line with /s).")
            : $"Started in {options.Mode} mode.");

        switch (options.Mode)
        {
            case LaunchMode.Run:
                RunSaver(options.IsManualTest);
                break;

            case LaunchMode.Preview:
                // Windows' own preview box: a small child window with the AeroScape icon. Without a real window handle
                // (the CI smoke test passes 0) or if drawing fails, exit quietly.
                _previewPane = PreviewPane.TryOpen(options.ParentWindow, () => Dispatcher.BeginInvoke(new Action(Shutdown)));
                if (_previewPane is null)
                {
                    Shutdown();
                }

                break;

            case LaunchMode.Trial:
                ShowTrial();
                break;

            case LaunchMode.SelfTest:
                RunSelfTest(options.Extra);
                break;

            case LaunchMode.Codecs:
                _ = RunCodecsAsync(options.Extra);
                break;

            case LaunchMode.Diagnose:
                _ = RunDiagnoseAsync(options.Extra);
                break;

            case LaunchMode.Tray:
                StartGalleryMode(startHidden: true);
                break;

            default:
                StartGalleryMode(startHidden: false);
                break;
        }
    }

    // Sleep after the screen saver: the timer belongs to one saver run (this process), is stopped on every exit, and the
    // sleep request is made only after the saver windows are gone, so the PC wakes to the lock screen and not to a saver.
    private PreviewPane? _previewPane;
    private System.Windows.Threading.DispatcherTimer? _sleepTicker;
    private SleepTimer? _sleepTimer;
    private bool _sleepWhenClosed;

    private CrashGuard? _crashGuard;

    protected override void OnExit(ExitEventArgs e)
    {
        _crashGuard?.End();
        _previewPane?.Dispose();
        _sleepTicker?.Stop();
        _sleepTimer?.Cancel();
        _tray?.Dispose();
        _galleryMutex?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);

        if (_sleepWhenClosed)
        {
            string? problem = PcSleep.Request();
            AppLog.Info(problem is null ? "Sleep requested from Windows." : "Sleep after the screen saver did not work: " + problem);
        }
    }

    private void StartSleepTimer(SaverSettings settings)
    {
        if (!settings.SleepAfterSaver)
        {
            return;
        }

        var after = TimeSpan.FromMinutes(SleepTimer.ClampMinutes(settings.SleepAfterMinutes));
        _sleepTimer = new SleepTimer(after);
        _sleepTimer.Start();
        _sleepTicker = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _sleepTicker.Tick += (_, _) =>
        {
            if (_sleepTimer is not null && _sleepTimer.Poll())
            {
                _sleepTicker?.Stop();
                _sleepWhenClosed = true;
                AppLog.Info($"The screen saver has run for {after.TotalMinutes:0} minute(s): closing it and putting the PC to sleep.");
                Shutdown();
            }
        };
        _sleepTicker.Start();
        AppLog.Info($"Sleep after the screen saver is on: the PC will sleep {after.TotalMinutes:0} minute(s) after the saver started, unless you use it first.");
    }

    private void RunSaver(bool manualTest)
    {
        if (!manualTest && SettingsStore.Load().Paused)
        {
            AppLog.Info("The screen saver is paused (tray menu, Pause Screensaver); not starting.");
            Shutdown();
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\MacAerialScreenSaver.Run", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            AppLog.Info("Another instance is already running; exiting.");
            Shutdown();
            return;
        }

        SaverSettings settings = SettingsStore.Load();

        // If the last runs ended without closing normally (crash, killed process), start in the basic player this time.
        _crashGuard = new CrashGuard(SettingsStore.FolderPath);
        int uncleanRuns = _crashGuard.Begin();
        bool safeMode = settings.AutoRecover && CrashGuard.UseSafeMode(uncleanRuns);
        if (uncleanRuns > 0)
        {
            AppLog.Info($"The screen saver did not close normally the last {uncleanRuns} time(s)." + (safeMode ? " Starting in the basic player to be safe." : ""));
        }

        var history = PlayHistory.Load();
        Catalog catalog = CatalogLoader.Load();
        var store = new LibraryStore(LibraryStore.DefaultFolder);
        PlaylistResult playlist = PlaylistBuilder.Build(settings, store, catalog);
        foreach (string problem in playlist.Problems)
        {
            AppLog.Info("Playlist: " + problem);
        }

        AppLog.Info($"Playlist has {playlist.Entries.Count} video(s): " + string.Join("; ", playlist.Entries.Select(e => e.Title)));

        string? noVideoMessage = null;
        if (playlist.Entries.Count == 0)
        {
            noVideoMessage = playlist.Problems.Count > 0
                ? string.Join("\n", playlist.Problems.Take(3))
                : "No videos have been selected.";
        }

        IReadOnlyList<Widgets.MonitorInfo> monitorInfos = MonitorHelper.GetMonitors();
        IReadOnlyList<Rect> monitors = monitorInfos.Select(m => m.Bounds).ToList();
        AppLog.Info($"Found {monitors.Count} monitor(s); video on {(settings.AllMonitors ? "all of them" : "the main one")}.");

        // The main monitor has its top-left corner at (0, 0) in virtual-desktop pixels.
        int videoMonitor = MonitorSelector.PickPrimary(monitors.Select(m => m.X == 0 && m.Y == 0).ToList());

        var windows = new List<ScreenSaverWindow>();
        for (int i = 0; i < monitors.Count; i++)
        {
            bool showsVideo = settings.AllMonitors || i == videoMonitor;
            bool playAudio = showsVideo && !windows.Any(w => w.PlaysVideo);

            // Each monitor with video gets its own order, so with several monitors they show different videos.
            PlaylistController? controller = showsVideo && playlist.Entries.Count > 0
                ? new PlaylistController(playlist.Entries, settings.PlayOrder, null, history)
                : null;
            string? message = showsVideo ? noVideoMessage : null;

            var window = new ScreenSaverWindow(monitors[i], settings, controller, message, playAudio) { History = history, ForceFallback = safeMode };
            window.Show();
            windows.Add(window);
        }

        // Make sure keyboard input reaches one of our windows.
        windows[Math.Max(0, videoMonitor)].Activate();

        // Widgets (clock, date) live in their own click-through windows above the video windows; the video player is not involved.
        IReadOnlyList<Widgets.WidgetOverlayWindow> overlays = Widgets.WidgetOverlays.Show(Widgets.WidgetStore.Load(), monitorInfos);
        if (overlays.Count > 0)
        {
            // Activating a video window can bring it above the overlays, so put them back on top shortly after start.
            var raise = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            int raises = 0;
            raise.Tick += (_, _) =>
            {
                foreach (Widgets.WidgetOverlayWindow o in overlays) o.RaiseToTop();
                if (++raises >= 5) raise.Stop();
            };
            raise.Start();
            foreach (Widgets.WidgetOverlayWindow o in overlays) o.RaiseToTop();
        }

        StartSleepTimer(settings);

        // Locking the PC, signing out, switching user or going to sleep ends the saver instead of leaving it behind the lock screen.
        void StopBecauseOfSession() => Dispatcher.BeginInvoke(new Action(() =>
        {
            AppLog.Info("Session lock, sign-out or sleep: closing the screen saver.");
            Shutdown();
        }));
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.SessionLogoff
                or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect or Microsoft.Win32.SessionSwitchReason.RemoteConnect)
            {
                StopBecauseOfSession();
            }
        };
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
            {
                StopBecauseOfSession();
            }
        };

        // A monitor plugged in, unplugged or changed in resolution leaves our windows in the wrong places, so the saver
        // ends and the next start lays itself out again. Windows can raise this event while the saver is starting, so the first seconds are ignored.
        DateTime startedAt = DateTime.UtcNow;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) =>
        {
            if ((DateTime.UtcNow - startedAt).TotalSeconds > 4)
            {
                AppLog.Info("The display layout changed: closing the screen saver.");
                Dispatcher.BeginInvoke(new Action(Shutdown));
            }
        };
    }

    /// <summary>
    /// /selftest listfile: plays the videos named in the text file (one path per line) in the real player on the first
    /// monitor with a 1 second crossfade, waits for two videos and a completed crossfade, writes listfile.result.txt
    /// and exits 0 only on a pass. Used by CI and for support. It runs the same ScreenSaverWindow as the real saver.
    /// </summary>
    private void RunSelfTest(string? listFile)
    {
        var judge = new SelfTestJudge();
        string resultFile = (listFile ?? "selftest") + ".result.txt";

        void Finish(bool timedOut, string extra)
        {
            string report = judge.Report(timedOut) + Environment.NewLine + extra;
            try
            {
                File.WriteAllText(resultFile, report);
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not write the self-test result", ex);
            }

            AppLog.Info("Self-test: " + report.Split('\n')[0].Trim());
            Shutdown(judge.Passed ? 0 : 3);
        }

        try
        {
            List<string> paths = File.ReadAllLines(listFile ?? "").Select(l => l.Trim()).Where(File.Exists).ToList();
            if (paths.Count < 2)
            {
                judge.Add("error", "the self-test needs a list file with at least two existing videos");
                Finish(false, "");
                return;
            }

            var entries = paths.Select(p => new PlaylistEntry("file:" + p, p, Path.GetFileNameWithoutExtension(p), "", false)).ToList();
            var settings = new SaverSettings { Shuffle = false, Muted = true, FadeSeconds = 1, FillScreen = true };
            settings.Normalize();
            IReadOnlyList<Rect> monitors = MonitorHelper.GetMonitorBoundsInPixels();
            string extra = $"monitors: {monitors.Count}, first {monitors[0].Width:0}x{monitors[0].Height:0}; videos: {string.Join("; ", paths.Select(Path.GetFileName))}";

            var window = new ScreenSaverWindow(monitors[0], settings, new PlaylistController(entries, false), null, false) { SelfTestSink = judge.Add };
            window.Show();

            var clock = Stopwatch.StartNew();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (_, _) =>
            {
                bool timedOut = clock.Elapsed > TimeSpan.FromSeconds(90);
                if (judge.Done || timedOut)
                {
                    timer.Stop();
                    Finish(timedOut, extra);
                }
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            AppLog.Error("Self-test failed to start", ex);
            judge.Add("fatal", ex.ToString());
            Finish(false, "");
        }
    }

    /// <summary>/diagnose [file]: no window. Writes the connection report and exits 0 only if everything works.</summary>
    private async Task RunDiagnoseAsync(string? path)
    {
        int exitCode = 1;
        try
        {
            path ??= DiagnosticsWindow.ReportPath;
            Catalog catalog = CatalogLoader.Load();
            string sample = catalog.Items.FirstOrDefault(i => i.SourceId == "commons")?.SourceKey ?? "File:Night view of Chicago.webm";
            DiagnosticsResult result = await NetworkDiagnostics.RunAsync(sample, null, CancellationToken.None);
            string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(path, result.Report);
            AppLog.Info("Diagnose: " + result.Verdict);
            exitCode = result.InternetOk && result.ApiOk && result.FileOk ? 0 : 2;
        }
        catch (Exception ex)
        {
            AppLog.Error("Diagnose failed", ex);
        }

        Shutdown(exitCode);
    }

    /// <summary>/codecs [file]: no visible window. Writes what WebView2 can decode on this PC and exits 0 if the report was produced.</summary>
    private async Task RunCodecsAsync(string? path)
    {
        int exitCode = 1;
        try
        {
            string report = await CodecProbe.RunAsync();
            path ??= Path.Combine(SettingsStore.FolderPath, "codecs.txt");
            string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(path, report);
            AppLog.Info("Codecs: " + report.Replace(Environment.NewLine, " | "));
            exitCode = report.Contains("canPlayType=", StringComparison.Ordinal) ? 0 : 2;
        }
        catch (Exception ex)
        {
            AppLog.Error("Codec check failed", ex);
        }

        Shutdown(exitCode);
    }

    private void ShowTrial()
    {
        var window = new Trial.TrialWindow();
        window.Closed += (_, _) => Shutdown();
        window.Show();
    }

    // ---- gallery window, tray icon, single instance ----

    private TrayManager? _tray;
    private SettingsWindow? _gallery;
    private Mutex? _galleryMutex;
    private EventWaitHandle? _showSignal;
    private bool _exiting;

    private const string ShowSignalName = @"Local\AeroScape.ShowGallery";

    /// <summary>True while the tray icon exists, so closing the window can hide it instead of quitting.</summary>
    internal bool TrayAvailable => _tray is not null;

    /// <summary>
    /// Opens the gallery (or hands over to the copy that is already running) and puts the icon in the tray.
    /// Starting AeroScape a second time never opens a second window: it asks the first copy to show itself and exits.
    /// </summary>
    private void StartGalleryMode(bool startHidden)
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        _galleryMutex = new Mutex(initiallyOwned: true, @"Local\AeroScape.Gallery", out bool isFirst);
        if (!isFirst)
        {
            AppLog.Info("AeroScape is already running; asking it to show its window.");
            try
            {
                _showSignal.Set();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Could not signal the running copy", ex);
            }

            _showSignal.Dispose();
            _showSignal = null;
            Shutdown();
            return;
        }

        var waiter = new Thread(() =>
        {
            while (_showSignal is { } signal && signal.WaitOne())
            {
                if (_exiting)
                {
                    break;
                }

                Dispatcher.BeginInvoke(new Action(OpenGallery));
            }
        }) { IsBackground = true, Name = "AeroScape show-window signal" };
        waiter.Start();

        SaverSettings settings = SettingsStore.Load();
        try
        {
            _tray = new TrayManager(settings.Paused);
            _tray.OpenRequested += OpenGallery;
            _tray.StartRequested += StartSaverNow;
            _tray.PauseToggled += TogglePause;
            _tray.ExitRequested += ExitApp;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            AppLog.Error("Could not create the tray icon; the window will close normally", ex);
            _tray = null;
        }

        if (!startHidden || _tray is null)
        {
            OpenGallery();
        }
    }

    private void OpenGallery()
    {
        if (_exiting)
        {
            return;
        }

        if (_gallery is null)
        {
            _gallery = new SettingsWindow();
            _gallery.Closed += (_, _) =>
            {
                _gallery = null;
                // A real close (Cancel button, or the tray option is off) ends the program when there is no tray to return to.
                if (_tray is null || !SettingsStore.Load().CloseToTray)
                {
                    ExitApp();
                }
            };
            _gallery.Show();
        }
        else
        {
            if (!_gallery.IsVisible)
            {
                _gallery.Show();
            }

            if (_gallery.WindowState == WindowState.Minimized)
            {
                _gallery.WindowState = WindowState.Normal;
            }
        }

        _gallery.Activate();
    }

    internal void StartSaverNow()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = exe, Arguments = "/s /test", UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Error("Could not start the screen saver from the tray", ex);
            _tray?.ShowBalloon("AeroScape", "The screen saver could not be started: " + ex.Message);
        }
    }

    internal void TogglePause()
    {
        bool paused = !SettingsStore.Load().Paused;
        SettingsStore.Update(s => s.Paused = paused);
        _tray?.SetPaused(paused);
        _gallery?.SyncPaused(paused);
    }

    internal void SyncTrayPaused(bool paused) => _tray?.SetPaused(paused);

    internal void NotifyTray(string text) => _tray?.ShowBalloon("AeroScape", text);

    internal void ExitApp()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        try
        {
            _showSignal?.Set();
        }
        catch (ObjectDisposedException)
        {
            // Already closed.
        }

        _gallery?.CloseForReal();
        Shutdown();
    }
}
