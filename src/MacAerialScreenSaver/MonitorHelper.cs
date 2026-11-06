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
    public static IReadOnlyList<Rect> GetMonitorBoundsInPixels() => GetMonitors().Select(m => m.Bounds).ToList();

    /// <summary>Every attached monitor with its Windows device name and whether it is the main one. The order matches <see cref="GetMonitorBoundsInPixels"/>.</summary>
    public static IReadOnlyList<Widgets.MonitorInfo> GetMonitors()
    {
        var list = new List<Widgets.MonitorInfo>();

        try
        {
            EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr monitor, IntPtr hdc, ref NativeRect rect, IntPtr data) =>
                {
                    var bounds = new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
                    string device = "";
                    bool primary = rect.Left == 0 && rect.Top == 0;
                    var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>(), DeviceName = "" };
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        device = info.DeviceName ?? "";
                        primary = (info.Flags & 1) != 0;
                    }

                    list.Add(new Widgets.MonitorInfo(bounds, device, primary, list.Count));
                    return true;
                },
                IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLog.Error("Monitor enumeration failed", ex);
        }

        if (list.Count == 0)
        {
            // Fallback: primary monitor only.
            list.Add(new Widgets.MonitorInfo(new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight), "", true, 0));
        }

        return list;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref NativeRect rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
