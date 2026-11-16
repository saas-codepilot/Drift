using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>When the Island is shown, given what the user did and what is playing. Pure, so it is tested without a window.</summary>
internal static class IslandVisibility
{
    /// <param name="hiddenByUser">The user pressed Hide; it comes back on a new track or when the mouse moves.</param>
    /// <param name="idleSeconds">Seconds since the last interaction, track change or mouse movement.</param>
    public static bool Visible(IslandSettings s, bool hasMedia, bool hiddenByUser, double idleSeconds)
    {
        if (hiddenByUser) return false;
        if (s.HideWhenNoMedia && !hasMedia) return false;
        if (s.AutoHide && idleSeconds >= s.AutoHideSeconds) return false;
        return true;
    }

    /// <summary>Top-left pixel of the window: the saved point is the top centre, kept fully inside the monitor.</summary>
    public static (double X, double Y) Place(Rect monitorPx, double fx, double fy, double widthPx, double heightPx)
    {
        double x = monitorPx.X + fx * monitorPx.Width - widthPx / 2;
        double y = monitorPx.Y + fy * monitorPx.Height;
        x = Math.Clamp(x, monitorPx.X, Math.Max(monitorPx.X, monitorPx.Right - widthPx));
        y = Math.Clamp(y, monitorPx.Y, Math.Max(monitorPx.Y, monitorPx.Bottom - heightPx));
        return (x, y);
    }
}

