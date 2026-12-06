using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static Drift.NativeWindowPos;

namespace Drift.Audio;

/// <summary>Hooks the visual effects share with Focus Mode.</summary>
internal static class ModeEffects
{
    /// <summary>What the edge and floating windows' opacity is multiplied by (1 normally; Focus Mode's ambient strength while it is on). The app sets it at start-up.</summary>
    public static Func<double> AmbientScale { get; set; } = () => 1.0;
}

/// <summary>A window the visualizer modes put on the desktop. The manager only talks to this, so it can be tested without real windows.</summary>
internal interface IModeSurface : IDisposable
{
    /// <summary>Moves and sizes the window in physical pixels (virtual-desktop coordinates).</summary>
    void Place(Rect pixels);

    void Show();

    /// <summary>Reads the opacity (and similar options) from the saved settings again.</summary>
    void Refresh();

    /// <summary>Hides the window without closing it while a full-screen app, a game or Drift's screen saver is in front, and shows it again after.</summary>
    void StepAside(bool aside)
    {
    }
}

/// <summary>
/// Keeps the floating mini visualizer and the edge visualizer in step with the saved settings: opens and closes their windows, keeps them on a monitor that
/// exists (a monitor can be unplugged and a resolution changed at any time), and remembers where the floating window was left. Both modes draw the numbers of
/// the one shared loopback analysis, so they cost nothing extra when they are off and add no second audio listener of their own.
/// </summary>
internal sealed class VisualizerModes : IDisposable
{
    private static readonly Lazy<VisualizerModes> SharedLazy = new(() => new VisualizerModes(AudioStudio.Shared, () => MonitorHelper.GetMonitors(), CreateFloating, CreateEdge,
        effectsOff: () => Dynamic.EffectsPolicy.EffectsOff(Dynamic.DesktopIslandController.Shared.Settings, Dynamic.FocusMode.Shared, DateTime.Now)));

    private readonly AudioStudio _studio;
    private readonly Func<IReadOnlyList<Widgets.MonitorInfo>> _monitors;
    private readonly Func<Action<Rect>, Action, IModeSurface> _floatingFactory;
    private readonly Func<IModeSurface> _edgeFactory;
    private readonly List<IModeSurface> _edges = new();
    private IReadOnlyList<Rect> _edgeAreas = Array.Empty<Rect>();
    private IModeSurface? _floating;
    private Rect _floatingRect;
    private DispatcherTimer? _settle, _frontCheck;
    private bool _started;
    private readonly Func<bool> _fullScreenInFront, _screenSaverRunning, _effectsOff;
    private bool _floatingAside;
    private readonly Func<string> _describeFront;

    /// <param name="somethingInFront">True while a full-screen app, game, video or presentation is in front. The edge visualizer steps aside for it unless the user turned that off.</param>
    /// <param name="screenSaverRunning">True while Drift's screen saver is running; the edge visualizer always steps aside for it.</param>
    public VisualizerModes(AudioStudio studio, Func<IReadOnlyList<Widgets.MonitorInfo>> monitors, Func<Action<Rect>, Action, IModeSurface> floating, Func<IModeSurface> edge,
        Func<bool>? somethingInFront = null, Func<bool>? screenSaverRunning = null, Func<bool>? effectsOff = null)
    {
        _effectsOff = effectsOff ?? (() => false);
        _studio = studio;
        _monitors = monitors;
        _floatingFactory = floating;
        _edgeFactory = edge;
        _fullScreenInFront = somethingInFront ?? Dynamic.DesktopContext.FullScreenAppInFront;
        _describeFront = somethingInFront is null ? Dynamic.DesktopContext.DescribeFront : () => "(a test stand-in)";
        // A test that supplies its own full-screen check does not touch the real screen saver check unless it supplies that too.
        _screenSaverRunning = screenSaverRunning ?? (somethingInFront is null ? Dynamic.DesktopContext.ScreensaverRunning : () => false);
    }

    private string Describe()
    {
        try
        {
            return _screenSaverRunning() ? "the Drift screen saver is running" : _describeFront();
        }
        catch (Exception ex)
        {
            return "(could not describe: " + ex.Message + ")";
        }
    }

