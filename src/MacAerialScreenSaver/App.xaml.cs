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
                RunSaver();
                break;

            case LaunchMode.Preview:
                // The tiny preview pane in Windows' dialog is not supported yet. Exit quietly.
                Shutdown();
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

            default:
                ShowSettings();
                break;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void RunSaver()
    {
        _singleInstance = new Mutex(initiallyOwned: true, @"Local\MacAerialScreenSaver.Run", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            AppLog.Info("Another instance is already running; exiting.");
            Shutdown();
            return;
        }

        SaverSettings settings = SettingsStore.Load();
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

        IReadOnlyList<Rect> monitors = MonitorHelper.GetMonitorBoundsInPixels();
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
                ? new PlaylistController(playlist.Entries, settings.Shuffle)
                : null;
            string? message = showsVideo ? noVideoMessage : null;

            var window = new ScreenSaverWindow(monitors[i], settings, controller, message, playAudio);
            window.Show();
            windows.Add(window);
        }

        // Make sure keyboard input reaches one of our windows.
        windows[Math.Max(0, videoMonitor)].Activate();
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

    private void ShowSettings()
    {
        var window = new SettingsWindow();
        window.Closed += (_, _) => Shutdown();
        window.Show();
    }
}
