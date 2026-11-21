using System.Windows;
using System.Windows.Media;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// How the lyrics text looks. Every value has a safe range and falls back to the automatic look (the colours and fonts of the Island's theme)
/// when empty or invalid, so a hand-edited file can never make the lyrics unreadable or crash the Island.
/// </summary>
internal sealed class LyricsStyle
{
    public const double MinSize = 10, MaxSize = 40, MinSpacing = 1.0, MaxSpacing = 2.4, MaxPanelOpacity = 0.7;
    public const int MaxContext = 4;

    /// <summary>Font for Latin / Devanagari / Gurmukhi lyrics; empty = Segoe UI.</summary>
    public string Font { get; set; } = "";

    /// <summary>Font for Urdu (right-to-left) lyrics; empty = Urdu Typesetting / Noto Nastaliq Urdu.</summary>
    public string UrduFont { get; set; } = "";

    /// <summary>Size of the line being sung, in points. The lines around it are 80% of this.</summary>
    public double Size { get; set; } = 15;

    /// <summary>light, normal, semibold or bold (the line being sung; the others are always normal).</summary>
    public string Weight { get; set; } = "semibold";

    public bool Italic { get; set; }

    /// <summary>left, center or right.</summary>
    public string Align { get; set; } = "center";

    /// <summary>Line height as a multiple of the font size.</summary>
    public double LineSpacing { get; set; } = 1.45;

    /// <summary>Colour of the line being sung (#RRGGBB); empty = the Island's text colour.</summary>
    public string Color { get; set; } = "";

    /// <summary>Colour of the surrounding lines; empty = the Island's dimmed text colour.</summary>
    public string OtherColor { get; set; } = "";

    /// <summary>How strongly the surrounding lines show (0.2 to 1).</summary>
    public double OtherOpacity { get; set; } = 1;

    /// <summary>Lines shown before and after the current one (0 to 4).</summary>
    public int ContextLines { get; set; } = 1;

    /// <summary>A soft shadow behind the text, for lyrics on busy artwork colours.</summary>
    public bool Shadow { get; set; }

    /// <summary>Fade the line in when it changes.</summary>
    public bool Animate { get; set; } = true;

    /// <summary>How visible the panel behind the lyrics is (0 = none).</summary>
    public double PanelOpacity { get; set; } = 0.15;

    public void Normalize()
    {
        Font = (Font ?? "").Trim();
        UrduFont = (UrduFont ?? "").Trim();
        Size = Clamped(Size, MinSize, MaxSize, 15);
        Weight = Weight is "light" or "normal" or "semibold" or "bold" ? Weight : "semibold";
        Align = Align is "left" or "right" ? Align : "center";
        LineSpacing = Clamped(LineSpacing, MinSpacing, MaxSpacing, 1.45);
        Color = (Color ?? "").Trim().Length == 0 ? "" : ColorMath.Normalize(Color, "");
        OtherColor = (OtherColor ?? "").Trim().Length == 0 ? "" : ColorMath.Normalize(OtherColor, "");
        OtherOpacity = Clamped(OtherOpacity, 0.2, 1, 1);
        ContextLines = Math.Clamp(ContextLines, 0, MaxContext);
        PanelOpacity = Clamped(PanelOpacity, 0, MaxPanelOpacity, 0.15);
    }

    private static double Clamped(double v, double min, double max, double fallback) => double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, max);

    public FontWeight WeightValue => Weight switch { "light" => FontWeights.Light, "normal" => FontWeights.Normal, "bold" => FontWeights.Bold, _ => FontWeights.SemiBold };

    public FontStyle StyleValue => Italic ? FontStyles.Italic : FontStyles.Normal;

    public TextAlignment AlignValue => Align == "left" ? TextAlignment.Left : Align == "right" ? TextAlignment.Right : TextAlignment.Center;

    /// <summary>The user's colour, or <paramref name="fallback"/> (the theme's) when none is set or it is not a colour.</summary>
    public static Brush Pick(string hex, Brush fallback) => hex.Length > 0 && ColorMath.TryParse(hex, out System.Windows.Media.Color c) ? Frozen(c) : fallback;

    private static Brush Frozen(System.Windows.Media.Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public LyricsStyle Copy() => (LyricsStyle)MemberwiseClone();

    public bool SameAs(LyricsStyle o) =>
        Font == o.Font && UrduFont == o.UrduFont && Size == o.Size && Weight == o.Weight && Italic == o.Italic && Align == o.Align && LineSpacing == o.LineSpacing
        && Color == o.Color && OtherColor == o.OtherColor && OtherOpacity == o.OtherOpacity && ContextLines == o.ContextLines && Shadow == o.Shadow
        && Animate == o.Animate && PanelOpacity == o.PanelOpacity;
}

/// <summary>Resolves the Island's custom sizes (0 means "the preset's own size").</summary>
internal static class IslandSizes
{
    public const double MinExpandedWidth = 300, MaxExpandedWidth = 760, MinCompactWidth = 200, MaxCompactWidth = 560;
    public const double MinLyricsHeight = 60, MaxLyricsHeight = 420, DefaultLyricsHeight = 100, MaxCompactExtra = 40;

    public static double ExpandedWidth(IslandSettings s, IslandPreset p) =>
        s.ExpandedWidth > 0 ? Math.Clamp(s.ExpandedWidth, MinExpandedWidth, MaxExpandedWidth) : DefaultExpandedWidth(p);

    public static double DefaultExpandedWidth(IslandPreset p) => p.Layout == IslandPreset.Card ? 352 : 376;

    public static double CompactWidth(IslandSettings s, IslandPreset p) =>
        s.CompactWidth > 0 ? Math.Clamp(s.CompactWidth, MinCompactWidth, MaxCompactWidth) : DefaultCompactWidth(p);

    public static double DefaultCompactWidth(IslandPreset p) => p.Layout == IslandPreset.Bar ? 360 : p.Layout == IslandPreset.Card ? 300 : 262;
}