    /// <summary>How many checks in a row must find nothing full-screen in front before the edge windows are shown again (2 checks, about 4 seconds).</summary>
    public const int ClearChecksToShow = 2;

    private int _clearChecks;
    private readonly Queue<DateTime> _recentChanges = new();
    private DateTime _flapLoggedUtc = DateTime.MinValue;

    /// <summary>Writes one line to the log when the edge windows hide and show over and over, so a flicker can be traced to its cause afterwards.</summary>
    private void NoteChange()
    {
        DateTime now = DateTime.UtcNow;
        _recentChanges.Enqueue(now);
        while (_recentChanges.Count > 0 && now - _recentChanges.Peek() > TimeSpan.FromSeconds(60)) _recentChanges.Dequeue();
        if (_recentChanges.Count >= 6 && now - _flapLoggedUtc > TimeSpan.FromSeconds(60))
        {
            _flapLoggedUtc = now;
            AppLog.Error($"Edge visualizer: hidden and shown {_recentChanges.Count} times in the last minute. Windows keeps reporting a full-screen app or presentation coming and going; this is what makes it blink.");
        }
    }

    /// <summary>How often the edge visualizer checks whether a full-screen app or the screen saver came to the front (the Island checks as often).</summary>
    public static readonly TimeSpan FrontCheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// True while the edge windows are hidden because a full-screen app, game or presentation, or Drift's screen saver is in front. A full-monitor
    /// see-through window on top of a full-screen game costs it frames and smoothness, and the picture would only cover the game or the saver.
    /// </summary>
    public bool EdgeSteppedAside { get; private set; }

    /// <summary>Looks whether something full-screen is in front and hides or shows the edge windows to match. Called every <see cref="FrontCheckInterval"/>; <paramref name="showAtOnce"/> skips the wait before showing again (the user just changed the setting).</summary>
    public void CheckFront(bool showAtOnce = false)
    {
        // Quiet Hours or Focus Mode: the extra visual effects (the edge glow and the floating visualizer) stay hidden.
        bool effectsOff;
        try
        {
            effectsOff = _effectsOff();
        }
        catch (Exception ex)
        {
            AppLog.Error("The visualizers could not check Quiet Hours", ex);
            effectsOff = false;
        }

        if (_floating is not null && effectsOff != _floatingAside)
        {
            _floatingAside = effectsOff;
            StepAside(_floating, effectsOff);
        }

        bool front;
        try
        {
            front = _edges.Count > 0 && (effectsOff || _screenSaverRunning() || (_studio.Settings.Edge.HideInFullscreen && _fullScreenInFront()));
        }
        catch (Exception ex)
        {
            AppLog.Error("The edge visualizer could not check for full-screen apps", ex);
            front = false;
        }

        // Hiding is immediate (a game must not lose frames), but showing again waits for ClearChecksToShow clear checks in a row. A full-screen report that
        // flips on and off (some players and browsers do while a song plays) then leaves the edge hidden, instead of blinking it on and off.
        bool aside = front;
        if (front)
        {
            _clearChecks = 0;
        }
        else if (EdgeSteppedAside && !showAtOnce)
        {
            _clearChecks++;
            aside = _clearChecks < ClearChecksToShow;
        }

        if (aside == EdgeSteppedAside) return;
        _clearChecks = 0;
        EdgeSteppedAside = aside;
        NoteChange();
        AppLog.Info(aside ? $"Edge visualizer: a full-screen app or the screen saver is in front; hiding until it is gone. Windows says: {Describe()}" : "Edge visualizer: shown again.");
        foreach (IModeSurface s in _edges) StepAside(s, aside);
    }

    /// <summary>Quiet Hours or Focus Mode changed what the visual effects may do: dims or restores their opacity and hides or shows them at once.</summary>
    public void EffectsChanged()
    {
        try
        {
            foreach (IModeSurface s in _edges) s.Refresh();
            _floating?.Refresh();
        }
        catch (Exception ex)
        {
            AppLog.Error("The visualizers could not be refreshed", ex);
        }

        CheckFront(showAtOnce: true);
    }

