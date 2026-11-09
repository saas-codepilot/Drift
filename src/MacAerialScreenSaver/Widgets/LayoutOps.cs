using System.Text.Json;

namespace MacAerialScreenSaver.Widgets;

/// <summary>Edits on layouts and settings that the Widget Studio performs. UI-free, so they are unit tested.</summary>
internal static class LayoutOps
{
    public static WidgetConfig AddWidget(WidgetLayout layout, WidgetKind kind, ClockStyle style)
    {
        return AddConfigured(layout, ClockStyles.Create(kind, style));
    }

    /// <summary>Adds an already built widget on top of the others.</summary>
    public static WidgetConfig AddConfigured(WidgetLayout layout, WidgetConfig w)
    {
        w.ZIndex = layout.Widgets.Count == 0 ? 1 : layout.Widgets.Max(x => x.ZIndex) + 1;
        layout.Widgets.Add(w);
        return w;
    }

    public static bool RemoveWidget(WidgetLayout layout, string id) => layout.Widgets.RemoveAll(w => w.Id == id) > 0;

    public static WidgetConfig? Duplicate(WidgetLayout layout, string id)
    {
        WidgetConfig? src = layout.Widgets.FirstOrDefault(w => w.Id == id);
        if (src is null) return null;
        WidgetConfig copy = src.Clone();
        copy.Id = WidgetConfig.NewId();
        copy.SetRect(LayoutMath.Clamp(new RectF(src.X + 0.02, src.Y + 0.02, src.W, src.H)));
        copy.Anchor = WidgetAnchor.Custom;
        copy.ZIndex = layout.Widgets.Max(x => x.ZIndex) + 1;
        layout.Widgets.Add(copy);
        return copy;
    }

    /// <summary>Restores one widget's look and size to its style's preset (position and visibility are kept).</summary>
    public static void ResetWidget(WidgetConfig w)
    {
        WidgetConfig fresh = ClockStyles.Create(w.Kind, w.Style);
        RectF pos = new(w.X, w.Y, fresh.W, fresh.H);
        ClockStyles.ChangeStyle(w, w.Style);
        w.Use24Hour = fresh.Use24Hour;
        w.DateFormat = fresh.DateFormat;
        w.Cities = new List<string>(fresh.Cities);
        w.Compact = fresh.Compact;
        w.PlaceKey = fresh.PlaceKey;
        w.Latitude = fresh.Latitude;
        w.Longitude = fresh.Longitude;
        w.PlaceName = fresh.PlaceName;
        w.Celsius = fresh.Celsius;
        w.CountdownTitle = fresh.CountdownTitle;
        w.CountdownTarget = fresh.CountdownTarget;
        w.CustomQuotes = fresh.CustomQuotes;
        w.UseBuiltInQuotes = fresh.UseBuiltInQuotes;
        w.RotateMinutes = fresh.RotateMinutes;
        w.CustomCities = new List<string>();
        w.HiddenParts = new List<string>();
        w.RefreshMinutes = fresh.RefreshMinutes;
        w.FocusMinutes = fresh.FocusMinutes;
        w.SetRect(LayoutMath.Clamp(pos));
        ClockStyles.ApplyVariant(w, w.Variant);
    }

    public static void SetAnchor(WidgetConfig w, WidgetAnchor anchor)
    {
        w.Anchor = anchor;
        if (anchor != WidgetAnchor.Custom)
        {
            w.SetRect(LayoutMath.PlaceAt(anchor, w.W, w.H));
        }
    }

    /// <summary>Layer order: moves a widget one step up (towards the front) or down. Returns false when it is already at the end.</summary>
    public static bool MoveZ(WidgetLayout layout, string id, bool forward)
    {
        List<WidgetConfig> ordered = layout.Widgets.OrderBy(w => w.ZIndex).ToList();
        int i = ordered.FindIndex(w => w.Id == id);
        int j = forward ? i + 1 : i - 1;
        if (i < 0 || j < 0 || j >= ordered.Count) return false;
        (ordered[i], ordered[j]) = (ordered[j], ordered[i]);
        for (int k = 0; k < ordered.Count; k++) ordered[k].ZIndex = k + 1;
        return true;
    }

    public static WidgetLayout NewLayout(WidgetSettings s, string name)
    {
        WidgetLayout layout = WidgetSettings.DefaultLayout(UniqueName(s, name));
        layout.Id = WidgetConfig.NewId();
        s.Layouts.Add(layout);
        return layout;
    }

