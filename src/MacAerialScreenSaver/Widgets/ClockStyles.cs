namespace MacAerialScreenSaver.Widgets;

/// <summary>Starting values for each clock style. They are presets: every value can be changed afterwards.</summary>
internal static class ClockStyles
{
    public static readonly ClockStyle[] All =
    {
        ClockStyle.Digital, ClockStyle.Minimal, ClockStyle.LargeTypography, ClockStyle.Analog,
        ClockStyle.Flip, ClockStyle.Luxury, ClockStyle.Compact, ClockStyle.Neon, ClockStyle.Terminal, ClockStyle.Typewriter,
        ClockStyle.Handwritten, ClockStyle.Stacked, ClockStyle.Words, ClockStyle.Binary, ClockStyle.Tiles,
        ClockStyle.AnalogMinimal, ClockStyle.AnalogRoman, ClockStyle.AnalogModern,
    };

    public static string Name(ClockStyle style) => style switch
    {
        ClockStyle.LargeTypography => "Large typography",
        ClockStyle.Analog => "Analog",
        ClockStyle.Flip => "Flip",
        ClockStyle.Luxury => "Elegant luxury",
        ClockStyle.Neon => "Neon glow",
        ClockStyle.Terminal => "Terminal",
        ClockStyle.Typewriter => "Typewriter",
        ClockStyle.Handwritten => "Handwritten",
        ClockStyle.Stacked => "Stacked",
        ClockStyle.Words => "Words",
        ClockStyle.Binary => "Binary dots",
        ClockStyle.Tiles => "Colour tiles",
        ClockStyle.AnalogMinimal => "Minimal analog",
        ClockStyle.AnalogRoman => "Roman analog",
        ClockStyle.AnalogModern => "Modern analog",
        _ => style.ToString(),
    };

    public static string Name(WidgetKind kind, ClockStyle style) => kind switch
    {
        WidgetKind.Date => style == ClockStyle.Stacked ? "Date, big day" : "Date",
        WidgetKind.WorldClock => "World clock",
        WidgetKind.Countdown => "Countdown",
        WidgetKind.Quote => "Quote",
        WidgetKind.Sunrise => "Sunrise and sunset",
        WidgetKind.SystemMonitor => "System monitor",
        WidgetKind.Weather => "Weather",
        WidgetKind.Calendar => "Calendar",
        WidgetKind.Music => "Music",
        WidgetKind.Stopwatch => "Stopwatch",
        WidgetKind.FocusTimer => "Focus timer",
        _ => Name(style),
    };

    /// <summary>True for the analog faces (they scale with their rectangle).</summary>
    public static bool IsAnalog(ClockStyle s) => s is ClockStyle.Analog or ClockStyle.AnalogMinimal or ClockStyle.AnalogRoman or ClockStyle.AnalogModern;

