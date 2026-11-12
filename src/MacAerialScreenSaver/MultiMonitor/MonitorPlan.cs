using System.Windows;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.MultiMonitor;

internal enum WindowKind { Video, Black, Panorama }

/// <summary>One screen saver window to show. <see cref="Id"/> says what it is: when the id is the same after a display change, the window is kept (and moved if its bounds changed).</summary>
internal sealed record PlannedWindow(string Id, WindowKind Kind, Rect Bounds, IReadOnlyList<string> MonitorKeys, string ProfileKey, IReadOnlyList<string> VideoIds, bool Audio)
{
    public bool PlaysVideo => Kind != WindowKind.Black;
}

internal sealed record MonitorPlan(IReadOnlyList<PlannedWindow> Windows, string? PanoramaNote)
{
    public bool PlansPanorama => Windows.Any(w => w.Kind == WindowKind.Panorama);

    /// <summary>
    /// Decides which windows the saver shows for the monitors that are connected right now. Pure: the same monitors and settings always give the same plan.
    /// One monitor always gives one video window, exactly as before the multi-monitor options existed.
    /// </summary>
    public static MonitorPlan Build(IReadOnlyList<MonitorInfo> connected, SaverSettings settings)
    {
        // A key must be unique; if Windows ever reports two monitors under one name, the first wins (no duplicate windows).
        var monitors = new List<MonitorInfo>();
        foreach (MonitorInfo m in connected)
        {
            if (monitors.All(x => !string.Equals(x.Key, m.Key, StringComparison.OrdinalIgnoreCase))) monitors.Add(m);
        }

        if (monitors.Count == 0) return new MonitorPlan(Array.Empty<PlannedWindow>(), null);

        string mode = MonitorModes.Normalize(settings.MonitorMode, settings.AllMonitors);
        MonitorInfo primary = monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.FirstOrDefault(m => m.Bounds.X == 0 && m.Bounds.Y == 0)
            ?? monitors[0];

        var windows = new List<PlannedWindow>();
        string? note = null;
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (mode == MonitorModes.Panorama)
        {
            List<MonitorInfo> selected = monitors.Where(m => settings.PanoramaMonitors.Contains(m.Key, StringComparer.OrdinalIgnoreCase)).ToList();
            if (selected.Count >= 2)
            {
                Rect union = PanoramaMath.Union(selected.Select(m => m.Bounds));
                // Any other monitor that lies inside the spanned area is part of the picture too: a second window there would only cover it.
                List<MonitorInfo> inside = monitors.Where(m => PanoramaMath.Overlaps(union, m.Bounds)).ToList();
                foreach (MonitorInfo m in inside) covered.Add(m.Key);
                MonitorProfile profile = MonitorProfiles.Get(settings, MonitorProfiles.PanoramaKey);
                windows.Add(new PlannedWindow("pano:" + string.Join("+", inside.Select(m => m.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)),
                    WindowKind.Panorama, union, inside.Select(m => m.Key).ToList(), MonitorProfiles.PanoramaKey, profile.VideoIds.ToList(), false));
            }
            else
            {
                note = selected.Count == 1
                    ? "Panorama needs at least two connected monitors; only one of the chosen monitors is connected, so each monitor plays on its own for now."
                    : "Panorama needs at least two connected monitors that are chosen for it, so each monitor plays on its own for now.";
            }
        }

        foreach (MonitorInfo m in monitors)
        {
            if (covered.Contains(m.Key)) continue;
            MonitorProfile profile = MonitorProfiles.Get(settings, m.Key);
            bool shows = (mode != MonitorModes.Main || ReferenceEquals(m, primary)) && profile.Mode != MonitorProfile.Off;
            windows.Add(new PlannedWindow((shows ? "video:" : "black:") + m.Key, shows ? WindowKind.Video : WindowKind.Black, m.Bounds,
                new[] { m.Key }, m.Key, shows ? profile.VideoIds.ToList() : new List<string>(), false));
        }

        // Only one window plays sound: the one that shows the main monitor, otherwise the first one that plays video.
        int audio = windows.FindIndex(w => w.PlaysVideo && w.MonitorKeys.Contains(primary.Key, StringComparer.OrdinalIgnoreCase));
        if (audio < 0) audio = windows.FindIndex(w => w.PlaysVideo);
        if (audio >= 0) windows[audio] = windows[audio] with { Audio = true, Id = windows[audio].Id + ":audio" };

        return new MonitorPlan(windows, note);
    }
}

