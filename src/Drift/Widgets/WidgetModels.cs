using System.Text.Json.Serialization;

namespace Drift.Widgets;

[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum WidgetKind { Clock, Date, WorldClock, Countdown, Quote, Sunrise, SystemMonitor, Weather, Calendar, Music, Stopwatch, FocusTimer }

[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum ClockStyle { Digital, Minimal, LargeTypography, Analog, Flip, Luxury, Compact, Neon, Terminal, Typewriter, Handwritten, Stacked, Words, Binary, Tiles, AnalogMinimal, AnalogRoman, AnalogModern }

[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum WidgetAnchor { Custom, TopLeft, TopCenter, TopRight, Center, BottomLeft, BottomCenter, BottomRight }

[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum WidgetBackground { Transparent, Solid, Glass }

[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum WidgetAlign { Left, Center, Right }

/// <summary>One widget on a layout. Position and size are fractions of the screen (0 to 1), so a layout fits any resolution.</summary>
internal sealed class WidgetConfig
{
    public string Id { get; set; } = NewId();
    public WidgetKind Kind { get; set; } = WidgetKind.Clock;
    public bool Visible { get; set; } = true;
    public ClockStyle Style { get; set; } = ClockStyle.LargeTypography;

    public WidgetAnchor Anchor { get; set; } = WidgetAnchor.Custom;
    public double X { get; set; } = 0.04;
    public double Y { get; set; } = 0.80;
    public double W { get; set; } = 0.3;
    public double H { get; set; } = 0.15;
    public int ZIndex { get; set; }

    public string FontFamily { get; set; } = "Segoe UI Light";
    /// <summary>Font size in points on a 1080-pixel-high screen; scaled for other screens.</summary>
    public double FontSize { get; set; } = 100;
    /// <summary>Thin, Light, Normal, SemiBold or Bold.</summary>
    public string FontWeight { get; set; } = "Light";
    public bool Italic { get; set; }
    public string TextColor { get; set; } = "#FFFFFF";
    public double Opacity { get; set; } = 1.0;
    public double LetterSpacing { get; set; }
    public WidgetAlign Alignment { get; set; } = WidgetAlign.Left;
    public bool Shadow { get; set; } = true;

    public bool Use24Hour { get; set; } = true;
    public bool ShowSeconds { get; set; }
    public bool ShowWeekday { get; set; } = true;
    /// <summary>For clock widgets: also show the date under (or beside) the time. A separate Date widget does not need this.</summary>
    public bool ShowDate { get; set; }
    /// <summary>A key of <see cref="ClockFormatter.DateFormats"/>.</summary>
    public string DateFormat { get; set; } = "Long";

    public WidgetBackground Background { get; set; } = WidgetBackground.Transparent;
    public string BackgroundColor { get; set; } = "#000000";
    public double BackgroundOpacity { get; set; } = 0.4;
    public double BorderThickness { get; set; }
    public string BorderColor { get; set; } = "#FFFFFF";
    public double CornerRadius { get; set; }
    /// <summary>Fade the widget in when the screen saver starts.</summary>
    public bool Animation { get; set; } = true;

    /// <summary>Name of the theme this widget's look came from (empty = custom). A label only; the real values are the fields below and above.</summary>
    public string Theme { get; set; } = "";

    /// <summary>How strong the frosted-glass effect is, 0 to 1 (used when the background is Glass).</summary>
    public double GlassIntensity { get; set; } = 0.6;

    /// <summary>Soft glow around the widget in the accent colour, 0 (off) to 1.</summary>
    public double Glow { get; set; }

    public string AccentColor { get; set; } = "#7FD1FF";

    /// <summary>Space between the edge and the content in pixels on a 1080p screen. 0 means automatic.</summary>
    public double PaddingPx { get; set; }

    // ---- settings of the data widgets (ignored by the others) ----

    /// <summary>World clock: keys from <see cref="WorldCities"/>.</summary>
    public List<string> Cities { get; set; } = new() { "london", "newyork", "tokyo" };

    /// <summary>World clock: one line per city (compact) or a bigger two-line card per city.</summary>
    public bool Compact { get; set; } = true;

    /// <summary>Sunrise and weather: a key from <see cref="WorldCities"/>, or empty to use <see cref="Latitude"/> and <see cref="Longitude"/>.</summary>
    public string PlaceKey { get; set; } = "";

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string PlaceName { get; set; } = "";

    /// <summary>Weather: show degrees Celsius (otherwise Fahrenheit).</summary>
    public bool Celsius { get; set; } = true;

    /// <summary>Countdown: the title and the target as "yyyy-MM-dd HH:mm" or "yyyy-MM-dd".</summary>
    public string CountdownTitle { get; set; } = "";
    public string CountdownTarget { get; set; } = "";

    /// <summary>Quotes: the user's own, one per line ("text | author"), whether to add the built-in set, and minutes between changes (0 = once a day).</summary>
    public string CustomQuotes { get; set; } = "";
    public bool UseBuiltInQuotes { get; set; } = true;
    public int RotateMinutes { get; set; } = 30;

    // ---- layout variant, extra data settings (added in settings version 2; older files simply use the defaults) ----

    /// <summary>The layout variant of a data widget (a key of <see cref="WidgetVariants"/>). Empty means the first variant of its kind.</summary>
    public string Variant { get; set; } = "";

    /// <summary>World clock: extra cities, one per line as "Name | Time zone id" (for example "Reykjavik | Atlantic/Reykjavik").</summary>
    public List<string> CustomCities { get; set; } = new();

    /// <summary>Parts of a widget the user switched off (keys such as "art", "progress", "humidity"; see <see cref="WidgetVariants.Parts"/>).</summary>
    public List<string> HiddenParts { get; set; } = new();

    /// <summary>Calendar: a .ics file on this PC or an https (or webcal) link to an iCalendar feed. Empty means no calendar is connected.</summary>
    public string CalendarSource { get; set; } = "";

    /// <summary>Weather and calendar: minutes between refreshes (5 to 240).</summary>
    public int RefreshMinutes { get; set; } = 20;

    /// <summary>Focus timer length in minutes.</summary>
    public int FocusMinutes { get; set; } = 25;

    /// <summary>Stopwatch and focus timer: when it was last started (UTC), or null when paused, plus the time collected before that.</summary>
    public DateTime? TimerStartedUtc { get; set; }
    public double TimerElapsedSeconds { get; set; }

    /// <summary>Countdown: for an anniversary, repeat every year.</summary>
    public bool RepeatYearly { get; set; }

    public bool IsHidden(string part) => HiddenParts.Contains(part, StringComparer.OrdinalIgnoreCase);

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    public WidgetConfig Clone()
    {
        var copy = (WidgetConfig)MemberwiseClone();
        copy.Cities = new List<string>(Cities);
        copy.CustomCities = new List<string>(CustomCities ?? new List<string>());
        copy.HiddenParts = new List<string>(HiddenParts ?? new List<string>());
        return copy;
    }

    [JsonIgnore]
    public RectF Rect => new(X, Y, W, H);

    public void SetRect(RectF r)
    {
        X = r.X;
        Y = r.Y;
        W = r.W;
        H = r.H;
    }

    /// <summary>Keeps every value inside a range the renderer can handle (hand-edited or damaged files).</summary>
    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id)) Id = NewId();
        W = Fix(W, 0.04, 1.0, 0.3);
        H = Fix(H, 0.03, 1.0, 0.15);
        X = Fix(X, 0.0, 1.0 - W, 0.04);
        Y = Fix(Y, 0.0, 1.0 - H, 0.8);
        FontSize = Fix(FontSize, 8, 400, 100);
        Opacity = Fix(Opacity, 0.05, 1.0, 1.0);
        LetterSpacing = Fix(LetterSpacing, -10, 40, 0);
        BackgroundOpacity = Fix(BackgroundOpacity, 0.0, 1.0, 0.4);
        BorderThickness = Fix(BorderThickness, 0, 12, 0);
        CornerRadius = Fix(CornerRadius, 0, 200, 0);
        GlassIntensity = Fix(GlassIntensity, 0, 1, 0.6);
        Glow = Fix(Glow, 0, 1, 0);
        PaddingPx = Fix(PaddingPx, 0, 120, 0);
        Theme = WidgetThemes.Find(Theme)?.Id ?? "";
        AccentColor = ColorText.OrDefault(AccentColor, "#7FD1FF");
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? "Segoe UI" : FontFamily;
        Cities = (Cities ?? new List<string>()).Where(k => WorldCities.Find(k) is not null).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        // Files from before layout variants: a world clock that was not compact was the "cards" layout.
        if (Kind == WidgetKind.WorldClock && string.IsNullOrEmpty(Variant)) Variant = Compact ? "list" : "cards";
        Variant = WidgetVariants.Normalize(Kind, Variant);
        CustomCities = (CustomCities ?? new List<string>()).Where(c => WorldClockMath.TryParseCustom(c, out _)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        HiddenParts = (HiddenParts ?? new List<string>()).Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim().ToLowerInvariant()).Distinct().Take(20).ToList();
        CalendarSource = (CalendarSource ?? "").Trim();
        RefreshMinutes = Math.Clamp(RefreshMinutes, 5, 240);
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 600);
        if (double.IsNaN(TimerElapsedSeconds) || TimerElapsedSeconds < 0) TimerElapsedSeconds = 0;
        PlaceKey ??= "";
        PlaceName ??= "";
        CountdownTitle ??= "";
        CountdownTarget ??= "";
        CustomQuotes ??= "";
        RotateMinutes = Math.Clamp(RotateMinutes, 0, 1440);
        if (Latitude is { } la && (double.IsNaN(la) || la < -90 || la > 90)) Latitude = null;
        if (Longitude is { } lo && (double.IsNaN(lo) || lo < -180 || lo > 180)) Longitude = null;
        if (!ClockFormatter.DateFormats.ContainsKey(DateFormat ?? "")) DateFormat = "Long";
        if (Array.IndexOf(FontWeights, FontWeight) < 0) FontWeight = "Normal";
        TextColor = ColorText.OrDefault(TextColor, "#FFFFFF");
        BackgroundColor = ColorText.OrDefault(BackgroundColor, "#000000");
        BorderColor = ColorText.OrDefault(BorderColor, "#FFFFFF");
    }

    public static readonly string[] FontWeights = { "Thin", "Light", "Normal", "SemiBold", "Bold" };

    private static double Fix(double v, double min, double max, double fallback) =>
        double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, Math.Max(min, max));
}