    private static void StepAside(IModeSurface s, bool aside)
    {
        try { s.StepAside(aside); } catch (Exception ex) { AppLog.Error("Hiding or showing an edge window failed", ex); }
    }

    public static VisualizerModes Shared => SharedLazy.Value;

    /// <summary>True once <see cref="Start"/> ran, i.e. in the process that owns the desktop overlays (the tray part of Drift).</summary>
    public bool Started => _started;

    public bool FloatingOpen => _floating is not null;
    public int EdgeWindows => _edges.Count;
    public string Problem { get; private set; } = "";

    /// <summary>The rectangle the floating window was last placed at.</summary>
    public Rect FloatingRect => _floatingRect;

    /// <summary>Raised when a mode was switched on or off (also when the user closes the floating window itself).</summary>
    public event Action? Changed;

    /// <summary>Starts watching for display changes and brings back whatever was left on. Called once when Drift's tray part starts.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _settle = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            Apply();
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _frontCheck = new DispatcherTimer(DispatcherPriority.Background) { Interval = FrontCheckInterval };
        _frontCheck.Tick += (_, _) => CheckFront();
        Apply();
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        // Windows reports a change several times while a monitor settles; one check after it goes quiet is enough.
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            _settle?.Stop();
            _settle?.Start();
        }));
    }

    /// <summary>Makes the open windows match the settings and the monitors that exist right now. Safe to call at any time and as often as needed.</summary>
    public void Apply()
    {
        IReadOnlyList<Widgets.MonitorInfo> monitors;
        try
        {
            monitors = _monitors();
        }
        catch (Exception ex)
        {
            AppLog.Error("The visualizer modes could not read the monitors", ex);
            Problem = "Drift could not read the monitor layout: " + ex.Message;
            return;
        }

        List<Rect> rects = monitors.Select(m => m.Bounds).ToList();
        int primary = Math.Max(0, monitors.ToList().FindIndex(m => m.IsPrimary));
        Problem = "";
        ApplyFloating(rects, primary);
        ApplyEdge(rects, primary);
    }

    private void ApplyFloating(List<Rect> monitors, int primary)
    {
        FloatingModeSettings f = _studio.Settings.Floating;
        if (!f.Enabled)
        {
            CloseFloating();
            return;
        }

        Rect wanted = f.HasPosition ? new Rect(f.Left, f.Top, f.Width, f.Height) : VisualizerLayout.DefaultFloating(monitors, primary, f.Width, f.Height);
        Rect fit = VisualizerLayout.Fit(wanted, monitors);
        try
        {
            if (_floating is null)
            {
                _floating = _floatingFactory(OnFloatingMoved, OnFloatingClosed);
                _floatingRect = fit;
                _floating.Place(fit);
                _floating.Show();
                _floatingAside = false;
                _frontCheck?.Start(); // Quiet Hours are looked at while the floating window is open too
                CheckFront(showAtOnce: true);
            }
            else
            {
                _floating.Refresh();
                if (fit != _floatingRect)
                {
                    _floatingRect = fit;
                    _floating.Place(fit);
                }
            }

            if (f.HasPosition && (f.Left != (int)fit.X || f.Top != (int)fit.Y || f.Width != (int)fit.Width || f.Height != (int)fit.Height)) Remember(fit);
        }
        catch (Exception ex)
        {
            AppLog.Error("The floating visualizer could not open", ex);
            Problem = "The floating visualizer could not open: " + ex.Message;
            CloseFloating();
        }
    }

    private void ApplyEdge(List<Rect> monitors, int primary)
    {
        EdgeModeSettings e = _studio.Settings.Edge;
        if (!e.Enabled)
        {
            CloseEdges();
            return;
        }

        IReadOnlyList<Rect> areas = VisualizerLayout.EdgeAreas(monitors, primary, e.AllMonitors);
        try
        {
            if (_edges.Count != areas.Count || !VisualizerLayout.SameAreas(areas, _edgeAreas))
            {
                CloseEdges();
                foreach (Rect area in areas)
                {
                    IModeSurface s = _edgeFactory();
                    _edges.Add(s);
                    s.Place(area);
                    s.Show();
                }

                _edgeAreas = areas;
                EdgeSteppedAside = false;
                CheckFront(); // a full-screen app may already be in front
                _frontCheck?.Start(); // checked only while edge windows exist
            }
            else
            {
                foreach (IModeSurface s in _edges) s.Refresh();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("The edge visualizer could not open", ex);
            Problem = "The edge visualizer could not open: " + ex.Message;
            CloseEdges();
        }
    }

    private void Remember(Rect r)
    {
        FloatingModeSettings f = _studio.Settings.Floating;
        f.Left = (int)r.X;
        f.Top = (int)r.Y;
        f.Width = (int)r.Width;
        f.Height = (int)r.Height;
        f.HasPosition = true;
        f.Normalize();
        _studio.SaveSoon();
    }

    private void OnFloatingMoved(Rect pixels)
    {
        _floatingRect = pixels; // the window is already there: remember it, do not move it again
        Remember(pixels);
    }

    private void OnFloatingClosed()
    {
        _floating = null; // the user closed it: it stays off until they switch it on again
        _studio.Settings.Floating.Enabled = false;
        _studio.SaveSoon();
        Changed?.Invoke();
    }

    public void SetFloating(bool on)
    {
        _studio.Settings.Floating.Enabled = on;
        _studio.SaveSoon();
        Apply();
        Changed?.Invoke();
    }

    public void SetEdge(bool on)
    {
        _studio.Settings.Edge.Enabled = on;
        _studio.SaveSoon();
        Apply();
        Changed?.Invoke();
    }

    private void CloseFloating()
    {
        IModeSurface? f = _floating;
        _floating = null;
        _floatingAside = false;
        if (_edges.Count == 0) _frontCheck?.Stop();
        TryDispose(f);
    }

    private void CloseEdges()
    {
        foreach (IModeSurface s in _edges) TryDispose(s);
        _edges.Clear();
        _edgeAreas = Array.Empty<Rect>();
        if (_floating is null) _frontCheck?.Stop();
        EdgeSteppedAside = false;
    }

    private static void TryDispose(IModeSurface? s)
    {
        try { s?.Dispose(); } catch (Exception ex) { AppLog.Error("Closing a visualizer window failed", ex); }
    }

    /// <summary>Closes the windows for good (Drift is exiting). The settings are left as they are, so the modes come back at the next start.</summary>
    public void Stop()
    {
        if (_started)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _settle?.Stop();
            _frontCheck?.Stop();
            _started = false;
        }

        CloseFloating();
        CloseEdges();
    }

    public void Dispose() => Stop();

    internal static IModeSurface CreateFloating(Action<Rect> moved, Action closed) => new FloatingVisualizerWindow(AudioStudio.Shared, moved, closed);

    internal static IModeSurface CreateEdge() => new EdgeVisualizerWindow(AudioStudio.Shared);
}