/// <summary>The arithmetic of a picture spanning several monitors, in virtual-desktop pixels.</summary>
internal static class PanoramaMath
{
    public static Rect Union(IEnumerable<Rect> rects)
    {
        Rect? u = null;
        foreach (Rect r in rects) u = u is null ? r : Rect.Union(u.Value, r);
        return u ?? Rect.Empty;
    }

    public static bool Overlaps(Rect a, Rect b)
    {
        double w = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        double h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return w > 0.5 && h > 0.5;
    }

    /// <summary>The area covered by at least one rectangle (overlaps counted once).</summary>
    public static double CoveredArea(IReadOnlyList<Rect> rects)
    {
        if (rects.Count == 0) return 0;
        double[] xs = rects.SelectMany(r => new[] { r.Left, r.Right }).Distinct().OrderBy(x => x).ToArray();
        double area = 0;
        for (int i = 0; i + 1 < xs.Length; i++)
        {
            double x0 = xs[i], x1 = xs[i + 1];
            var spans = rects.Where(r => r.Left < x1 && r.Right > x0).Select(r => (r.Top, r.Bottom)).OrderBy(s => s.Top).ToList();
            double bottom = double.NegativeInfinity, length = 0;
            foreach ((double top, double end) in spans)
            {
                double from = Math.Max(top, bottom);
                if (end > from) length += end - from;
                bottom = Math.Max(bottom, end);
            }

            area += (x1 - x0) * length;
        }

        return area;
    }

    /// <summary>The share (0 to 1) of the spanned rectangle that is on no monitor: the picture is hidden there.</summary>
    public static double GapShare(IReadOnlyList<Rect> monitors)
    {
        Rect u = Union(monitors);
        if (u.IsEmpty || u.Width * u.Height <= 0) return 0;
        return Math.Clamp(1 - CoveredArea(monitors) / (u.Width * u.Height), 0, 1);
    }

    /// <summary>Where the video sits inside the spanned area. Fill covers the area and crops the overflow; fit shows everything with bars. Never stretched.</summary>
    public static Rect Placement(Rect span, double videoWidth, double videoHeight, bool fill)
    {
        if (span.IsEmpty || videoWidth <= 0 || videoHeight <= 0) return span;
        double scale = fill ? Math.Max(span.Width / videoWidth, span.Height / videoHeight) : Math.Min(span.Width / videoWidth, span.Height / videoHeight);
        double w = videoWidth * scale, h = videoHeight * scale;
        return new Rect(span.Left + (span.Width - w) / 2, span.Top + (span.Height - h) / 2, w, h);
    }

    /// <summary>The part of the video (as fractions 0 to 1 of its width and height) that one monitor shows, or Empty when the monitor shows only bars.</summary>
    public static Rect VisiblePart(Rect placement, Rect monitor)
    {
        if (placement.IsEmpty || placement.Width <= 0 || placement.Height <= 0) return Rect.Empty;
        double l = Math.Max(placement.Left, monitor.Left), t = Math.Max(placement.Top, monitor.Top);
        double r = Math.Min(placement.Right, monitor.Right), b = Math.Min(placement.Bottom, monitor.Bottom);
        if (r <= l || b <= t) return Rect.Empty;
        return new Rect((l - placement.Left) / placement.Width, (t - placement.Top) / placement.Height, (r - l) / placement.Width, (b - t) / placement.Height);
    }

