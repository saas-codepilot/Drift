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

            default:
                ShowConfigurePlaceholder();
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

        var windows = new List<ScreenSaverWindow>();
        foreach (Rect bounds in MonitorHelper.GetMonitorBoundsInPixels())
        {
            var window = new ScreenSaverWindow(bounds, settings);
            window.Show();
            windows.Add(window);
        }

        // Make sure keyboard input reaches one of our windows.
        windows[0].Activate();
    }

    private void ShowConfigurePlaceholder()
    {
        MessageBox.Show(
            "The settings window is not built yet (planned for milestone 4).\n\n" +
            $"Settings file: {SettingsStore.FilePath}\n" +
            $"Log file: {AppLog.LogFilePath}\n\n" +
            "To test the saver, run this program with the argument /s.",
            "MacAerialScreenSaver",
            MessageBoxButton.OK,
            MessageBoxImage.Information);

        Shutdown();
    }
}
