using System.Runtime.InteropServices;
using System.Windows;

namespace Drift;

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

                    list.Add(new Widgets.MonitorInfo(bounds, device, primary, list.Count, RefreshRateOf(device), FriendlyNameOf(device)));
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
            // Fallback: primary monitor only, in physical pixels like every other bound here.
            list.Add(new Widgets.MonitorInfo(PrimaryFallback(), "", true, 0));
        }

        return list;
    }

    /// <summary>
    /// The main monitor in physical pixels, when the monitors cannot be listed. SystemParameters.PrimaryScreenWidth is in scaled (device-independent)
    /// units, so at 150 % it gave a window two thirds the size of the screen. Drift is per-monitor DPI aware, so GetSystemMetrics answers in pixels.
    /// </summary>
    internal static Rect PrimaryFallback()
    {
        try
        {
            int w = GetSystemMetrics(0), h = GetSystemMetrics(1); // SM_CXSCREEN, SM_CYSCREEN
            if (w > 0 && h > 0) return new Rect(0, 0, w, h);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLog.Error("Could not read the screen size", ex);
        }

        return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    /// <summary>The current refresh rate of a display in Hz, or 0 when Windows does not say.</summary>
    private static int RefreshRateOf(string device)
    {
        try
        {
            var mode = new DevMode { dmDeviceName = "", dmFormName = "", dmSize = (short)Marshal.SizeOf<DevMode>() };
            if (!string.IsNullOrEmpty(device) && EnumDisplaySettings(device, -1, ref mode) && mode.dmDisplayFrequency > 1) return mode.dmDisplayFrequency;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            AppLog.Error("Could not read the refresh rate", ex);
        }

        return 0;
    }

    /// <summary>The monitor's own name ("DELL U2720Q") when Windows has one; generic drivers give "Generic PnP Monitor", which is not shown.</summary>
    private static string FriendlyNameOf(string device)
    {
        try
        {
            var d = new DisplayDevice { DeviceName = "", DeviceString = "", DeviceID = "", DeviceKey = "", Size = Marshal.SizeOf<DisplayDevice>() };
            if (!string.IsNullOrEmpty(device) && EnumDisplayDevices(device, 0, ref d, 0))
            {
                string name = (d.DeviceString ?? "").Trim();
                if (name.Length > 0 && !name.StartsWith("Generic", StringComparison.OrdinalIgnoreCase)) return name;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            AppLog.Error("Could not read the monitor name", ex);
        }

        return "";
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref NativeRect rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DevMode mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;

        public int StateFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;

        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;

        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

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
