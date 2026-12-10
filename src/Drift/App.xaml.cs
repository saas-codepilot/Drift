using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Drift.Library;
using Drift.Playback;

namespace Drift;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        LegacyMigration.Run();
        AppIdentity.Apply();
        ThemeManager.Apply(SettingsStore.Load().Theme);

        // A screen saver must never get stuck fullscreen, so any crash there logs and exits. In the settings window a crash must NOT end the app:
        // closing the window would only hide it in the notification area, which looks like the window "closed by itself". There the error is logged and shown.
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Unhandled UI exception", args.Exception);
            args.Handled = true;
            if (_uiErrors is not null)
            {
                _uiErrors.Add(args.Exception.ToString());
                return;
            }

            if (_keepRunningOnUiError)
            {
                ReportSettingsProblem(args.Exception);
                return;
            }

            Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Unhandled exception", args.ExceptionObject as Exception);

        LaunchOptions options = LaunchOptions.Parse(e.Args);
        _keepRunningOnUiError = options.Mode is LaunchMode.Configure or LaunchMode.Tray or LaunchMode.Trial;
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
                // Windows' own preview box: a small child window with the Drift icon. Without a real window handle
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

            case LaunchMode.TabTest:
                _ = RunTabTestAsync(options.Extra);
                break;

            case LaunchMode.MediaTest:
                _ = Dynamic.MediaTestRunner.RunAsync(options.Extra, Environment.GetCommandLineArgs());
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
    private bool _keepRunningOnUiError;
    private List<string>? _uiErrors;
    private int _problemsShown;

    private void ReportSettingsProblem(Exception ex)
    {
        if (_problemsShown++ >= 3) return;
        MessageBox.Show(
            "Something went wrong in this window, but Drift is still running and your settings are unchanged.\n\n" + ex.Message + "\n\nThe details are in the log (Settings > Diagnostics).",
            "Drift", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>
    /// /tabtest file: opens the real settings window, shows every tab twice, and writes whether anything threw, closed, hid or minimised the window.
    /// Exits 0 only when every tab opened cleanly. Used by CI to guard against a tab that closes the window.
    /// </summary>
    private async Task RunTabTestAsync(string? file)
    {
        string resultFile = file ?? "tabtest.result.txt";
        _uiErrors = new List<string>();
        var report = new System.Text.StringBuilder();
        bool ok = true;
        SettingsWindow? window = null;
        try
        {
            window = new SettingsWindow();
            bool closing = false;
            window.Closing += (_, _) => closing = true;
            window.Show();
            await Task.Delay(3500); // the Widget Studio is built when the window is idle

            for (int pass = 1; pass <= 2; pass++)
            {
                foreach (System.Windows.Controls.TabItem tab in window.Tabs)
                {
                    int errorsBefore = _uiErrors.Count;
                    window.SelectTab(tab);
                    window.UpdateLayout();
                    await Task.Delay(700);
                    string name = tab.Header?.ToString() ?? "?";
                    bool shown = window.IsVisible && window.WindowState != WindowState.Minimized && !closing;
                    bool clean = _uiErrors.Count == errorsBefore;
                    string extra = ReferenceEquals(tab, window.Tabs.FirstOrDefault(t => t.Header?.ToString() == "Widgets")) && window.Studio is { } studio ? "; " + studio.LayoutReport() : "";
                    report.AppendLine($"pass {pass} tab '{name}': {(shown && clean ? "ok" : "FAIL")} (window visible: {shown}, new errors: {_uiErrors.Count - errorsBefore}){extra}");
                    if (pass == 1 && tab.Content is DependencyObject tabContent)
                    {
                        await Task.Delay(AccessibleNames.MinPassInterval + TimeSpan.FromMilliseconds(400)); // a naming pass follows a newly opened tab within this time
                        // Controls a screen reader could not name on this tab: every one is a regression.
                        List<string> unnamed = AccessibleNames.Unnamed(tabContent);
                        if (unnamed.Count > 0) ok = false;
                        report.AppendLine($"accessibility tab '{name}': {(unnamed.Count == 0 ? "every control has a name" : unnamed.Count + " without a name")}");
                        foreach (string u in unnamed.Take(15)) report.AppendLine("    - " + u);
                    }
                    if (!shown || !clean) ok = false;
                }
            }

            // Layout audit: every tab at the smallest, the default and a full-HD window. Reports anything cut off at the right edge.
            window.WindowState = WindowState.Normal;
            int layoutIssues = 0;
            foreach ((double w, double h) in new[] { (900.0, 600.0), (1240.0, 820.0), (1880.0, 1000.0) })
            {
                window.Width = w;
                window.Height = h;
                foreach (System.Windows.Controls.TabItem tab in window.Tabs)
                {
                    window.SelectTab(tab);
                    window.UpdateLayout();
                    await Task.Delay(350);
                    if (tab.Content is not FrameworkElement content) continue;
                    List<string> found = LayoutAudit.Find(content);
                    layoutIssues += found.Count;
                    report.AppendLine($"layout {w:0}x{h:0} tab '{tab.Header}': {(found.Count == 0 ? "ok" : found.Count + " issue(s)")}");
                    foreach (string line in found.Take(25)) report.AppendLine("    - " + line);
                }
            }

            report.AppendLine($"layout audit: {layoutIssues} issue(s) in total");
            if (layoutIssues > 0) ok = false; // something is cut off at the edge on at least one tab

            if (window.DynamicStudio is null)
            {
                report.AppendLine("FAIL: the Dynamic Studio tab has no content (it could not be built).");
                ok = false;
            }
        }
        catch (Exception ex)
        {
            ok = false;
            report.AppendLine("The settings window could not be opened or driven: " + ex);
        }

        foreach (string error in _uiErrors) report.AppendLine("UI exception: " + error);
        report.Insert(0, (ok ? "PASS: every tab of the settings window opened without an error and the window stayed visible." : "FAIL: a tab raised an error or hid the window.") + Environment.NewLine);
        try
        {
            File.WriteAllText(resultFile, report.ToString());
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not write the tab test result", ex);
        }

        AppLog.Info("Tab test: " + report.ToString().Split('\n')[0].Trim());
        window?.CloseForReal();
        Shutdown(ok ? 0 : 1);
    }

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

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\Drift.Run", out bool isFirstInstance);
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
        AppLog.Info($"Found {monitorInfos.Count} monitor(s): " + string.Join("; ", monitorInfos.Select(m => m.DisplayName + " " + m.Detail())));

        // One window per monitor (or one panorama window across several), each with its own playlist; see MultiMonitor.MonitorPlan.
        var session = new MultiMonitor.MonitorSession(settings, playlist, noVideoMessage, history, safeMode);
        session.Apply(monitorInfos);

        // Make sure keyboard input reaches one of our windows.
        session.ActivateOne();

        StartSleepTimer(settings);
        ScreenSaverWindow.UserEndedSaver = SaverLock.HookFor(settings, manualTest); // "ask for my PIN" when a person ends the saver, if that is on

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
        // A monitor plugged in, unplugged, a changed resolution or a new main display: wait until Windows has settled, then lay the windows out again.
        // Windows that are still right are left alone, so playback does not restart for nothing. If no window is left, the saver ends instead of leaving a dead screen.
        var settle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            try
            {
                session.Apply(MonitorHelper.GetMonitors());
                if (session.WindowCount == 0)
                {
                    AppLog.Info("No screen saver window is left after the display change: closing the screen saver.");
                    Shutdown();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not lay the screen saver out again after the display change; closing it", ex);
                Shutdown();
            }
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            AppLog.Info("The display layout changed; checking the monitors again.");
            settle.Stop();
            settle.Start();
        }));
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
            {
                StopBecauseOfSession();
            }
            else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            {
                // Displays often come back in a different order or size after wake: check them again once Windows has settled.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    AppLog.Info("Resumed from sleep; checking the monitors again.");
                    settle.Stop();
                    settle.Start();
                }));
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

    private const string ShowSignalName = @"Local\Drift.ShowGallery";

    /// <summary>True while the tray icon exists, so closing the window can hide it instead of quitting.</summary>
    internal bool TrayAvailable => _tray is not null;

    /// <summary>
    /// Opens the gallery (or hands over to the copy that is already running) and puts the icon in the tray.
    /// Starting Drift a second time never opens a second window: it asks the first copy to show itself and exits.
    /// </summary>
    private void StartGalleryMode(bool startHidden)
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        _galleryMutex = new Mutex(initiallyOwned: true, @"Local\Drift.Gallery", out bool isFirst);
        if (!isFirst)
        {
            AppLog.Info("Drift is already running; asking it to show its window.");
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
        }) { IsBackground = true, Name = "Drift show-window signal" };
        waiter.Start();

        SaverSettings settings = SettingsStore.Load();
        try
        {
            _tray = new TrayManager(settings.Paused);
            _tray.OpenRequested += OpenGallery;
            _tray.StartRequested += StartSaverNow;
            _tray.PauseToggled += TogglePause;
            _tray.DesktopIslandToggled += () => Dynamic.DesktopIslandController.Shared.SetEnabled(!Dynamic.DesktopIslandController.Shared.Settings.DesktopEnabled);
            Dynamic.DesktopIslandController.Shared.Changed += SyncDesktopIslandTray;
            _tray.FocusToggled += () => Dynamic.FocusMode.Shared.Toggle();
            Dynamic.FocusMode.Shared.Changed += () => _tray?.SetFocus(Dynamic.FocusMode.Shared.Active);
            Dynamic.FocusMode.Shared.Finished += () => _tray?.ShowBalloon("Focus session finished", "Your focus time is up. Everything is back as it was.");
            _tray.ExitRequested += ExitApp;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            AppLog.Error("Could not create the tray icon; the window will close normally", ex);
            _tray = null;
        }

        // Desktop Mode comes back by itself when it was left on.
        Dynamic.DesktopIslandController.Shared.Apply();
        Audio.VisualizerModes.Shared.Start(); // the floating and edge visualizers come back when they were left on
        Audio.ModeEffects.AmbientScale = () => Dynamic.FocusMode.Shared.AmbientScale; // Focus Mode's ambient strength
        Dynamic.FocusMode.Shared.StartTimer(); // ends a focus session when its time is up
        Audio.ArtworkColorFeed.Shared.Start(); // they take the colours of the song's artwork even while the Island is hidden
        Dynamic.IslandShortcut.StartInTray(Dynamic.DesktopIslandController.Shared.Settings); // the global show / hide shortcut
        Dynamic.PlayPauseShortcut.StartInTray(Dynamic.DesktopIslandController.Shared.Settings); // the global play / pause shortcut

        if (!startHidden || _tray is null)
        {
            OpenGallery();
        }
    }

    private void SyncDesktopIslandTray() => _tray?.SetDesktopIsland(Dynamic.DesktopIslandController.Shared.IsRunning && Dynamic.DesktopIslandController.Shared.Settings.DesktopEnabled);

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
            _tray?.ShowBalloon("Drift", "The screen saver could not be started: " + ex.Message);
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

    internal void NotifyTray(string text) => _tray?.ShowBalloon("Drift", text);

    internal void ExitApp()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        Dynamic.DesktopIslandController.Shared.Stop();
        Audio.VisualizerModes.Shared.Stop();
        try
        {
            Audio.AudioStudio.Shared.SaveNow(); // a switch made a moment ago (the Island's Edge button) must not be lost to the short save delay
        }
        catch (Exception ex)
        {
            AppLog.Error("Saving the audio settings on exit failed", ex);
        }

        Audio.ArtworkColorFeed.Shared.Stop();
        Dynamic.FocusMode.Shared.StopTimer();
        Dynamic.IslandShortcut.StopTray();
        Dynamic.PlayPauseShortcut.StopTray();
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