    /// <summary>A new widget with the style's font, size, colours and a sensible default size on a 16:9 screen.</summary>
    public static WidgetConfig Create(WidgetKind kind, ClockStyle style)
    {
        var w = new WidgetConfig { Kind = kind, Style = style, Alignment = WidgetAlign.Left };

        if (kind == WidgetKind.Date)
        {
            w.FontFamily = "Segoe UI";
            w.FontSize = 34;
            w.FontWeight = "Light";
            w.Style = style;
            w.SetRect(new RectF(0.04, 0.72, 0.30, 0.06));
            if (style == ClockStyle.Stacked)
            {
                w.FontSize = 150;
                w.FontWeight = "SemiBold";
                w.Alignment = WidgetAlign.Center;
                w.SetRect(new RectF(0.04, 0.58, 0.12, 0.26));
            }

            return w;
        }

        if (kind != WidgetKind.Clock) return CreateData(kind);

        switch (style)
        {
            case ClockStyle.Digital:
                w.FontFamily = "Segoe UI";
                w.FontSize = 90;
                w.FontWeight = "SemiBold";
                w.ShowSeconds = true;
                w.SetRect(new RectF(0.04, 0.78, 0.32, 0.14));
                break;
            case ClockStyle.Minimal:
                w.FontFamily = "Segoe UI";
                w.FontSize = 60;
                w.FontWeight = "Light";
                w.SetRect(new RectF(0.04, 0.82, 0.22, 0.10));
                break;
            case ClockStyle.Analog:
                w.FontFamily = "Segoe UI";
                w.FontSize = 28;
                w.FontWeight = "Light";
                w.ShowSeconds = true;
                w.SetRect(new RectF(0.04, 0.62, 0.14, 0.25));
                break;
            case ClockStyle.Flip:
                w.FontFamily = "Segoe UI";
                w.FontSize = 96;
                w.FontWeight = "Bold";
                w.Alignment = WidgetAlign.Center;
                w.SetRect(new RectF(0.04, 0.70, 0.30, 0.20));
                break;
            case ClockStyle.Luxury:
                w.FontFamily = "Georgia";
                w.FontSize = 84;
                w.FontWeight = "Normal";
                w.TextColor = "#E8D5A3";
                w.LetterSpacing = 6;
                w.ShowDate = true;
                w.SetRect(new RectF(0.04, 0.72, 0.34, 0.20));
                break;
            case ClockStyle.Compact:
                w.FontFamily = "Segoe UI";
                w.FontSize = 36;
                w.FontWeight = "SemiBold";
                w.ShowDate = true;
                w.SetRect(new RectF(0.04, 0.90, 0.30, 0.05));
                break;
            case ClockStyle.Neon:
                w.FontFamily = "Segoe UI";
                w.FontSize = 100;
                w.FontWeight = "Light";
                w.TextColor = "#39F5FF";
                w.LetterSpacing = 4;
                w.SetRect(new RectF(0.04, 0.78, 0.34, 0.16));
                break;
            case ClockStyle.Terminal:
                w.FontFamily = "Consolas";
                w.FontSize = 80;
                w.FontWeight = "Bold";
                w.TextColor = "#7CFF7C";
                w.ShowSeconds = true;
                w.SetRect(new RectF(0.04, 0.80, 0.32, 0.12));
                break;
            case ClockStyle.Typewriter:
                w.FontFamily = "Courier New";
                w.FontSize = 80;
                w.FontWeight = "Normal";
                w.TextColor = "#F2E8CF";
                w.ShowDate = true;
                w.SetRect(new RectF(0.04, 0.76, 0.36, 0.17));
                break;
            case ClockStyle.Handwritten:
                w.FontFamily = "Segoe Script";
                w.FontSize = 90;
                w.FontWeight = "Normal";
                w.ShowDate = true;
                w.SetRect(new RectF(0.04, 0.72, 0.34, 0.21));
                break;
            case ClockStyle.Stacked:
                w.FontFamily = "Segoe UI";
                w.FontSize = 170;
                w.FontWeight = "Bold";
                w.Alignment = WidgetAlign.Center;
                w.SetRect(new RectF(0.04, 0.45, 0.14, 0.45));
                break;
            case ClockStyle.Words:
                w.FontFamily = "Segoe UI";
                w.FontSize = 54;
                w.FontWeight = "Light";
                w.SetRect(new RectF(0.04, 0.84, 0.40, 0.09));
                break;
            case ClockStyle.Binary:
                w.FontFamily = "Segoe UI";
                w.FontSize = 40;
                w.FontWeight = "Normal";
                w.ShowSeconds = true;
                w.SetRect(new RectF(0.04, 0.68, 0.16, 0.24));
                break;
            case ClockStyle.Tiles:
                w.FontFamily = "Segoe UI";
                w.FontSize = 96;
                w.FontWeight = "Bold";
                w.Alignment = WidgetAlign.Center;
                w.BackgroundColor = "#1F6F8B";
                w.SetRect(new RectF(0.04, 0.70, 0.30, 0.20));
                break;
            case ClockStyle.AnalogMinimal:
                w.FontFamily = "Segoe UI";
                w.FontSize = 28;
                w.FontWeight = "Light";
                w.SetRect(new RectF(0.04, 0.62, 0.14, 0.25));
                break;
            case ClockStyle.AnalogRoman:
                w.FontFamily = "Georgia";
                w.FontSize = 28;
                w.FontWeight = "Normal";
                w.TextColor = "#E8D5A3";
                w.ShowSeconds = true;
                w.SetRect(new RectF(0.04, 0.60, 0.15, 0.27));
                break;
            case ClockStyle.AnalogModern:
                w.FontFamily = "Segoe UI";
                w.FontSize = 28;
                w.FontWeight = "SemiBold";
                w.ShowSeconds = true;
                w.BackgroundColor = "#FF5A4F";
                w.SetRect(new RectF(0.04, 0.60, 0.15, 0.27));
                break;
            default: // LargeTypography
                w.FontFamily = "Segoe UI Light";
                w.FontSize = 140;
                w.FontWeight = "Light";
                w.SetRect(new RectF(0.04, 0.78, 0.34, 0.18));
                break;
        }

        return w;
    }

