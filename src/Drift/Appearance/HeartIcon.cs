using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Drift.Appearance;

internal sealed record HeartStyle(string Key, string Name, string Filled, string Outline);

/// <summary>The Favourites icon: the available shapes, and one routine that styles a TextBlock from the saved settings, so every place looks the same.</summary>
internal static class HeartIcon
{
    public static readonly IReadOnlyList<HeartStyle> Styles = new[]
    {
        new HeartStyle("heart", "Heart", "♥", "♡"),
        new HeartStyle("star", "Star", "★", "☆"),
        new HeartStyle("diamond", "Diamond", "◆", "◇"),
        new HeartStyle("circle", "Dot", "●", "○"),
        new HeartStyle("note", "Music note", "♫", "♪"),
    };

    public const string CustomKey = "custom";

    public static bool IsKnownStyle(string? key) => key == CustomKey || Styles.Any(s => s.Key == key);

    public static HeartStyle Find(string? key) => Styles.FirstOrDefault(s => s.Key == key) ?? Styles[0];

    /// <summary>The first visible symbol the user typed (an emoji counts as one), or "".</summary>
    public static string CleanGlyph(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string t = text.Trim();
        var e = StringInfo.GetTextElementEnumerator(t);
        return e.MoveNext() ? (string)e.Current : "";
    }

    public static string Glyph(HeartSettings s, bool on)
    {
        if (s.Style == CustomKey && s.CustomGlyph.Length > 0) return s.CustomGlyph;
        HeartStyle style = Find(s.Style);
        return on ? style.Filled : style.Outline;
    }

    /// <summary>The foreground colour: the active colour when on, else the inactive colour, else the fallback (the surrounding text colour).</summary>
    public static Brush Colour(HeartSettings s, bool on, Brush inactiveFallback)
    {
        if (on) return ColorPalette.Brush(ColorPalette.Parse(s.ActiveColor, HeartSettings.DefaultActive));
        return ColorPalette.TryParse(s.InactiveColor, out Color c) ? ColorPalette.Brush(c) : inactiveFallback;
    }

    /// <summary>Styles the text block. <paramref name="baseSize"/> is the size the host layout was designed for.</summary>
    public static void Apply(TextBlock t, HeartSettings s, bool on, Brush inactiveFallback, double baseSize)
    {
        string glyph = Glyph(s, on);
        if (t.Text != glyph) t.Text = glyph;
        t.FontFamily = new FontFamily(s.Style == CustomKey ? "Segoe UI Emoji, Segoe UI Symbol" : "Segoe UI Symbol");
        t.FontSize = baseSize * s.Size * (on && s.Pop ? 1.12 : 1.0);
        t.Foreground = Colour(s, on, inactiveFallback);
        t.Effect = on && s.Glow ? new DropShadowEffect { Color = ColorPalette.Parse(s.ActiveColor, HeartSettings.DefaultActive), BlurRadius = 12, ShadowDepth = 0, Opacity = 0.85 } : null;
    }

    /// <summary>The size of the square button that holds the icon, so a larger icon is never clipped.</summary>
    public static double ButtonSide(double baseSide, HeartSettings s) => Math.Round(baseSide * Math.Max(1.0, s.Size));
}
