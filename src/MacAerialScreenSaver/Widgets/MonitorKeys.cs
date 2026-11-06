using System.Windows;

namespace MacAerialScreenSaver.Widgets;

/// <summary>One attached display. <see cref="DeviceName"/> is the Windows name such as \\.\DISPLAY2.</summary>
internal sealed record MonitorInfo(Rect Bounds, string DeviceName, bool IsPrimary, int Index)
{
    public string Key => MonitorKeys.Make(DeviceName, Index);
    public bool IsPortrait => Bounds.Height > Bounds.Width;
    public double AspectRatio => Bounds.Height <= 0 ? 16.0 / 9.0 : Bounds.Width / Bounds.Height;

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