/// <summary>A named set of widgets (a layout profile).</summary>
internal sealed class WidgetLayout
{
    public string Id { get; set; } = WidgetConfig.NewId();
    public string Name { get; set; } = "Layout";
    public List<WidgetConfig> Widgets { get; set; } = new();

    public WidgetLayout Clone() => new()
    {
        Id = Id,
        Name = Name,
        Widgets = Widgets.Select(w => w.Clone()).ToList(),
    };
}

/// <summary>Everything the widget system saves: layouts, which layout each monitor uses, and Clean Mode. Stored in widgets.json.</summary>
internal sealed class WidgetSettings
{
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>True hides every widget on the screen saver while the video keeps playing. New installs start in Clean Mode so nothing changes until the user turns widgets on.</summary>
    public bool CleanMode { get; set; } = true;

    public string ActiveLayoutId { get; set; } = "";

    /// <summary>The theme given to widgets added from the gallery. Existing widgets are never changed by it.</summary>
    public string DefaultTheme { get; set; } = WidgetThemes.DefaultId;
    public List<WidgetLayout> Layouts { get; set; } = new();

    /// <summary>Gallery entries the user starred and the ones added most recently (preset keys, see <see cref="WidgetPreset.Key"/>).</summary>
    public List<string> Favourites { get; set; } = new();
    public List<string> Recent { get; set; } = new();

