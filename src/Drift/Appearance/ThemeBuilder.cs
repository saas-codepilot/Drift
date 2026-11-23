using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Drift.Appearance;

/// <summary>
/// Turns the six theme colours (plus transparency and glow) into the application's resource keys, the same keys Dark.xaml and Light.xaml define,
/// so every window, button, card and dialog that reads them with DynamicResource follows the theme. Pure: it only builds values.
/// </summary>
internal static class ThemeBuilder
{
    /// <summary>True when the theme is dark enough that the Dark base dictionary (white-ish glass details) fits it.</summary>
    public static bool IsDark(ThemeColors c) => ColorPalette.Luminance(ColorPalette.Parse(c.Background, "#12141B")) < 0.35;

    public static IReadOnlyDictionary<string, object> Build(ThemeColors colors)
    {
        ThemeColors c = colors.Clone();
        c.Normalize();
        Color accent = ColorPalette.Parse(c.Accent, "#6CB1FF"), bg = ColorPalette.Parse(c.Background, "#12141B"), surface = ColorPalette.Parse(c.Surface, "#232734");
        Color text = ColorPalette.Parse(c.Text, "#F5F6F9"), border = ColorPalette.Parse(c.Border, "#3A3F4F"), hl = ColorPalette.Parse(c.Highlight, "#8EC4FF");
        bool dark = IsDark(c);
        double o = c.SurfaceOpacity, glow = c.GlowStrength;
        Color shade = dark ? Colors.Black : Colors.White;
        Color muted = ColorPalette.Mix(text, bg, 0.30), subtle = ColorPalette.Mix(text, bg, 0.50);

        var d = new Dictionary<string, object>
        {
            ["WindowBg"] = Grad(ColorPalette.Mix(bg, dark ? Colors.White : Colors.Black, dark ? 0.04 : 0.02), ColorPalette.Mix(bg, shade, 0.25)),
            ["GlowA"] = Radial(accent, 0.48 * glow),
            ["GlowB"] = Radial(ColorPalette.FromHsv(ColorPalette.ToHsv(accent).H + 40, Math.Min(1, ColorPalette.ToHsv(accent).S), ColorPalette.ToHsv(accent).V), 0.44 * glow),
            ["GlowC"] = Radial(hl, 0.32 * glow),

            ["GlassFill"] = Grad(Fade(ColorPalette.Lighten(surface, dark ? 0.05 : 0), o * 0.96), Fade(surface, o * 0.84)),
            ["CardGlassFill"] = Grad(Fade(ColorPalette.Lighten(surface, dark ? 0.08 : 0), o), Fade(surface, o * 0.88)),
            ["CardBrush"] = Grad(Fade(ColorPalette.Lighten(surface, dark ? 0.08 : 0), o), Fade(surface, o * 0.88)),
            ["Panel"] = Solid(surface),
            ["Raised"] = Solid(ColorPalette.WithAlpha(text, dark ? 0.17 : 0.07)),
            ["PopupBg"] = Solid(ColorPalette.WithAlpha(ColorPalette.Mix(surface, bg, 0.2), Math.Max(0.9, o))),
            ["ToolTipBg"] = Solid(ColorPalette.WithAlpha(ColorPalette.Mix(surface, text, 0.06), 0.95)),
            ["InputBg"] = Solid(ColorPalette.WithAlpha(ColorPalette.Mix(bg, shade, dark ? 0.4 : 0.0), dark ? 0.6 : 0.85)),
            ["CheckBg"] = Solid(ColorPalette.WithAlpha(ColorPalette.Mix(bg, shade, 0.4), 0.55)),
            ["CheckBorder"] = Solid(subtle),
            ["ThumbBg"] = Solid(ColorPalette.Mix(bg, Colors.Black, 0.5)),

            ["Line"] = Solid(ColorPalette.WithAlpha(border, 0.85)),
            ["ButtonBorder"] = Solid(ColorPalette.WithAlpha(border, 0.9)),
            ["CardBorder"] = Solid(ColorPalette.WithAlpha(border, 0.8)),
            ["CardBorderHover"] = Solid(ColorPalette.Mix(border, text, 0.5)),
            ["InputRim"] = Grad(ColorPalette.WithAlpha(border, 0.5), ColorPalette.WithAlpha(border, 0.95)),
            ["ButtonRim"] = Grad(ColorPalette.Mix(border, text, 0.45), ColorPalette.WithAlpha(border, 0.7)),
            ["ButtonFill"] = Grad(ColorPalette.WithAlpha(text, dark ? 0.26 : 0.10), ColorPalette.WithAlpha(text, dark ? 0.10 : 0.03)),
            ["HoverFill"] = Solid(ColorPalette.WithAlpha(text, 0.12)),
            ["PressFill"] = Solid(ColorPalette.WithAlpha(text, 0.19)),
            ["ScrollThumb"] = Solid(ColorPalette.WithAlpha(text, 0.27)),
            ["ScrollThumbHover"] = Solid(ColorPalette.WithAlpha(text, 0.4)),

            ["Text"] = Solid(text),
            ["Muted"] = Solid(muted),
            ["Subtle"] = Solid(subtle),

            ["Accent"] = Solid(accent),
            ["AccentFill"] = Grad(ColorPalette.Lighten(accent, 0.16), accent, ColorPalette.Darken(accent, 0.22)),
            ["AccentText"] = Solid(ColorPalette.ReadableOn(accent)),
            ["AccentSoft"] = Solid(ColorPalette.Mix(accent, bg, 0.72)),

            ["SelectionRim"] = Grad(ColorPalette.Lighten(hl, 0.25), hl),
            ["SelectedFill"] = Solid(ColorPalette.WithAlpha(hl, 0.22)),
            ["SelectedBorder"] = Solid(ColorPalette.WithAlpha(hl, 0.55)),
            ["NavSelectedFill"] = Grad(ColorPalette.WithAlpha(hl, 0.48), ColorPalette.WithAlpha(accent, 0.30)),
            ["NavSelectedRim"] = Solid(ColorPalette.WithAlpha(ColorPalette.Lighten(hl, 0.3), 0.55)),
            ["SegmentActive"] = Grad(ColorPalette.Mix(surface, text, 0.32), ColorPalette.Mix(surface, text, 0.16)),
            ["SegmentBorder"] = Solid(ColorPalette.WithAlpha(border, 0.9)),
            ["GlassShadowSelected"] = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Opacity = 0.6, Color = accent },
        };
        return d;
    }

    private static SolidColorBrush Solid(Color c) => ColorPalette.Brush(c);

    private static Color Fade(Color c, double alpha) => ColorPalette.WithAlpha(c, alpha);

    private static LinearGradientBrush Grad(params Color[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        for (int i = 0; i < stops.Length; i++) b.GradientStops.Add(new GradientStop(stops[i], stops.Length == 1 ? 0 : (double)i / (stops.Length - 1)));
        b.Freeze();
        return b;
    }

    private static RadialGradientBrush Radial(Color c, double alpha)
    {
        alpha = Math.Clamp(alpha, 0, 1);
        var b = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
        b.GradientStops.Add(new GradientStop(ColorPalette.WithAlpha(c, alpha), 0));
        b.GradientStops.Add(new GradientStop(ColorPalette.WithAlpha(c, alpha * 0.45), 0.5));
        b.GradientStops.Add(new GradientStop(ColorPalette.WithAlpha(c, 0), 1));
        b.Freeze();
        return b;
    }
}