    public static WidgetLayout DuplicateLayout(WidgetSettings s, string id)
    {
        WidgetLayout src = s.Layouts.First(l => l.Id == id);
        WidgetLayout copy = src.Clone();
        copy.Id = WidgetConfig.NewId();
        copy.Name = UniqueName(s, src.Name + " copy");
        foreach (WidgetConfig w in copy.Widgets) w.Id = WidgetConfig.NewId();
        s.Layouts.Add(copy);
        return copy;
    }

    /// <summary>Deletes a layout. The last layout cannot be deleted. Monitors that used it fall back to the default layout.</summary>
    public static bool DeleteLayout(WidgetSettings s, string id)
    {
        if (s.Layouts.Count <= 1 || s.Layouts.All(l => l.Id != id)) return false;
        s.Layouts.RemoveAll(l => l.Id == id);
        foreach (string key in s.MonitorLayouts.Where(kv => kv.Value == id).Select(kv => kv.Key).ToList()) s.MonitorLayouts.Remove(key);
        if (s.ActiveLayoutId == id) s.ActiveLayoutId = s.Layouts[0].Id;
        return true;
    }

    public static void AssignMonitor(WidgetSettings s, string monitorKey, string? layoutId)
    {
        if (string.IsNullOrEmpty(layoutId) || s.Layouts.All(l => l.Id != layoutId)) s.MonitorLayouts.Remove(monitorKey);
        else s.MonitorLayouts[monitorKey] = layoutId;
    }

    public static string UniqueName(WidgetSettings s, string wanted)
    {
        string name = string.IsNullOrWhiteSpace(wanted) ? "Layout" : wanted.Trim();
        string candidate = name;
        for (int n = 2; s.Layouts.Any(l => string.Equals(l.Name, candidate, StringComparison.OrdinalIgnoreCase)); n++) candidate = name + " " + n;
        return candidate;
    }

    /// <summary>Union of the widgets' rectangles, grown by a margin (for the size of the overlay window). Null when there are none.</summary>
    public static RectF? Bounds(IEnumerable<WidgetConfig> widgets, double margin)
    {
        RectF? result = null;
        foreach (WidgetConfig w in widgets)
        {
            RectF r = w.Rect;
            result = result is null
                ? r
                : new RectF(Math.Min(result.Value.X, r.X), Math.Min(result.Value.Y, r.Y),
                    Math.Max(result.Value.Right, r.Right) - Math.Min(result.Value.X, r.X),
                    Math.Max(result.Value.Bottom, r.Bottom) - Math.Min(result.Value.Y, r.Y));
        }

        if (result is null) return null;
        RectF b = result.Value;
        double x = Math.Max(0, b.X - margin), y = Math.Max(0, b.Y - margin);
        double right = Math.Min(1, b.Right + margin), bottom = Math.Min(1, b.Bottom + margin);
        return new RectF(x, y, right - x, bottom - y);
    }
}

/// <summary>Undo and redo for the Widget Studio, as JSON snapshots of <see cref="WidgetSettings"/>.</summary>
internal sealed class SettingsHistory
{
    private const int Limit = 100;
    private static readonly JsonSerializerOptions Json = new();
    private readonly List<string> _undo = new();
    private readonly List<string> _redo = new();
    private string? _lastGroup;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public static string Snapshot(WidgetSettings s) => JsonSerializer.Serialize(s, Json);

    public static WidgetSettings? Restore(string json)
    {
        WidgetSettings? s = JsonSerializer.Deserialize<WidgetSettings>(json, Json);
        s?.Normalize();
        return s;
    }

    /// <summary>Call before a change. Consecutive checkpoints with the same group (a slider being dragged) count as one step.</summary>
    public void Checkpoint(WidgetSettings s, string? group = null)
    {
        if (group is not null && group == _lastGroup) return;
        _lastGroup = group;
        _undo.Add(Snapshot(s));
        if (_undo.Count > Limit) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Ends a group so the next change starts a new undo step.</summary>
    public void Break() => _lastGroup = null;

    public WidgetSettings? Undo(WidgetSettings current)
    {
        if (_undo.Count == 0) return null;
        _redo.Add(Snapshot(current));
        string json = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _lastGroup = null;
        return Restore(json);
    }

    public WidgetSettings? Redo(WidgetSettings current)
    {
        if (_redo.Count == 0) return null;
        _undo.Add(Snapshot(current));
        string json = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _lastGroup = null;
        return Restore(json);
    }
}