internal static class ModeWin32
{
    public const int GwlExStyle = -20;
    public const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;


    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RectInt rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [StructLayout(LayoutKind.Sequential)]
    private struct RectInt
    {
        public int Left, Top, Right, Bottom;
    }

    public static void Place(Window w, Rect pixels)
    {
        IntPtr h = new WindowInteropHelper(w).EnsureHandle();
        SetWindowPos(h, IntPtr.Zero, (int)pixels.X, (int)pixels.Y, (int)pixels.Width, (int)pixels.Height, SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>True when a window is not where it was asked to be (more than a pixel off in position or size), for example after Windows rescaled it for another monitor's DPI.</summary>
    public static bool NeedsReplace(Rect actual, Rect wanted, double tolerance = 1.0) =>
        Math.Abs(actual.X - wanted.X) > tolerance || Math.Abs(actual.Y - wanted.Y) > tolerance
        || Math.Abs(actual.Width - wanted.Width) > tolerance || Math.Abs(actual.Height - wanted.Height) > tolerance;

    public static bool TryGetRect(Window w, out Rect pixels)
    {
        pixels = default;
        IntPtr h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero || !GetWindowRect(h, out RectInt r)) return false;
        pixels = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return true;
    }

    public static void AddExStyle(Window w, int flags)
    {
        IntPtr h = new WindowInteropHelper(w).EnsureHandle();
        SetWindowLong(h, GwlExStyle, GetWindowLong(h, GwlExStyle) | flags);
    }
}

/// <summary>
/// The small visualizer that stays on the desktop: borderless, on top (optional), out of the taskbar and the Alt-Tab list, draggable and resizable.
/// It is its own window with no owner, so it stays when Drift's main window is closed or minimised. Right-click for the presets and to close it.
/// </summary>
internal sealed class FloatingVisualizerWindow : Window, IModeSurface
{
    private readonly AudioStudio _studio;
    private readonly Action<Rect> _moved;
    private readonly Action _closedByUser;
    private readonly DispatcherTimer _report = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Button _close;
    private bool _disposing, _placing;