    /// <summary>Monitor key (see <see cref="MonitorKeys"/>) to layout id. Monitors that are not listed use the active layout.</summary>
    public Dictionary<string, string> MonitorLayouts { get; set; } = new();

    /// <summary>Settings that show exactly one layout on every monitor, whatever the saved ones say. Focus Mode shows its widgets this way.</summary>
    public static WidgetSettings Showing(WidgetLayout layout) => new() { CleanMode = false, Layouts = { layout }, ActiveLayoutId = layout.Id };

    public static WidgetSettings CreateDefault()
    {
        var s = new WidgetSettings { Layouts = { DefaultLayout("Default") } };
        s.ActiveLayoutId = s.Layouts[0].Id;
        return s;
    }

    public static WidgetLayout DefaultLayout(string name)
    {
        WidgetConfig clock = ClockStyles.Create(WidgetKind.Clock, ClockStyle.LargeTypography);
        WidgetConfig date = ClockStyles.Create(WidgetKind.Date, ClockStyle.Minimal);
        clock.SetRect(new RectF(0.04, 0.80, 0.30, 0.16));
        date.SetRect(new RectF(0.04, 0.74, 0.30, 0.06));
        clock.ZIndex = 1;
        date.ZIndex = 2;
        return new WidgetLayout { Name = name, Widgets = { clock, date } };
    }

