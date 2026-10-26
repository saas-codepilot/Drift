using System.Threading;
using System.Windows;

namespace MacAerialScreenSaver;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
        AppLog.Info($"Started in {options.Mode} mode.");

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
        VideoSelection video = VideoSupport.Select(settings);
        AppLog.Info(video.IsPlayable
            ? $"Selected video: {video.FilePath}"
            : $"No playable video: {video.Problem}");

        IReadOnlyList<Rect> monitors = MonitorHelper.GetMonitorBoundsInPixels();
        AppLog.Info($"Found {monitors.Count} monitor(s).");

        var windows = new List<ScreenSaverWindow>();
        foreach (Rect bounds in monitors)
        {
            // Every monitor shows the video, but only the first window plays sound.
            bool playAudio = windows.Count == 0;
            var window = new ScreenSaverWindow(bounds, settings, video, playAudio);
            window.Show();
            windows.Add(window);
        }

        // Make sure keyboard input reaches one of our windows.
        windows[0].Activate();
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