    /// <summary>The honest list of what will not be perfect for this arrangement (shown next to the panorama settings).</summary>
    public static IReadOnlyList<string> Limits(IReadOnlyList<MonitorInfo> selected)
    {
        var notes = new List<string>();
        if (selected.Count < 2)
        {
            notes.Add("Choose at least two monitors for a panorama.");
            return notes;
        }

        List<Rect> rects = selected.Select(m => m.Bounds).ToList();
        double gap = GapShare(rects);
        if (gap > 0.001) notes.Add($"{gap * 100:0}% of the spanned area is not on any monitor (the monitors are offset or apart), so that part of the picture is hidden.");
        if (selected.Select(m => (int)Math.Round(m.Bounds.Height)).Distinct().Count() > 1 || selected.Select(m => (int)Math.Round(m.Bounds.Width)).Distinct().Count() > 1)
            notes.Add("The monitors have different resolutions. The video is one picture over the whole area, so the monitors share it by pixel position; sizes in real life can differ between screens.");
        if (selected.Select(m => m.IsPortrait).Distinct().Count() > 1) notes.Add("Portrait and landscape monitors are mixed; the picture is cropped or shows bars to keep its proportions.");
        notes.Add("The picture is never stretched. Bezels and the real distance between screens are not compensated.");
        notes.Add("One decoder plays the video at the size of the whole span, so a very wide span needs a capable graphics card. Windows scaling that differs between monitors can make the picture slightly soft on some of them.");
        return notes;
    }
}

/// <summary>Remembers which video each monitor is playing, so with shared shuffle two monitors avoid the same video at the same time.</summary>
internal sealed class SharedPlayback
{
    private readonly Dictionary<string, string> _playing = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public bool IsFree(string windowId, string videoId)
    {
        lock (_gate) return !_playing.Any(kv => !string.Equals(kv.Key, windowId, StringComparison.OrdinalIgnoreCase) && string.Equals(kv.Value, videoId, StringComparison.OrdinalIgnoreCase));
    }

    public void Set(string windowId, string videoId)
    {
        lock (_gate) _playing[windowId] = videoId;
    }

    public void Remove(string windowId)
    {
        lock (_gate) _playing.Remove(windowId);
    }
}

internal enum SlotAction { Keep, Move, Add, Remove }

internal sealed record WindowSlot(string Id, Rect Bounds);

internal sealed record SlotChange(SlotAction Action, string Id, PlannedWindow? Planned, Rect? OldBounds);

/// <summary>Compares the windows that are open with the plan for the monitors now connected. Nothing is closed and reopened unless it has to be.</summary>
internal static class DisplayRecovery
{
    public static IReadOnlyList<SlotChange> Diff(IReadOnlyList<WindowSlot> open, MonitorPlan plan)
    {
        var changes = new List<SlotChange>();
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PlannedWindow p in plan.Windows) wanted.Add(p.Id);
        foreach (WindowSlot slot in open)
        {
            if (!wanted.Contains(slot.Id)) changes.Add(new SlotChange(SlotAction.Remove, slot.Id, null, slot.Bounds));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PlannedWindow p in plan.Windows)
        {
            if (!seen.Add(p.Id)) continue; // never two windows with one id
            WindowSlot? existing = open.FirstOrDefault(s => string.Equals(s.Id, p.Id, StringComparison.OrdinalIgnoreCase));
            if (existing is null) changes.Add(new SlotChange(SlotAction.Add, p.Id, p, null));
            else if (!SameBounds(existing.Bounds, p.Bounds)) changes.Add(new SlotChange(SlotAction.Move, p.Id, p, existing.Bounds));
            else changes.Add(new SlotChange(SlotAction.Keep, p.Id, p, existing.Bounds));
        }

        return changes;
    }

    public static bool HasChanges(IReadOnlyList<SlotChange> changes) => changes.Any(c => c.Action != SlotAction.Keep);

    private static bool SameBounds(Rect a, Rect b) =>
        Math.Abs(a.X - b.X) < 0.5 && Math.Abs(a.Y - b.Y) < 0.5 && Math.Abs(a.Width - b.Width) < 0.5 && Math.Abs(a.Height - b.Height) < 0.5;
}
