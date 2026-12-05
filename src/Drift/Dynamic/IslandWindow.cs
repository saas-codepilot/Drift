using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Drift.Widgets;
using static Drift.NativeWindowPos;

namespace Drift.Dynamic;

/// <summary>The keyboard shortcut's say over visibility: none, "keep it shown" or "keep it hidden" until the shortcut is pressed again.</summary>
internal enum IslandForce { None, Shown, Hidden }

/// <summary>When the Island is shown, given what the user did and what is playing. Pure, so it is tested without a window.</summary>
internal static class IslandVisibility
{
    /// <param name="hiddenByUser">The user pressed Hide; it comes back on a new track or when the mouse moves.</param>
    /// <param name="suppressed">Desktop Mode only: the screensaver or a full-screen app is in front.</param>
    /// <param name="idleSeconds">Seconds since the last interaction, track change or mouse movement.</param>
    /// <param name="forced">The keyboard shortcut: Hidden always hides; Shown shows even with nothing playing or after auto-hide (but not behind a running screensaver).</param>
    public static bool Visible(IslandSettings s, bool hasMedia, bool hiddenByUser, double idleSeconds, bool suppressed = false, bool grace = false, IslandForce forced = IslandForce.None)
    {
        if (forced == IslandForce.Hidden || suppressed) return false;
        if (forced == IslandForce.Shown) return true;
        if (hiddenByUser) return false;
        if (grace) return true; // just switched on: show it for a moment even with nothing playing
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

    private readonly Rect _monitorPx;
    private readonly bool _desktop;
    private Rect _lastRectPx;
    private DateTime _nextSystemCheckUtc;
    private bool _suppressed;
    private DateTime _graceUntilUtc, _nextRaiseUtc;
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
    private IslandForce _forced;
    private readonly TrackPopup _popup = new();

    /// <summary>Focus Mode (the shared one in the app; the tests give their own).</summary>
    internal FocusMode Focus { get; set; } = FocusMode.Shared;

    /// <summary>The clocks the update reads (the tests move them instead of waiting).</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    internal Func<DateTime> LocalClock { get; set; } = () => DateTime.Now;

    /// <summary>Tests say whether the mouse is over the Island instead of reading the real cursor.</summary>
    internal bool? HoverForTest { get; set; }

    public IslandWindow(Rect monitorBoundsInPixels, IslandSettings settings, MediaSessionService service, bool desktopMode = false)
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        _desktop = desktopMode;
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

        // The saver window keeps a little transparent room for the outer shadow. On the desktop the window is exactly the Island's size and has no
        // outer shadow, so no part of it outside the visible shape can catch a click that was meant for the desktop.
        _view = new IslandView(settings, SendAsync, Choose) { Margin = desktopMode ? new Thickness(0) : new Thickness(16), AllowOuterShadow = !desktopMode, SendVolume = SendVolume };
        _view.Restyle();
        _view.Expanded = settings.StartExpanded;
        _view.Interacted += Touch;
        _view.EffectsOff = () => EffectsPolicy.EffectsOff(_settings, Focus, LocalClock());
        _view.HideRequested += HideByUser;
        _view.LyricsSource = s => LyricsService.Shared.Request(s, _settings.ShowLyrics, DateTime.UtcNow);
        _view.FavouriteState = s => Favourites.FavouriteService.Shared.IsFavourite(s);
        _view.FavouriteToggle = s => Favourites.FavouriteService.Shared.Toggle(s, LyricsTextFor(s));
        _view.FavouriteNote = s => Favourites.FavouriteService.Shared.StatusFor(s);
        _view.AdSource = utc => _settings.AdHelper ? AdMonitor.Shared.Current(utc) : null;
        _view.AdSkip = () => AdMonitor.Shared.RequestSkip();
        IslandEdgeSwitch.Attach(_view, Audio.AudioStudio.Shared, Audio.VisualizerModes.Shared);
        AdBridge.Apply(_settings);
        _view.LyricsRetry = s => LyricsService.Shared.Retry(s);
        _view.LyricsImport = s => LyricsImportDialog.Pick(s);
        _view.LyricsChoose = (s, pick) => LyricsService.Shared.Choose(s, pick);
        _view.SettingsEdited += () => IslandStore.Save(_settings);
        _view.ExpandedChanged += _ => Dispatcher.BeginInvoke(new Action(Reposition));
        Content = _view;

        // Dragging by the background; buttons and the seek bar handle their own clicks, so this only sees the rest.
        _view.MouseLeftButtonDown += OnDown;
        _view.MouseMove += OnDragMove;
        _view.MouseLeftButtonUp += OnUp;
        _view.PreviewMouseWheel += OnWheel; // preview: the lyrics panel scrolls with the plain wheel, but Ctrl + wheel always resizes
        _view.PreviewMouseLeftButtonDown += OnGripDown;
        _view.PreviewMouseMove += OnGripMove;
        _view.PreviewMouseLeftButtonUp += OnGripUp;

        // A key can only arrive here if the window was activated anyway: it ends the saver like on any other window.
        // On the desktop there is no keyboard handling at all.
        if (!desktopMode)
        {
            PreviewKeyDown += (_, e) =>
            {
                if (InputRules.KeyEndsSaver(e.Key == Key.System ? e.SystemKey : e.Key)) ScreenSaverWindow.RequestExit();
            };
        }

        SizeChanged += (_, _) => Reposition();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(Reposition));
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            Reposition();
            _timer.Start();
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            IslandStore.Save(_settings);
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _saveTimer.Stop();
        };
    }

    public IslandView View => _view;

    /// <summary>Keeps the Island visible for a few seconds regardless of media or auto-hide, so switching Desktop Mode on shows something right away.</summary>
    public void ShowFor(TimeSpan time)
    {
        _graceUntilUtc = DateTime.UtcNow + time;
        _hiddenByUser = false;
        Touch();
    }

    /// <summary>True while the Island is on screen.</summary>
    public bool IsShown => _shown;

    /// <summary>
    /// The Island's X button: hides it until the next track (or the shortcut). It also drops a "shown by the shortcut" state, which would otherwise keep
    /// the Island on screen and make the button look dead.
    /// </summary>
    internal void HideByUser()
    {
        _hiddenByUser = true;
        _forced = IslandForce.None;
    }

    /// <summary>Runs one visibility update now (tests; the timer does this every moment).</summary>
    internal void TickForTest() => Tick();

    /// <summary>The keyboard shortcut: shows the Island if it is hidden, hides it if it is shown, and keeps it that way until pressed again.</summary>
    public void ToggleForced()
    {
        _forced = _shown ? IslandForce.Hidden : IslandForce.Shown;
        if (_forced == IslandForce.Shown) _hiddenByUser = false;
        Touch();
        Tick();
    }

    /// <summary>Starts out shown by the shortcut (used when the shortcut creates a temporary desktop Island).</summary>
    public void ForceShown()
    {
        _forced = IslandForce.Shown;
        _hiddenByUser = false;
        Touch();
    }

    // The desktop and the screensaver keep separate positions.
    private double FX { get => _desktop ? _settings.DesktopX : _settings.PositionX; set { if (_desktop) _settings.DesktopX = value; else _settings.PositionX = value; } }
    private double FY { get => _desktop ? _settings.DesktopY : _settings.PositionY; set { if (_desktop) _settings.DesktopY = value; else _settings.PositionY = value; } }

    /// <summary>True when the window is in Desktop Mode.</summary>
    public bool IsDesktop => _desktop;

    /// <summary>Re-applies look and position after the settings changed (used by the live preview and the controller).</summary>
    public void Refresh()
    {
        _view.Restyle();
        Dispatcher.BeginInvoke(new Action(Reposition));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, style | WsExToolWindow | WsExNoActivate); // deliberately NOT WS_EX_TRANSPARENT: it takes clicks
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        Reposition();
    }

    /// <summary>A click on the Island must never activate it (that would take the keyboard focus from the app being used).</summary>
    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmMouseActivate = 0x0021, MaNoActivate = 3;
        if (msg != WmMouseActivate) return IntPtr.Zero;
        handled = true;
        return new IntPtr(MaNoActivate);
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

    private Task SendVolume(double level)
    {
        Touch();
        MediaSessionInfo? s = Selected(_service.Poll(DateTime.UtcNow));
        return _service.SendAsync(s, MediaCommand.Volume, default, level);
    }

    // ---- resizing: everything inside scales with the Island (it is one scale transform on the whole view) ----

    private bool _resizing;
    private POINT _resizeStart;
    private double _resizeStartScale, _resizeStartWidthPx, _resizeStartWidthUnits, _resizeStartLyricsHeight;
    private bool _resizeUniform;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private bool OverGrip(MouseEventArgs e) => _view.ResizeGrip is { } g && g.IsMouseOver;

    private void OnGripDown(object sender, MouseButtonEventArgs e)
    {
        if (!OverGrip(e) || !GetCursorPos(out _resizeStart)) return;
        e.Handled = true;
        _resizing = true;
        _resizeStartScale = _settings.Scale;
        _resizeStartWidthPx = Math.Max(1, ActualWidth * Scale());
        _resizeStartWidthUnits = IslandSizes.ExpandedWidth(_settings, IslandPresets.Find(_settings.Preset));
        _resizeStartLyricsHeight = _settings.LyricsHeight;
        _resizeUniform = (Keyboard.Modifiers & ModifierKeys.Shift) != 0; // Shift scales everything together; otherwise width and height change on their own
        Touch();
        _view.CaptureMouse();
    }

    private void OnGripMove(object sender, MouseEventArgs e)
    {
        if (!_resizing || !GetCursorPos(out POINT now)) return;
        // The Island stays centred on its anchor, so its right edge moves half as far as it grows: twice the drag keeps the grip under the pointer.
        if (_resizeUniform)
        {
            double width = _resizeStartWidthPx + 2.0 * (now.X - _resizeStart.X);
            SetScale(IslandResize.ScaleFor(_resizeStartScale, _resizeStartWidthPx, width));
            return;
        }

        double unit = Math.Max(0.1, Scale() * _settings.Scale); // screen pixels per Island unit
        (double w, double h) = IslandResize.Sizes(_resizeStartWidthUnits, _resizeStartLyricsHeight, (now.X - _resizeStart.X) / unit, (now.Y - _resizeStart.Y) / unit);
        Touch();
        _settings.ExpandedWidth = w;
        if (_view.Lyrics is not null) _settings.LyricsHeight = h; // the height is the lyrics area; without lyrics there is nothing taller to grow
        _view.ApplySizes();
        Dispatcher.BeginInvoke(new Action(Reposition));
    }

    private void OnGripUp(object sender, MouseButtonEventArgs e)
    {
        if (!_resizing) return;
        e.Handled = true;
        _resizing = false;
        _view.ReleaseMouseCapture();
        IslandStore.Save(_settings);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        e.Handled = true;
        SetScale(IslandResize.Wheel(_settings.Scale, e.Delta));
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SetScale(double scale)
    {
        Touch();
        _settings.Scale = Math.Clamp(scale, IslandSettings.MinScale, IslandSettings.MaxScale);
        _view.ApplyScale();
        Dispatcher.BeginInvoke(new Action(Reposition)); // SizeChanged also repositions, once WPF has laid it out again
    }

    private void Choose(string id)
    {
        _settings.PreferredSourceId = id;
        Touch();
        IslandStore.Save(_settings);
    }

    private MediaSessionInfo? Selected(IReadOnlyList<MediaSessionInfo> sessions) => SourceChooser.Pick(sessions, _settings.PreferredSourceId);

    /// <summary>The lyrics already found for the playing song (empty when none): they help sort a favourite by mood.</summary>
    private string LyricsTextFor(MediaSessionInfo s)
    {
        if (!_settings.ShowLyrics) return "";
        LyricsState state = LyricsService.Shared.Request(s, true, DateTime.UtcNow);
        if (state.Status != LyricsStatus.Found || state.Key != LyricsService.KeyFor(s)) return "";
        return state.Plain.Length > 0 ? state.Plain : string.Join("\n", state.Synced.Select(l => l.Text));
    }

    private void Touch() => _lastActivityUtc = Clock();

    private void Tick()
    {
        try
        {
            DateTime now = Clock();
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

            // Mouse movement only wakes the Island; it never ends the saver. On the desktop only the cursor over the Island's own spot wakes it.
            bool over = false;
            if (GetCursorPos(out POINT p))
            {
                over = _lastRectPx.Contains(p.X, p.Y);
                bool moved = p.X != _lastCursor.X || p.Y != _lastCursor.Y;
                if (over || (moved && _lastCursor.X != int.MinValue && !_shown && !_hiddenByUser && !_desktop)) Touch();
                _lastCursor = p;
            }

            if (_desktop && now >= _nextSystemCheckUtc)
            {
                _nextSystemCheckUtc = now.AddSeconds(2);
                // A screensaver always wins; a full-screen app only does when the user has not just asked for the Island with the shortcut.
                _suppressed = DesktopContext.ScreensaverRunning() || (_settings.DesktopHideInFullscreen && _forced != IslandForce.Shown && DesktopContext.FullScreenAppInFront());
            }

            if (HoverForTest is { } hover) over = hover;

            // A new song opens the Island for a few seconds (artwork, title, artist), then it goes back to compact. Quiet Hours and Focus Mode keep it quiet.
            bool popupAllowed = EffectsPolicy.PopupsAllowed(_settings, Focus, LocalClock());
            if (!_settings.TrackPopupEnabled) _popup.Cancel();
            PopupStep step = _popup.Next(key, selected?.Status == Drift.Widgets.MediaStatus.Playing, popupAllowed, _view.Expanded, over, now, _settings.TrackPopupSeconds);
            if (step == PopupStep.Expand) _view.Expanded = true;
            else if (step == PopupStep.Collapse) _view.Expanded = false;

            _view.Update(sessions, selected, now, sample: false, _service.CurrentNote(now));
            bool visible = IslandVisibility.Visible(_settings, selected is not null, _hiddenByUser, (now - _lastActivityUtc).TotalSeconds, _suppressed, now < _graceUntilUtc, _forced);
            if (Focus.HidesIsland && _forced != IslandForce.Shown) visible = false; // Focus Mode: no Island, unless the user just asked for it with the shortcut
            if (visible && now >= _nextRaiseUtc)
            {
                _nextRaiseUtc = now.AddSeconds(2); // other topmost windows (the saver window, other apps) can slip above it
                // Only when one really covers it: raising it every two seconds regardless reorders the always-on-top windows of other apps all day.
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero && IslandZOrder.IsCovered(hwnd, _lastRectPx)) RaiseToTop();
            }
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
        (double x, double y) = IslandVisibility.Place(_monitorPx, FX, FY, w, h);
        SetWindowPos(hwnd, HwndTopmost, (int)x, (int)y, (int)Math.Ceiling(w), (int)Math.Ceiling(h), SwpNoActivate | (_shown ? SwpShowWindow : 0));

        // Windows may have given the window a slightly different size (mixed DPI): centre again on the size it really has.
        if (GetWindowRect(hwnd, out RECT real))
        {
            double rw = real.Right - real.Left, rh = real.Bottom - real.Top;
            if (rw > 0 && rh > 0 && (Math.Abs(rw - w) > 1 || Math.Abs(rh - h) > 1))
            {
                (x, y) = IslandVisibility.Place(_monitorPx, FX, FY, rw, rh);
                w = rw;
                h = rh;
                SetWindowPos(hwnd, HwndTopmost, (int)x, (int)y, 0, 0, SwpNoActivate | 0x0001 | (_shown ? SwpShowWindow : 0));
            }
        }

        _lastRectPx = new Rect(x, y, Math.Ceiling(w), Math.Ceiling(h));
    }

    /// <summary>True when the press landed on something clickable (a button, or a hand-cursor chip): it must never start a drag or toggle the Island.</summary>
    internal bool IsInteractive(DependencyObject? d)
    {
        while (d is not null && !ReferenceEquals(d, _view))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase) return true;
            if (d is FrameworkElement f && ReferenceEquals(f.Cursor, Cursors.Hand)) return true;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }

        return false;
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Touch();
        if (IsInteractive(e.OriginalSource as DependencyObject)) return;
        if (!GetCursorPos(out _dragStart)) return;
        _dragging = true;
        _moved = false;
        _startFx = FX;
        _startFy = FY;
        _view.CaptureMouse();
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || !GetCursorPos(out POINT now)) return;
        int dx = now.X - _dragStart.X, dy = now.Y - _dragStart.Y;
        if (!_moved && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
        _moved = true;
        FX = Math.Clamp(_startFx + dx / _monitorPx.Width, 0, 1);
        FY = Math.Clamp(_startFy + dy / _monitorPx.Height, 0, 1);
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

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT p);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

}

