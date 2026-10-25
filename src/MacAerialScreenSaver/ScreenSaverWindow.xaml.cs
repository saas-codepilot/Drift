using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MacAerialScreenSaver;

/// <summary>
/// One borderless, topmost window covering exactly one monitor. It plays the chosen video
/// in a loop. Any key press, mouse click, mouse wheel, touch, or meaningful mouse movement
/// ends the saver.
/// </summary>
public partial class ScreenSaverWindow : Window
{
    // Ignore tiny mouse jitter, and ignore everything right after launch
    // (a key or click that started the saver must not immediately close it).
    private const double MouseMoveThresholdDips = 8;
    private static readonly TimeSpan InputGracePeriod = TimeSpan.FromMilliseconds(600);

    // If the video has not opened after this long, tell the user instead of showing a silent black screen.
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(15);

    private static bool s_exitRequested;

    private readonly Rect _boundsInPixels;
    private readonly VideoSelection _video;
    private readonly string _label;
    private readonly Stopwatch _sinceCreated = Stopwatch.StartNew();
    private Point? _mouseBaseline;
    private DispatcherTimer? _openTimer;
    private int _loopCount;

    /// <param name="boundsInPixels">The monitor area this window covers, in physical pixels.</param>
    /// <param name="settings">User settings (mute and volume are used here).</param>
    /// <param name="video">The video to play, or the reason there is none.</param>
    /// <param name="playAudio">
    /// Only one window should play sound. Every window plays the same video, so audio
    /// from all of them would be several overlapping copies.
    /// </param>
    internal ScreenSaverWindow(Rect boundsInPixels, SaverSettings settings, VideoSelection video, bool playAudio)
    {
        InitializeComponent();

        _boundsInPixels = boundsInPixels;
        _video = video;
        _label = $"monitor {boundsInPixels.X:0},{boundsInPixels.Y:0} ({boundsInPixels.Width:0}x{boundsInPixels.Height:0})";

        Player.IsMuted = settings.Muted || !playAudio;
        Player.Volume = settings.Volume;

        PreviewKeyDown += (_, _) => ExitIfArmed();
        PreviewMouseDown += (_, _) => ExitIfArmed();
        PreviewMouseWheel += (_, _) => ExitIfArmed();
        PreviewTouchDown += (_, _) => ExitIfArmed();
        PreviewMouseMove += OnPreviewMouseMove;

        Player.MediaOpened += OnMediaOpened;
        Player.MediaEnded += OnMediaEnded;
        Player.MediaFailed += OnMediaFailed;

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Position in physical pixels so the window covers the monitor exactly,
        // regardless of DPI scaling or monitor arrangement.
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        bool ok = SetWindowPos(
            hwnd,
            HwndTopmost,
            (int)_boundsInPixels.X,
            (int)_boundsInPixels.Y,
            (int)_boundsInPixels.Width,
            (int)_boundsInPixels.Height,
            SwpShowWindow);

        if (!ok)
        {
            AppLog.Error($"SetWindowPos failed (Win32 error {Marshal.GetLastWin32Error()}); falling back to maximized.");
            WindowState = WindowState.Maximized;
        }
    }

    // ---- video playback ----

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_video.IsPlayable)
        {
            string problem = _video.Problem ?? "No video has been selected.";
            AppLog.Info($"[{_label}] Nothing to play: {problem}");
            ShowStatus($"{problem}\n\nOpen the settings (run this program without arguments) to choose a video.");
            return;
        }

        try
        {
            _openTimer = new DispatcherTimer { Interval = OpenTimeout };
            _openTimer.Tick += OnOpenTimeout;
            _openTimer.Start();

            AppLog.Info($"[{_label}] Loading video: {_video.FilePath}");
            Player.Source = new Uri(_video.FilePath!, UriKind.Absolute);
            Player.Play();
        }
        catch (Exception ex)
        {
            // A screen saver must never crash while starting; log and show a message instead.
            AppLog.Error($"[{_label}] Could not start playback", ex);
            ShowStatus(MediaErrorText.Describe(ex));
        }
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        StopOpenTimer();
        StatusText.Visibility = Visibility.Collapsed;

        string duration = Player.NaturalDuration.HasTimeSpan
            ? Player.NaturalDuration.TimeSpan.ToString()
            : "unknown";

        AppLog.Info(
            $"[{_label}] Video opened: {Player.NaturalVideoWidth}x{Player.NaturalVideoHeight}, " +
            $"duration {duration}, has video: {Player.HasVideo}, has audio: {Player.HasAudio}, " +
            $"muted: {Player.IsMuted}, volume: {Player.Volume:0.00}");

        if (!Player.HasVideo)
        {
            AppLog.Error($"[{_label}] The file opened but contains no video track.");
            ShowStatus("This file does not contain a video track.");
        }
    }

    /// <summary>Restart from the beginning when the video ends, so it loops forever.</summary>
    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        try
        {
            Player.Position = TimeSpan.Zero;
            Player.Play();

            _loopCount++;
            if (_loopCount == 1)
            {
                AppLog.Info($"[{_label}] Video reached the end and restarted (looping works). Further loops are not logged.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"[{_label}] Could not restart the video for looping", ex);
            ShowStatus(MediaErrorText.Describe(ex));
        }
    }

    private void OnMediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        StopOpenTimer();

        AppLog.Error(
            $"[{_label}] Video failed to play (HRESULT {MediaErrorText.FormatHResult(e.ErrorException)}) " +
            $"for {_video.FilePath}",
            e.ErrorException);

        ShowStatus(MediaErrorText.Describe(e.ErrorException));
    }

    private void OnOpenTimeout(object? sender, EventArgs e)
    {
        StopOpenTimer();
        AppLog.Error($"[{_label}] The video had not opened after {OpenTimeout.TotalSeconds:0} seconds: {_video.FilePath}");
        ShowStatus("The video is taking too long to load. It may be very large, on a slow drive, or in a format Windows cannot open.");
    }

    private void StopOpenTimer()
    {
        if (_openTimer is not null)
        {
            _openTimer.Stop();
            _openTimer.Tick -= OnOpenTimeout;
            _openTimer = null;
        }
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
        StatusText.Visibility = Visibility.Visible;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        StopOpenTimer();

        try
        {
            Player.Close();
        }
        catch (Exception ex)
        {
            AppLog.Error($"[{_label}] Error while releasing the video player", ex);
        }

        RequestExit();
    }

    // ---- exit on input ----

    private bool IsArmed => _sinceCreated.Elapsed >= InputGracePeriod;

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        Point position = e.GetPosition(this);

        if (_mouseBaseline is null)
        {
            _mouseBaseline = position;
            return;
        }

        bool movedFarEnough =
            Math.Abs(position.X - _mouseBaseline.Value.X) > MouseMoveThresholdDips ||
            Math.Abs(position.Y - _mouseBaseline.Value.Y) > MouseMoveThresholdDips;

        if (movedFarEnough && IsArmed)
        {
            RequestExit();
        }
    }

    private void ExitIfArmed()
    {
        if (IsArmed)
        {
            RequestExit();
        }
    }

    /// <summary>Ends the whole application (all monitors). Safe to call repeatedly.</summary>
    private static void RequestExit()
    {
        if (s_exitRequested)
        {
            return;
        }

        s_exitRequested = true;
        Application.Current?.Shutdown();
    }

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpShowWindow = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
}