    [JsonIgnore]
    public WidgetLayout ActiveLayout => Layouts.FirstOrDefault(l => l.Id == ActiveLayoutId) ?? Layouts[0];

    public WidgetLayout LayoutFor(string? monitorKey)
    {
        if (monitorKey is not null
            && MonitorLayouts.TryGetValue(monitorKey, out string? id)
            && Layouts.FirstOrDefault(l => l.Id == id) is { } mapped)
        {
            return mapped;
        }

        return ActiveLayout;
    }

    /// <summary>The widgets to draw on a monitor: nothing in Clean Mode, otherwise the visible widgets of its layout, back to front.</summary>
    public IReadOnlyList<WidgetConfig> EffectiveWidgets(string? monitorKey)
    {
        if (CleanMode) return Array.Empty<WidgetConfig>();
        return LayoutFor(monitorKey).Widgets.Where(w => w.Visible).OrderBy(w => w.ZIndex).ToList();
    }

    /// <summary>Upgrades older files and repairs values. Never discards layouts.</summary>
    public void Normalize()
    {
        Layouts ??= new List<WidgetLayout>();
        MonitorLayouts ??= new Dictionary<string, string>();
        DefaultTheme = WidgetThemes.Find(DefaultTheme)?.Id ?? WidgetThemes.DefaultId;
        Favourites = (Favourites ?? new List<string>()).Distinct().Take(100).ToList();
        Recent = (Recent ?? new List<string>()).Distinct().Take(8).ToList();

        // Migrations, one step per version. Version 1 files have no variants, custom cities or timer state; those fields take
        // their defaults when the file is read, so version 2 only needs the version number raised. No layout or widget is touched.
        if (Version < 1) Version = 1;
        if (Version < 2) Version = 2;

        var seen = new HashSet<string>();
        foreach (WidgetLayout layout in Layouts)
        {
            if (string.IsNullOrWhiteSpace(layout.Id) || !seen.Add(layout.Id))
            {
                layout.Id = WidgetConfig.NewId();
                seen.Add(layout.Id);
            }

            if (string.IsNullOrWhiteSpace(layout.Name)) layout.Name = "Layout";
            layout.Widgets ??= new List<WidgetConfig>();
            var ids = new HashSet<string>();
            foreach (WidgetConfig w in layout.Widgets)
            {
                w.Normalize();
                if (!ids.Add(w.Id)) w.Id = WidgetConfig.NewId();
            }
        }

        if (Layouts.Count == 0) Layouts.Add(DefaultLayout("Default"));
        if (Layouts.All(l => l.Id != ActiveLayoutId)) ActiveLayoutId = Layouts[0].Id;
        foreach (string key in MonitorLayouts.Where(kv => Layouts.All(l => l.Id != kv.Value)).Select(kv => kv.Key).ToList())
        {
            MonitorLayouts.Remove(key);
        }
    }
}

/// <summary>A rectangle in screen fractions. Kept independent of WPF so the layout logic is easy to test.</summary>
internal readonly record struct RectF(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public bool Contains(double px, double py) => px >= X && px <= Right && py >= Y && py <= Bottom;
}

internal static class ColorText
{
    /// <summary>Returns the text when it is #RRGGBB or #AARRGGBB, otherwise the fallback.</summary>
    public static string OrDefault(string? text, string fallback) => TryParse(text, out _, out _, out _, out _) ? text!.Trim().ToUpperInvariant() : fallback;

    public static bool TryParse(string? text, out byte a, out byte r, out byte g, out byte b)
    {
        a = 255; r = g = b = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim().TrimStart('#');
        if (t.Length != 6 && t.Length != 8) return false;
        if (!uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint v)) return false;
        if (t.Length == 8) a = (byte)(v >> 24);
        r = (byte)(v >> 16);
        g = (byte)(v >> 8);
        b = (byte)v;
        return true;
    }
}
