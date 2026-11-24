using System.Windows;

namespace Drift.Audio;

/// <summary>
/// Where the visualizer windows go. All numbers are physical pixels in Windows' virtual-desktop coordinates (a monitor left of the main one has a negative X),
/// the same numbers <see cref="MonitorHelper"/> reports, so there is no DPI conversion to get wrong. Pure functions: easy to test with made-up monitors.
/// </summary>
internal static class VisualizerLayout
{
    /// <summary>
    /// Fits a window into the visible desktop. The monitor that holds most of it (or, when it is off every screen, the nearest one) is used; the window is
    /// shrunk if it is bigger than that monitor and then moved fully inside it. A monitor that was unplugged or a smaller resolution cannot strand a window off screen.
    /// </summary>
    public static Rect Fit(Rect wanted, IReadOnlyList<Rect> monitors, double minWidth = FloatingModeSettings.MinWidth, double minHeight = FloatingModeSettings.MinHeight)
    {
        if (monitors.Count == 0) return wanted;
        Rect m = Best(wanted, monitors);
        double w = Math.Min(Math.Max(wanted.Width, minWidth), m.Width);
        double h = Math.Min(Math.Max(wanted.Height, minHeight), m.Height);
        double x = Math.Clamp(wanted.X, m.Left, m.Right - w);
        double y = Math.Clamp(wanted.Y, m.Top, m.Bottom - h);
        return new Rect(Math.Round(x), Math.Round(y), Math.Round(w), Math.Round(h));
    }

    /// <summary>The monitor with the largest overlap; with none, the one whose centre is closest.</summary>
    public static Rect Best(Rect wanted, IReadOnlyList<Rect> monitors)
    {
        Rect best = monitors[0];
        double bestArea = -1, bestDistance = double.MaxValue;
        var centre = new Point(wanted.X + wanted.Width / 2, wanted.Y + wanted.Height / 2);
        foreach (Rect m in monitors)
        {
            Rect overlap = Rect.Intersect(wanted, m);
            double area = overlap.IsEmpty ? 0 : overlap.Width * overlap.Height;
            double dx = Math.Max(Math.Max(m.Left - centre.X, 0), centre.X - m.Right), dy = Math.Max(Math.Max(m.Top - centre.Y, 0), centre.Y - m.Bottom);
            double distance = dx * dx + dy * dy;
            if (area > bestArea || (area == bestArea && area == 0 && distance < bestDistance))
            {
                best = m;
                bestArea = area;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>Where a floating window with no saved position starts: the bottom-right corner of the main monitor, with a margin.</summary>
    public static Rect DefaultFloating(IReadOnlyList<Rect> monitors, int primaryIndex, double width = FloatingModeSettings.DefaultWidth, double height = FloatingModeSettings.DefaultHeight, double margin = 32)
    {
        if (monitors.Count == 0) return new Rect(100, 100, width, height);
        Rect m = monitors[Math.Clamp(primaryIndex, 0, monitors.Count - 1)];
        return Fit(new Rect(m.Right - width - margin, m.Bottom - height - margin - 40, width, height), monitors);
    }

    /// <summary>The areas the edge visualizer covers: every monitor, or only the main one. Empty rectangles are skipped.</summary>
    public static IReadOnlyList<Rect> EdgeAreas(IReadOnlyList<Rect> monitors, int primaryIndex, bool allMonitors)
    {
        if (monitors.Count == 0) return Array.Empty<Rect>();
        IEnumerable<Rect> chosen = allMonitors ? monitors : new[] { monitors[Math.Clamp(primaryIndex, 0, monitors.Count - 1)] };
        return chosen.Where(r => r.Width >= 1 && r.Height >= 1).ToList();
    }

    public static bool SameAreas(IReadOnlyList<Rect> a, IReadOnlyList<Rect> b) => a.Count == b.Count && a.Zip(b).All(p => p.First == p.Second);
}