    public FloatingVisualizerWindow(AudioStudio studio, Action<Rect> moved, Action closedByUser)
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        _studio = studio;
        _moved = moved;
        _closedByUser = closedByUser;
        Title = "Drift mini visualizer";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        MinWidth = 80;
        MinHeight = 30;
        Width = FloatingModeSettings.DefaultWidth;
        Height = FloatingModeSettings.DefaultHeight;

        var viz = new VisualizerControl { Settings = studio.Settings.Visualizer, FpsCap = 30 };
        _close = new Button
        {
            Content = "✕", Width = 22, Height = 22, Padding = new Thickness(0), FontSize = 11, Margin = new Thickness(0, 6, 6, 0), ToolTip = "Close the floating visualizer",
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, Focusable = false,
        };
        _close.Click += (_, _) => Close();
        var grid = new Grid();
        grid.Children.Add(viz);
        grid.Children.Add(_close);
        var frame = new Border
        {
            CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x0B, 0x0D, 0x14)), ClipToBounds = true,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1), Child = grid,
        };
        frame.ContextMenu = BuildMenu();
        Content = frame;
        MouseEnter += (_, _) => _close.Visibility = Visibility.Visible;
        MouseLeave += (_, _) => _close.Visibility = Visibility.Collapsed;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed || e.OriginalSource is Button) return;
            try { DragMove(); } catch (InvalidOperationException) { /* the button was released already */ }
        };
        SourceInitialized += (_, _) => ModeWin32.AddExStyle(this, ModeWin32.WsExToolWindow | ModeWin32.WsExNoActivate);
        LocationChanged += (_, _) => Moved();
        SizeChanged += (_, _) => Moved();
        _report.Tick += (_, _) =>
        {
            _report.Stop();
            if (!_disposing && ModeWin32.TryGetRect(this, out Rect r)) _moved(r);
        };
        Closed += (_, _) =>
        {
            _report.Stop();
            if (!_disposing) _closedByUser();
        };
        Refresh();
    }

    private void Moved()
    {
        if (_placing || _disposing) return;
        _report.Stop();
        _report.Start(); // one report when the dragging or resizing has paused
    }

    public void Place(Rect pixels)
    {
        _placing = true;
        try { ModeWin32.Place(this, pixels); }
        finally { _placing = false; }
    }

    void IModeSurface.Show() => Show();

    /// <summary>Hidden while Quiet Hours or Focus Mode keep the effects off.</summary>
    public void StepAside(bool aside)
    {
        if (_disposing) return;
        Visibility = aside ? Visibility.Hidden : Visibility.Visible;
    }

    public void Refresh()
    {
        FloatingModeSettings f = _studio.Settings.Floating;
        Opacity = f.Opacity * ModeEffects.AmbientScale();
        Topmost = f.AlwaysOnTop;
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            VisualizerSettings v = _studio.Settings.Visualizer;
            foreach (string category in PresetCategories.All)
            {
                List<VisualizerPreset> inGroup = VisualizerPresetCatalog.InCategory(v, category).ToList();
                if (inGroup.Count == 0) continue;
                var group = new MenuItem { Header = category };
                foreach (VisualizerPreset p in inGroup)
                {
                    var item = new MenuItem { Header = p.Name, IsCheckable = true, IsChecked = string.Equals(p.Name, v.Preset, StringComparison.OrdinalIgnoreCase) };
                    string chosen = p.Name;
                    item.Click += (_, _) => _studio.ApplyVisualizerPreset(chosen);
                    group.Items.Add(item);
                    if (item.IsChecked) group.FontWeight = FontWeights.SemiBold;
                }

                menu.Items.Add(group);
            }

            menu.Items.Add(new Separator());
            var top = new MenuItem { Header = "Always on top", IsCheckable = true, IsChecked = _studio.Settings.Floating.AlwaysOnTop };
            top.Click += (_, _) =>
            {
                _studio.Settings.Floating.AlwaysOnTop = top.IsChecked;
                _studio.SaveSoon();
                Refresh();
            };
            menu.Items.Add(top);
            var close = new MenuItem { Header = "Close" };
            close.Click += (_, _) => Close();
            menu.Items.Add(close);
        };
        return menu;
    }

    public void Dispose()
    {
        _disposing = true;
        _report.Stop();
        try { Close(); } catch (InvalidOperationException) { /* already closing */ }
    }
}