    /// <summary>Starting values for the widgets that show data (world clock, countdown, quote, sunrise, system monitor, weather, calendar).</summary>
    private static WidgetConfig CreateData(WidgetKind kind)
    {
        var w = new WidgetConfig { Kind = kind, Style = ClockStyle.Minimal, Alignment = WidgetAlign.Left, FontFamily = "Segoe UI", FontWeight = "Light", Background = WidgetBackground.Glass };
        City? local = WorldCities.GuessLocal();
        switch (kind)
        {
            case WidgetKind.WorldClock:
                w.FontSize = 34;
                w.Cities = new[] { local?.Key, "london", "newyork", "tokyo" }.Where(k => k is not null).Select(k => k!).Distinct().Take(4).ToList();
                w.SetRect(new RectF(0.04, 0.50, 0.20, 0.20));
                break;
            case WidgetKind.Countdown:
                w.FontSize = 48;
                w.CountdownTitle = "New Year";
                w.CountdownTarget = new DateTime(DateTime.Now.Year + 1, 1, 1).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                w.SetRect(new RectF(0.04, 0.50, 0.24, 0.16));
                break;
            case WidgetKind.Quote:
                w.FontFamily = "Georgia";
                w.FontSize = 36;
                w.FontWeight = "Normal";
                w.Italic = true;
                w.SetRect(new RectF(0.04, 0.38, 0.40, 0.18));
                break;
            case WidgetKind.Sunrise:
                w.FontSize = 30;
                w.PlaceKey = local?.Key ?? "";
                w.SetRect(new RectF(0.04, 0.34, 0.22, 0.20));
                break;
            case WidgetKind.SystemMonitor:
                w.FontFamily = "Consolas";
                w.FontSize = 26;
                w.FontWeight = "Normal";
                w.SetRect(new RectF(0.78, 0.05, 0.18, 0.22));
                break;
            case WidgetKind.Weather:
                w.FontSize = 54;
                w.PlaceKey = local?.Key ?? "";
                w.SetRect(new RectF(0.78, 0.05, 0.18, 0.18));
                break;
            case WidgetKind.Music:
                w.FontSize = 40;
                w.FontWeight = "Normal";
                w.SetRect(new RectF(0.04, 0.60, 0.13, 0.32));
                break;
            case WidgetKind.Stopwatch:
                w.FontSize = 90;
                w.SetRect(new RectF(0.04, 0.40, 0.18, 0.16));
                break;
            case WidgetKind.FocusTimer:
                w.FontSize = 50;
                w.SetRect(new RectF(0.04, 0.40, 0.10, 0.24));
                break;
            default: // Calendar
                w.FontSize = 24;
                w.FontWeight = "Normal";
                w.Alignment = WidgetAlign.Center;
                w.SetRect(new RectF(0.78, 0.30, 0.20, 0.42));
                break;
        }

        w.Variant = WidgetVariants.Normalize(kind, "");
        return w;
    }