/// <summary>
/// The floating Dynamic Island in the screen saver. Unlike the widget overlays it is NOT click-through, but it never takes the keyboard
/// focus (so keys still reach the saver window and end it). Mouse movement over it, or anywhere, never ends the saver; clicking it does not either.
/// </summary>
internal sealed class IslandWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpHideWindow = 0x0080;

    private readonly Rect _monitorPx;
    private readonly IslandSettings _settings;
    private readonly MediaSessionService _service;
    private readonly IslandView _view;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private bool _hiddenByUser;
    private string _lastTrackKey = "";
    private POINT _lastCursor;
    private bool _dragging, _moved;
    private POINT _dragStart;
    private double _startFx, _startFy;
    private bool _shown = true;

    public IslandWindow(Rect monitorBoundsInPixels, IslandSettings settings, MediaSessionService service)
    {
        _monitorPx = monitorBoundsInPixels;
        _settings = settings;
        _service = service;
        _lastCursor = new POINT { X = int.MinValue, Y = int.MinValue };

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Cursor = Cursors.Arrow;

        _view = new IslandView(settings, SendAsync, Choose) { Margin = new Thickness(16), Expanded = settings.StartExpanded };
        _view.Interacted += Touch;
        _view.HideRequested += () => _hiddenByUser = true;
        _view.ExpandedChanged += _ => Dispatcher.BeginInvoke(new Action(Reposition));
        Content = _view;

        // Dragging by the background; buttons and the seek bar handle their own clicks, so this only sees the rest.
        _view.MouseLeftButtonDown += OnDown;
        _view.MouseMove += OnDragMove;
        _view.MouseLeftButtonUp += OnUp;

        // A key can only arrive here if the window was activated anyway: it ends the saver like on any other window.
        PreviewKeyDown += (_, e) =>
        {
            if (InputRules.KeyEndsSaver(e.Key == Key.System ? e.SystemKey : e.Key)) ScreenSaverWindow.RequestExit();
        };

        SizeChanged += (_, _) => Reposition();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(Reposition));
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            Reposition();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    public IslandView View => _view;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, style | WsExToolWindow | WsExNoActivate); // deliberately NOT WS_EX_TRANSPARENT: it takes clicks
        Reposition();
    }

    public void RaiseToTop()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && _shown) SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, 0x0001 | 0x0002 | SwpNoActivate);
    }

    private Task SendAsync(MediaCommand command, TimeSpan position)
    {
        Touch();
        MediaSessionInfo? s = Selected(_service.Poll(DateTime.UtcNow));
        return _service.SendAsync(s, command, position);
    }

    private void Choose(string id)
    {
        _settings.PreferredSourceId = id;
        Touch();
        IslandStore.Save(_settings);
    }

    private MediaSessionInfo? Selected(IReadOnlyList<MediaSessionInfo> sessions) => SourceChooser.Pick(sessions, _settings.PreferredSourceId);

    private void Touch() => _lastActivityUtc = DateTime.UtcNow;

    private void Tick()
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            IReadOnlyList<MediaSessionInfo> sessions = _service.Poll(now);
            MediaSessionInfo? selected = Selected(sessions);

            // A new track brings a hidden or auto-hidden Island back.
            string key = selected is null ? "" : selected.Id + "|" + selected.Title + "|" + selected.Artist;
            if (key != _lastTrackKey && key.Length > 0)
            {
                _hiddenByUser = false;
                Touch();
            }

            _lastTrackKey = key;

            // Mouse movement only wakes the Island; it never ends the saver.
            if (GetCursorPos(out POINT p) && (p.X != _lastCursor.X || p.Y != _lastCursor.Y))
            {
                if (_lastCursor.X != int.MinValue && _shown == false && !_hiddenByUser) Touch();
                _lastCursor = p;
            }

            _view.Update(sessions, selected, now, sample: false);
            bool visible = IslandVisibility.Visible(_settings, selected is not null, _hiddenByUser, (now - _lastActivityUtc).TotalSeconds);
            SetShown(visible);
        }
        catch (Exception ex)
        {
            AppLog.Error("Dynamic Island: update failed", ex);
        }
    }

    private void SetShown(bool visible)
    {
        if (visible == _shown) return;
        _shown = visible;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        // Hidden means really hidden (no invisible click target left on the screen).
        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, 0x0001 | 0x0002 | SwpNoActivate | (visible ? SwpShowWindow : SwpHideWindow));
    }

    private double Scale()
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        return dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
    }

    private void Reposition()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || ActualWidth <= 0) return;
        double s = Scale();
        double w = ActualWidth * s, h = ActualHeight * s;
        (double x, double y) = IslandVisibility.Place(_monitorPx, _settings.PositionX, _settings.PositionY, w, h);
        SetWindowPos(hwnd, HwndTopmost, (int)x, (int)y, (int)Math.Ceiling(w), (int)Math.Ceiling(h), SwpNoActivate | (_shown ? SwpShowWindow : 0));
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Touch();
        if (!GetCursorPos(out _dragStart)) return;
        _dragging = true;
        _moved = false;
        _startFx = _settings.PositionX;
        _startFy = _settings.PositionY;
        _view.CaptureMouse();
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || !GetCursorPos(out POINT now)) return;
        int dx = now.X - _dragStart.X, dy = now.Y - _dragStart.Y;
        if (!_moved && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
        _moved = true;
        _settings.PositionX = Math.Clamp(_startFx + dx / _monitorPx.Width, 0, 1);
        _settings.PositionY = Math.Clamp(_startFy + dy / _monitorPx.Height, 0, 1);
        Reposition();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _view.ReleaseMouseCapture();
        if (_moved) IslandStore.Save(_settings);
        else _view.Expanded = !_view.Expanded; // a plain click on the background toggles compact / expanded
        Touch();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT p);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}

/// <summary>Creates the Island for a screen saver run: on the main monitor, only when the user switched it on. Failures are logged; the saver carries on.</summary>
internal static class IslandHost
{
    public static IslandWindow? Show(IReadOnlyList<MonitorInfo> monitors)
    {
        try
        {
            IslandSettings settings = IslandStore.Load();
            if (!settings.Enabled || monitors.Count == 0) return null;
            if (WidgetStore.Load().CleanMode) return null; // Clean Mode means nothing on top of the video
            MonitorInfo monitor = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
            var window = new IslandWindow(monitor.Bounds, settings, MediaSessionService.Shared);
            window.Show();
            AppLog.Info($"Dynamic Island: shown on {monitor.Describe()} (preset '{settings.Preset}').");
            return window;
        }
        catch (Exception ex)
        {
            AppLog.Error("Dynamic Island: could not start", ex);
            return null;
        }
    }
}
