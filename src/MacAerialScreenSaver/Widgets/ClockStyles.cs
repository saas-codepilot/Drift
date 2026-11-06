namespace MacAerialScreenSaver.Widgets;

/// <summary>Starting values for each clock style. They are presets: every value can be changed afterwards.</summary>
internal static class ClockStyles
{
    public static readonly ClockStyle[] All =
    {
        ClockStyle.Digital, ClockStyle.Minimal, ClockStyle.LargeTypography, ClockStyle.Analog,
        ClockStyle.Flip, ClockStyle.Luxury, ClockStyle.Compact,
    };

    public static string Name(ClockStyle style) => style switch
    {
        ClockStyle.LargeTypography => "Large typography",
        ClockStyle.Analog => "Analog",
        ClockStyle.Flip => "Flip",
        ClockStyle.Luxury => "Elegant luxury",
        _ => style.ToString(),
    };

    public static string Name(WidgetKind kind, ClockStyle style) => kind == WidgetKind.Date ? "Date" : Name(style);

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
            return w;
        }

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
            default: // LargeTypography
                w.FontFamily = "Segoe UI Light";
                w.FontSize = 140;
                w.FontWeight = "Light";
                w.SetRect(new RectF(0.04, 0.78, 0.34, 0.18));
                break;
        }

        return w;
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