    /// <summary>The size a layout variant is designed for: width and height as screen fractions and the base font size. Null for kinds without variants.</summary>
    public static (double W, double H, double FontSize)? VariantLayout(WidgetKind kind, string variant) => (kind, variant) switch
    {
        (WidgetKind.Weather, "standard") => (0.18, 0.20, 54),
        (WidgetKind.Weather, "compact") => (0.16, 0.10, 44),
        (WidgetKind.Weather, "expanded") => (0.24, 0.46, 40),
        (WidgetKind.Weather, "tiles") => (0.30, 0.26, 40),
        (WidgetKind.Calendar, "month") => (0.20, 0.42, 24),
        (WidgetKind.Calendar, "week") => (0.26, 0.22, 26),
        (WidgetKind.Calendar, "agenda") => (0.22, 0.36, 34),
        (WidgetKind.Calendar, "next") => (0.26, 0.18, 40),
        (WidgetKind.Music, "card") => (0.13, 0.32, 40),
        (WidgetKind.Music, "compact") => (0.17, 0.10, 40),
        (WidgetKind.Music, "minimal") => (0.20, 0.12, 40),
        (WidgetKind.WorldClock, "list") => (0.22, 0.22, 34),
        (WidgetKind.WorldClock, "cards") => (0.26, 0.30, 34),
        (WidgetKind.WorldClock, "timeline") => (0.26, 0.28, 30),
        (WidgetKind.SystemMonitor, "detailed") => (0.22, 0.24, 26),
        (WidgetKind.SystemMonitor, "compact") => (0.30, 0.12, 30),
        (WidgetKind.SystemMonitor, "graph") => (0.20, 0.36, 30),
        (WidgetKind.Sunrise, "standard") => (0.22, 0.28, 30),
        (WidgetKind.Sunrise, "arc") => (0.20, 0.24, 30),
        (WidgetKind.Sunrise, "minimal") => (0.16, 0.14, 50),
        (WidgetKind.Countdown, "standard") => (0.24, 0.16, 48),
        (WidgetKind.Countdown, "days") => (0.20, 0.20, 48),
        (WidgetKind.Countdown, "anniversary") => (0.24, 0.18, 48),
        (WidgetKind.Quote, "standard") => (0.40, 0.18, 36),
        (WidgetKind.Quote, "large") => (0.36, 0.26, 36),
        (WidgetKind.Stopwatch, "digital") => (0.18, 0.16, 90),
        (WidgetKind.Stopwatch, "minimal") => (0.16, 0.12, 90),
        (WidgetKind.FocusTimer, "ring") => (0.10, 0.24, 50),
        (WidgetKind.FocusTimer, "digital") => (0.18, 0.16, 50),
        _ => null,
    };

    /// <summary>Switches a widget to another layout variant: its size and font size become the ones the variant is designed for. Position, theme, colours and data settings are kept.</summary>
    public static void ApplyVariant(WidgetConfig w, string variant)
    {
        w.Variant = WidgetVariants.Normalize(w.Kind, variant);
        if (VariantLayout(w.Kind, w.Variant) is not { } v) return;
        w.FontSize = v.FontSize;
        w.SetRect(LayoutMath.Clamp(new RectF(w.X, w.Y, v.W, v.H)));
        if (w.Kind == WidgetKind.WorldClock) w.Compact = w.Variant == "list";
    }

    /// <summary>Switches an existing widget to another style, replacing its look but keeping position, size, visibility and layering.</summary>
    public static void ChangeStyle(WidgetConfig w, ClockStyle style)
    {
        WidgetConfig fresh = Create(w.Kind, style);
        RectF rect = w.Rect;
        string id = w.Id;
        bool visible = w.Visible;
        int z = w.ZIndex;
        bool use24 = w.Use24Hour;
        string dateFormat = w.DateFormat;
        WidgetAnchor anchor = w.Anchor;
        CopyLook(fresh, w);
        w.Id = id;
        w.Visible = visible;
        w.ZIndex = z;
        w.Use24Hour = use24;
        w.DateFormat = dateFormat;
        w.Anchor = anchor;
        w.SetRect(rect);
        if (w.Theme.Length > 0) WidgetThemes.Apply(w, w.Theme); // keep the theme look when only the clock style changes
    }

    private static void CopyLook(WidgetConfig from, WidgetConfig to)
    {
        to.Style = from.Style;
        to.FontFamily = from.FontFamily;
        to.FontSize = from.FontSize;
        to.FontWeight = from.FontWeight;
        to.Italic = from.Italic;
        to.TextColor = from.TextColor;
        to.Opacity = from.Opacity;
        to.LetterSpacing = from.LetterSpacing;
        to.Alignment = from.Alignment;
        to.Shadow = from.Shadow;
        to.ShowSeconds = from.ShowSeconds;
        to.ShowWeekday = from.ShowWeekday;
        to.ShowDate = from.ShowDate;
        to.Background = from.Background;
        to.BackgroundColor = from.BackgroundColor;
        to.BackgroundOpacity = from.BackgroundOpacity;
        to.BorderThickness = from.BorderThickness;
        to.BorderColor = from.BorderColor;
        to.CornerRadius = from.CornerRadius;
        to.Animation = from.Animation;
    }
}
