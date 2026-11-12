using System.Windows;

namespace MacAerialScreenSaver.Widgets;

/// <summary>One attached display. <see cref="DeviceName"/> is the Windows name such as \\.\DISPLAY2.</summary>
internal sealed record MonitorInfo(Rect Bounds, string DeviceName, bool IsPrimary, int Index, int RefreshHz = 0, string FriendlyName = "")
{
    public string Key => MonitorKeys.Make(DeviceName, Index);
    public bool IsPortrait => Bounds.Height > Bounds.Width;
    public double AspectRatio => Bounds.Height <= 0 ? 16.0 / 9.0 : Bounds.Width / Bounds.Height;

    /// <summary>The name to show: the monitor's own name when Windows gives one, else the device name ("DISPLAY2").</summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(FriendlyName) ? FriendlyName : string.IsNullOrWhiteSpace(DeviceName) ? "Display " + (Index + 1) : DeviceName.TrimStart('\\', '.');

    /// <summary>"2560 x 1440, 144 Hz, main" for the Monitors tab.</summary>
    public string Detail() => $"{Bounds.Width:0} x {Bounds.Height:0}, " + (RefreshHz > 0 ? $"{RefreshHz} Hz" : "refresh rate unknown") + (IsPrimary ? ", main" : "");

    public string Describe() => $"{(string.IsNullOrWhiteSpace(DeviceName) ? "Display " + (Index + 1) : DeviceName.TrimStart('\\', '.'))} - {Bounds.Width:0} x {Bounds.Height:0}"
        + (IsPortrait ? ", portrait" : ", landscape") + (IsPrimary ? ", main" : "");
}

/// <summary>Stable names for monitors, so a layout assigned to a monitor is found again after a restart.</summary>
internal static class MonitorKeys
{
    public static string Make(string? deviceName, int index)
    {
        string name = (deviceName ?? "").Trim().TrimStart('\\', '.').ToUpperInvariant();
        return name.Length == 0 ? "MONITOR-" + index : name;
    }
}
