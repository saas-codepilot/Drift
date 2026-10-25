using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace MacAerialScreenSaver;

/// <summary>
/// One borderless, topmost, black window covering exactly one monitor.
/// Any key press, mouse click, mouse wheel, touch, or meaningful mouse movement ends the saver.
/// </summary>
public partial class ScreenSaverWindow : Window
{
    // Ignore tiny mouse jitter, and ignore everything right after launch
    // (a key or click that started the saver must not immediately close it).
    private const double MouseMoveThresholdDips = 8;
    private static readonly TimeSpan InputGracePeriod = TimeSpan.FromMilliseconds(600);

    private static bool s_exitRequested;

    private readonly Rect _boundsInPixels;
    private readonly SaverSettings _settings;
    private readonly Stopwatch _sinceCreated = Stopwatch.StartNew();
    private Point? _mouseBaseline;

    internal ScreenSaverWindow(Rect boundsInPixels, SaverSettings settings)
    {
        InitializeComponent();

        _boundsInPixels = boundsInPixels;
        _settings = settings;

        PreviewKeyDown += (_, _) => ExitIfArmed();
        PreviewMouseDown += (_, _) => ExitIfArmed();
        PreviewMouseWheel += (_, _) => ExitIfArmed();
        PreviewTouchDown += (_, _) => ExitIfArmed();
        PreviewMouseMove += OnPreviewMouseMove;
        Closed += (_, _) => RequestExit();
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