/// <summary>
/// The edge visualizer: one transparent window per monitor that draws the "Edge Glow" picture of the live audio along the screen's edges. The window
/// ignores the mouse and the keyboard completely (clicks pass straight through to whatever is underneath) and is switched off in Audio Studio.
/// </summary>
internal sealed class EdgeVisualizerWindow : Window, IModeSurface
{
    private readonly AudioStudio _studio;
    private bool _disposing;

    public EdgeVisualizerWindow(AudioStudio studio)
    {
        _studio = studio;
        Title = "Drift edge visualizer";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        IsHitTestVisible = false;
        Focusable = false;
        Content = new VisualizerControl { Settings = studio.Settings.Visualizer, StyleOverride = "edge", FpsCap = 30, EdgeCoverage = () => studio.Settings.Edge.Coverage };
        SourceInitialized += (_, _) => ModeWin32.AddExStyle(this, ModeWin32.WsExTransparent | ModeWin32.WsExToolWindow | ModeWin32.WsExNoActivate);
        // Moving a window onto a monitor with another DPI makes Windows (and WPF) rescale it, which leaves it too big or too small. The rectangle that was
        // asked for is in real pixels, so it is put back whenever the window ends up anywhere else.
        DpiChanged += (_, _) => Reassert();
        SizeChanged += (_, _) => Reassert();
        LocationChanged += (_, _) => Reassert();
        Refresh();
    }

    private Rect _wanted;
    private bool _hasWanted;

    /// <summary>The rectangle (in physical pixels) this window was last asked to cover.</summary>
    internal Rect Wanted => _wanted;

    public void Place(Rect pixels)
    {
        _wanted = pixels;
        _hasWanted = true;
        ModeWin32.Place(this, pixels);
    }

    private void Reassert()
    {
        if (!_hasWanted || _disposing) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposing) return;
            if (ModeWin32.TryGetRect(this, out Rect now) && ModeWin32.NeedsReplace(now, _wanted)) ModeWin32.Place(this, _wanted);
        }), System.Windows.Threading.DispatcherPriority.Send);
    }

    void IModeSurface.Show() => Show();

    public void Refresh() => Opacity = _studio.Settings.Edge.Opacity * ModeEffects.AmbientScale();

    /// <summary>Hidden, its visualizer stops drawing and gives up its audio listener (it follows IsVisible); shown again without taking the focus.</summary>
    public void StepAside(bool aside)
    {
        if (_disposing) return;
        Visibility = aside ? Visibility.Hidden : Visibility.Visible;
    }

    public void Dispose()
    {
        if (_disposing) return;
        _disposing = true;
        try { Close(); } catch (InvalidOperationException) { /* already closing */ }
    }
}
