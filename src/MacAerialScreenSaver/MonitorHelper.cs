using System.Runtime.InteropServices;
using System.Windows;

namespace MacAerialScreenSaver;

internal static class MonitorHelper
{
    /// <summary>
    /// Returns the bounds of every attached monitor in physical pixels
    /// (the virtual-desktop coordinates Windows uses, so a monitor left of
    /// the primary one has a negative X).
    /// </summary>
    public static IReadOnlyList<Rect> GetMonitorBoundsInPixels()
    {
        var bounds = new List<Rect>();

        try
        {
            EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr monitor, IntPtr hdc, ref NativeRect rect, IntPtr data) =>
                {
                    bounds.Add(new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top));
                    return true;
                },
                IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLog.Error("Monitor enumeration failed", ex);
        }

        if (bounds.Count == 0)
        {
            // Fallback: primary monitor only.
            bounds.Add(new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight));
        }

        return bounds;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref NativeRect rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