/// <summary>Whether another always-on-top window lies over the Island, so it has to be raised again.</summary>
internal static class IslandZOrder
{
    internal readonly record struct Above(Rect Bounds, bool Visible, bool Topmost, bool Cloaked);

    /// <summary>True when one of the windows above the Island (nearest first) is a visible, always-on-top window that overlaps it.</summary>
    public static bool CoveredBy(IEnumerable<Above> above, Rect island)
    {
        if (island.IsEmpty || island.Width < 1 || island.Height < 1) return false;
        foreach (Above w in above)
        {
            if (!w.Visible || !w.Topmost || w.Cloaked) continue;
            Rect overlap = Rect.Intersect(w.Bounds, island);
            if (!overlap.IsEmpty && overlap.Width > 0 && overlap.Height > 0) return true;
        }

        return false;
    }

    /// <summary>Looks at the real windows above <paramref name="hwnd"/> in Windows' order.</summary>
    public static bool IsCovered(IntPtr hwnd, Rect islandPx)
    {
        try
        {
            return CoveredBy(WindowsAbove(hwnd), islandPx);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return true; // cannot tell: behave as before
        }
    }

    private static IEnumerable<Above> WindowsAbove(IntPtr hwnd)
    {
        const uint GwHwndPrev = 3;
        const int WsExTopmost = 0x8, DwmwaCloaked = 14;
        IntPtr w = hwnd;
        for (int i = 0; i < 500; i++) // only windows above it; topmost ones come first, so this ends quickly in practice
        {
            w = GetWindow(w, GwHwndPrev);
            if (w == IntPtr.Zero) yield break;
            bool visible = IsWindowVisible(w);
            bool topmost = (GetWindowLong(w, -20) & WsExTopmost) != 0;
            if (!topmost) yield break; // below the always-on-top band: nothing further up can cover a topmost Island
            bool cloaked = DwmGetWindowAttribute(w, DwmwaCloaked, out int c, sizeof(int)) == 0 && c != 0;
            Rect bounds = GetWindowRect(w, out RECT r) ? new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : Rect.Empty;
            yield return new Above(bounds, visible, topmost, cloaked);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}

/// <summary>Creates the Island for a screen saver run: on the main monitor, only when the user switched it on. Failures are logged; the saver carries on.</summary>
internal static class IslandHost
{
    /// <summary>Screensaver Mode is its own switch. It does not depend on the widgets' Clean Mode (which is on by default and hides widgets only).</summary>
    public static bool ShouldShow(IslandSettings settings) => settings.Enabled;

    public static IslandWindow? Show(IReadOnlyList<MonitorInfo> monitors)
    {
        try
        {
            IslandSettings settings = IslandStore.Load();
            if (!ShouldShow(settings) || monitors.Count == 0) return null;
            MonitorInfo monitor = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
            var window = new IslandWindow(monitor.Bounds, settings, MediaSessionService.Shared);
            window.Show();
            IslandShortcut.StartInSaver(settings, window);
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


/// <summary>Facts about the rest of the system that decide whether the desktop Island should step aside.</summary>
internal static class DesktopContext
{
    /// <summary>The screensaver runs as its own process and holds this named mutex (see App.RunSaver).</summary>
    public const string SaverMutexName = @"Local\Drift.Run";

    public static bool ScreensaverRunning()
    {
        try
        {
            if (!System.Threading.Mutex.TryOpenExisting(SaverMutexName, out System.Threading.Mutex? m)) return false;
            m.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Threading.WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when a full-screen app, game or presentation is in front. Windows' "busy" and "full-screen Direct3D" answers are only believed when the window
    /// in front really is another program's window covering its whole monitor: Drift's own overlays, the desktop itself and a "busy" answer with nothing
    /// full-screen behind it do not count (they made the edge visualizer hide and show again and again).
    /// </summary>
    public static bool FullScreenAppInFront() => InspectFront().IsFullScreen;

    /// <summary>What Windows says is in front, for the decision and for the log.</summary>
    internal readonly record struct FrontInfo(int State, bool IsFullScreen, string Description);

    internal static FrontInfo InspectFront()
    {
        try
        {
            if (SHQueryUserNotificationState(out int state) != 0) return new FrontInfo(0, false, "Windows gave no answer");
            if (state == 4) return new FrontInfo(state, true, "state 4: presentation mode");
            if (state is not (2 or 3)) return new FrontInfo(state, false, $"state {state}: nothing full-screen");

            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return new FrontInfo(state, false, $"state {state}, but no window is in front");
            GetWindowThreadProcessId(hwnd, out uint pid);
            string cls = ClassOf(hwnd);
            string who = $"state {state}: {ProcessNameOf(pid)} (class {cls}) {TitleOf(hwnd)}";
            if (pid == Environment.ProcessId) return new FrontInfo(state, false, who + " - this is Drift itself, ignored");
            if (IsShellClass(cls)) return new FrontInfo(state, false, who + " - the desktop, ignored");
            if (!GetWindowRect(hwnd, out RectPx w)) return new FrontInfo(state, false, who + " - its size is unknown, ignored");
            IntPtr mon = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
            var info = new MonitorInfoPx { Size = Marshal.SizeOf<MonitorInfoPx>() };
            if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref info)) return new FrontInfo(state, false, who + " - its monitor is unknown, ignored");
            bool full = CoversMonitor(new Rect(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top), new Rect(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top));
            return new FrontInfo(state, full, who + (full ? " - covers its monitor" : " - does not cover its monitor, ignored"));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            return new FrontInfo(0, false, "the check failed: " + ex.Message);
        }
    }

    /// <summary>True when a window fills its monitor (a pixel of slack for rounding).</summary>
    internal static bool CoversMonitor(Rect window, Rect monitor) =>
        window.Left <= monitor.Left + 1 && window.Top <= monitor.Top + 1 && window.Right >= monitor.Right - 1 && window.Bottom >= monitor.Bottom - 1;

    /// <summary>The desktop and its wallpaper host are full-screen windows but not an app.</summary>
    internal static bool IsShellClass(string cls) => cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    /// <summary>A one-line description of what is in front, for the log.</summary>
    public static string DescribeFront() => InspectFront().Description;

    private static string ClassOf(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(128);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "?";
    }

    private static string TitleOf(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(80);
        string t = GetWindowText(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
        return t.Length == 0 ? "" : "\"" + t + "\"";
    }

    private static string ProcessNameOf(uint pid)
    {
        try
        {
            using System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "pid " + pid;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectPx
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfoPx
    {
        public int Size;
        public RectPx Monitor, Work;
        public uint Flags;
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RectPx rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoPx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int max);
}

/// <summary>
/// Starts and stops the Desktop Mode Island. It lives in the tray process and uses its own window, so closing or hiding it never touches playback.
/// The settings object is shared with the Dynamic Studio, so edits there show up live.
/// </summary>
internal sealed class DesktopIslandController
{
    private IslandSettings? _settings;
    private IslandWindow? _window;
    private bool _subscribed;
    private bool _transient; // started by the shortcut while Desktop Mode is off: it goes away when hidden again, and the saved setting is untouched

    public static DesktopIslandController Shared { get; } = new();

    private readonly Func<Rect> _workArea;
    private Rect _area;

    /// <param name="workArea">The work area in pixels (without the taskbar) of the monitor the Island is set to; tests pass a stand-in.</param>
    internal DesktopIslandController(Func<Rect>? workArea = null) => _workArea = workArea ?? (() => IslandMonitorChoice.WorkAreaFor(Settings.DesktopMonitor));

    public IslandSettings Settings => _settings ??= IslandStore.Load();

    public bool IsRunning => _window is not null;

    internal IslandWindow? Window => _window;

    /// <summary>The area the running Island was placed in (pixels).</summary>
    internal Rect Area => _area;

    /// <summary>Raised when the Island is started or stopped, so the tray item and the Studio switch can follow.</summary>
    public event Action? Changed;

    /// <summary>Makes the running state match <see cref="IslandSettings.DesktopEnabled"/>.</summary>
    public void Apply(bool userAction = false)
    {
        try
        {
            if (Settings.DesktopEnabled && _window is null)
            {
                Start(userAction);
            }
            else if (!Settings.DesktopEnabled && _window is not null && !_transient)
            {
                Stop();
            }
            else
            {
                if (Settings.DesktopEnabled) _transient = false; // Desktop Mode was switched on meanwhile: the window is now the real one
                _window?.Refresh();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Desktop Island: could not apply the settings", ex);
        }

        Changed?.Invoke();
    }

    /// <summary>The global shortcut in the tray: shows the Island, or hides it again. With Desktop Mode off this uses a temporary window and changes no setting.</summary>
    public void ToggleFromHotkey()
    {
        try
        {
            if (_window is null)
            {
                _transient = true;
                Start();
                _window?.ForceShown();
            }
            else
            {
                _window.ToggleForced();
                if (_transient && !_window.IsShown)
                {
                    _transient = false;
                    Stop();
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Desktop Island: the shortcut could not toggle it", ex);
        }

        Changed?.Invoke();
    }

    /// <summary>Switches Desktop Mode on or off and remembers the choice.</summary>
    public void SetEnabled(bool on)
    {
        Settings.DesktopEnabled = on;
        IslandStore.Save(Settings);
        Apply(userAction: true);
    }

    private void Start(bool userAction = false)
    {
        Rect area = _workArea();
        _area = area;
        _window = new IslandWindow(area, Settings, MediaSessionService.Shared, desktopMode: true);
        _window.Show();
        if (userAction) _window.ShowFor(TimeSpan.FromSeconds(8));
        if (!_subscribed)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            _subscribed = true;
        }

        AppLog.Info($"Desktop Island: started on {(string.IsNullOrWhiteSpace(Settings.DesktopMonitor) ? "the main monitor" : "monitor " + Settings.DesktopMonitor)} ({area.Width:0}x{area.Height:0} at {area.X:0},{area.Y:0}).");
    }

    /// <summary>Stops the window only. Media keeps playing; nothing is sent to any app.</summary>
    public void Stop()
    {
        IslandWindow? w = _window;
        _window = null;
        if (_subscribed)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            _subscribed = false;
        }

        try
        {
            w?.Close();
        }
        catch (Exception ex)
        {
            AppLog.Error("Desktop Island: error while closing", ex);
        }

        if (w is not null) AppLog.Info("Desktop Island: stopped.");
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        // Monitors changed: rebuild the window on the new work area.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_window is null) return;
            Stop();
            Apply();
        }));
    }

    // Moving, resizing or auto-hiding the taskbar changes the work area without a display change; Windows reports it as a desktop preference change.
    private void OnPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category != Microsoft.Win32.UserPreferenceCategory.Desktop) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => WorkAreaMaybeChanged()));
    }

    /// <summary>Puts the Island on the new work area when it changed (the taskbar moved); otherwise leaves it alone. Returns true when it was moved.</summary>
    internal bool WorkAreaMaybeChanged()
    {
        if (_window is null) return false;
        Rect now;
        try
        {
            now = _workArea();
        }
        catch (Exception ex)
        {
            AppLog.Error("Desktop Island: could not read the work area", ex);
            return false;
        }

        if (now == _area) return false;
        AppLog.Info($"Desktop Island: the work area changed to {now.Width:0}x{now.Height:0} at {now.X:0},{now.Y:0}; moving the Island.");
        bool transient = _transient;
        Stop();
        _transient = transient;
        if (transient) ToggleFromHotkey();
        else Apply();
        return true;
    }

}

/// <summary>Which monitor the desktop Island floats on: the one the user chose, or the main one when none was chosen or it is not attached any more.</summary>
internal static class IslandMonitorChoice
{
    /// <summary>The chosen monitor, else the main one, else the first. Null only when there are no monitors.</summary>
    public static MonitorInfo? Pick(IReadOnlyList<MonitorInfo> monitors, string? key)
    {
        if (monitors.Count == 0) return null;
        string wanted = (key ?? "").Trim();
        if (wanted.Length > 0)
        {
            MonitorInfo? chosen = monitors.FirstOrDefault(m => string.Equals(m.Key, wanted, StringComparison.OrdinalIgnoreCase));
            if (chosen is not null) return chosen;
        }

        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    /// <summary>The work area (without the taskbar) in pixels of the chosen monitor, falling back to the main one.</summary>
    public static Rect WorkAreaFor(string? key)
    {
        MonitorInfo? m = Pick(MonitorHelper.GetMonitors(), key);
        System.Windows.Forms.Screen? screen = m is null ? null : System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => string.Equals(s.DeviceName, m.DeviceName, StringComparison.OrdinalIgnoreCase));
        screen ??= System.Windows.Forms.Screen.PrimaryScreen;
        System.Drawing.Rectangle r = screen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1280, 720);
        return new Rect(r.X, r.Y, r.Width, r.Height);
    }
}

/// <summary>Resize arithmetic for the Island: one uniform scale, so every part grows and shrinks together.</summary>
internal static class IslandResize
{
    /// <summary>New width and lyrics height after the grip moved by (<paramref name="dxUnits"/>, <paramref name="dyUnits"/>) Island units. Width grows twice as fast as the pointer (the Island is centred); height follows it.</summary>
    public static (double Width, double Height) Sizes(double startWidth, double startHeight, double dxUnits, double dyUnits) =>
        (Math.Clamp(startWidth + 2 * dxUnits, IslandSizes.MinExpandedWidth, IslandSizes.MaxExpandedWidth),
         Math.Clamp(startHeight + dyUnits, IslandSizes.MinLyricsHeight, IslandSizes.MaxLyricsHeight));

    /// <summary>The scale that makes a window that was <paramref name="startWidthPx"/> wide at <paramref name="startScale"/> come out <paramref name="newWidthPx"/> wide.</summary>
    public static double ScaleFor(double startScale, double startWidthPx, double newWidthPx) =>
        startWidthPx <= 0 ? startScale : Math.Clamp(startScale * newWidthPx / startWidthPx, IslandSettings.MinScale, IslandSettings.MaxScale);

    /// <summary>One mouse-wheel notch (120) is a 6% change.</summary>
    public static double Wheel(double scale, int delta) =>
        Math.Clamp(scale * Math.Pow(1.06, delta / 120.0), IslandSettings.MinScale, IslandSettings.MaxScale);
}
