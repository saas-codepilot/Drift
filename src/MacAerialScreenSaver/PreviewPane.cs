using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MacAerialScreenSaver;

/// <summary>
/// The small preview box in Windows' own Screen Saver dialog (started as "/p handle"). It is a child window of that dialog showing
/// the AeroScape icon on a dark background, not the video: decoding video in a box that size would cost memory for no benefit,
/// and a second WebView2 inside another program's window is fragile. It closes the program when the dialog goes away.
/// If anything fails the program just exits, as it did before this existed.
/// </summary>
internal sealed class PreviewPane : IDisposable
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out NativeRect rect);

    private HwndSource? _source;
    private DispatcherTimer? _watch;

    /// <summary>True when there is a real window to draw into. Handle 0 (used by the CI smoke test) or a dead handle gives false.</summary>
    public static bool CanOpen(IntPtr parent) => parent != IntPtr.Zero && IsWindow(parent);

    public static PreviewPane? TryOpen(IntPtr parent, Action parentGone)
    {
        if (!CanOpen(parent))
        {
            return null;
        }

        var pane = new PreviewPane();
        try
        {
            GetClientRect(parent, out NativeRect r);
            var parameters = new HwndSourceParameters("AeroScapePreview")
            {
                ParentWindow = parent,
                WindowStyle = WsChild | WsVisible | WsClipChildren,
                PositionX = 0,
                PositionY = 0,
                Width = Math.Max(1, r.Right - r.Left),
                Height = Math.Max(1, r.Bottom - r.Top),
            };
            pane._source = new HwndSource(parameters) { RootVisual = BuildVisual() };

            pane._watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            pane._watch.Tick += (_, _) =>
            {
                if (!IsWindow(parent))
                {
                    pane._watch?.Stop();
                    parentGone();
                }
            };
            pane._watch.Start();
            return pane;
        }
        catch (Exception ex)
        {
            AppLog.Error("The Windows preview box could not be drawn", ex);
            pane.Dispose();
            return null;
        }
    }

    private static UIElement BuildVisual()
    {
        var root = new Grid
        {
            Background = new RadialGradientBrush(Color.FromRgb(0x24, 0x2B, 0x3A), Color.FromRgb(0x0B, 0x0D, 0x12)),
        };
        try
        {
            var bitmap = new BitmapImage(new Uri("pack://application:,,,/AeroScape;component/Assets/AeroScape.png", UriKind.Absolute));
            root.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform, Margin = new Thickness(14) });
        }
        catch (Exception ex)
        {
            AppLog.Error("The preview box icon could not be loaded", ex);
        }

        return root;
    }

    public void Dispose()
    {
        _watch?.Stop();
        _source?.Dispose();
        _source = null;
    }
}
