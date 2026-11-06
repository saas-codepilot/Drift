using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MacAerialScreenSaver.Widgets;

/// <summary>
/// The widgets of one monitor, in their own transparent, click-through window that sits above the screen saver window.
/// A video control cannot have WPF elements drawn on top of it inside the same window, and a separate window also means
/// drawing or changing widgets never touches the video player. The window covers only the area the widgets use.
/// </summary>
internal sealed class WidgetOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    private readonly Rect _monitorPx;
    private readonly IReadOnlyList<WidgetConfig> _widgets;
    private readonly RectF _area;
    private readonly WidgetHost _host = new();
    private readonly Rect _windowPx;

    public WidgetOverlayWindow(Rect monitorBoundsInPixels, IReadOnlyList<WidgetConfig> widgets)
    {
        _monitorPx = monitorBoundsInPixels;
        _widgets = widgets;
        _area = LayoutOps.Bounds(widgets, 0.01) ?? new RectF(0, 0, 0.1, 0.1);

        double left = Math.Floor(_monitorPx.X + _area.X * _monitorPx.Width);
        double top = Math.Floor(_monitorPx.Y + _area.Y * _monitorPx.Height);
        double right = Math.Ceiling(_monitorPx.X + _area.Right * _monitorPx.Width);
        double bottom = Math.Ceiling(_monitorPx.Y + _area.Bottom * _monitorPx.Height);
        _windowPx = new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = 100;
        Height = 100;
        Content = _host;
        _host.IsHitTestVisible = false;

        Loaded += (_, _) =>
        {
            Reposition();
            if (_widgets.Any(w => w.Animation))
            {
                _host.Opacity = 0;
                _host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.5)) { BeginTime = TimeSpan.FromSeconds(0.4) });
            }
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(Reposition));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, style | WsExTransparent | WsExToolWindow | WsExNoActivate);
        Reposition();
    }

    /// <summary>Puts the window back above the screen saver windows (activating one of them can raise it over this one).</summary>
    public void RaiseToTop()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, 0x0001 | 0x0002 | SwpNoActivate); // keep size and position
        }
    }

    private void Reposition()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HwndTopmost, (int)_windowPx.X, (int)_windowPx.Y, (int)_windowPx.Width, (int)_windowPx.Height, SwpNoActivate | SwpShowWindow);

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        double sy = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;
        double screenW = _monitorPx.Width / sx;
        double screenH = _monitorPx.Height / sy;
        double offsetX = (_windowPx.X - _monitorPx.X) / sx;
        double offsetY = (_windowPx.Y - _monitorPx.Y) / sy;
        _host.Show(_widgets, screenW, screenH, offsetX, offsetY);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}

/// <summary>Creates the widget overlays for a screen saver run. Any failure is logged and the saver carries on without widgets.</summary>
internal static class WidgetOverlays
{
    public static IReadOnlyList<WidgetOverlayWindow> Show(WidgetSettings settings, IReadOnlyList<MonitorInfo> monitors)
    {
        var shown = new List<WidgetOverlayWindow>();
        try
        {
            if (settings.CleanMode)
            {
                AppLog.Info("Widgets: Clean Mode is on, so no widgets are shown.");
                return shown;
            }

            foreach (MonitorInfo monitor in monitors)
            {
                IReadOnlyList<WidgetConfig> widgets = settings.EffectiveWidgets(monitor.Key);
                if (widgets.Count == 0) continue;
                try
                {
                    var window = new WidgetOverlayWindow(monitor.Bounds, widgets);
                    window.Show();
                    shown.Add(window);
                    AppLog.Info($"Widgets: {widgets.Count} widget(s) on {monitor.Describe()} (layout '{settings.LayoutFor(monitor.Key).Name}').");
                }
                catch (Exception ex)
                {
                    AppLog.Error("Widgets: could not show the overlay for " + monitor.Describe(), ex);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Widgets: could not start", ex);
        }

        return shown;
    }
}
