using System.Windows.Media;

namespace Drift.Appearance;

/// <summary>A named set of ready-made colours shown in the colour picker.</summary>
internal sealed record PaletteSet(string Name, IReadOnlyList<string> Colors);

/// <summary>
/// Drift's one colour toolbox: parsing and formatting of HEX / RGB, HSV conversion for the picker, mixing and contrast helpers for theme building,
/// and the preset palettes every colour picker offers. Nothing here depends on a window, so it is unit-testable.
/// </summary>
internal static class ColorPalette
{
    public static readonly IReadOnlyList<PaletteSet> Presets = new[]
    {
        new PaletteSet("Drift", new[] { "#6CB1FF", "#8E7BFF", "#C77DFF", "#FF7AB6", "#FF5D7A", "#FF9F5A", "#FFD166", "#5ED39A", "#20B8A8", "#4FC3F7", "#FFFFFF", "#0B0C11" }),
        new PaletteSet("Warm", new[] { "#FF5D5D", "#FF7A45", "#FF9F5A", "#FFB84D", "#FFD166", "#F2C94C", "#E07A5F", "#D4A373", "#C9A961", "#A0522D", "#7B3F00", "#3D1F0D" }),
        new PaletteSet("Cool", new[] { "#4FC3F7", "#29B6F6", "#6CB1FF", "#5B8CFF", "#3F51B5", "#7E57C2", "#26C6DA", "#20B8A8", "#5ED39A", "#2E8B8B", "#1B4965", "#0B1D33" }),
        new PaletteSet("Pastel", new[] { "#FFB3C1", "#FFC8A2", "#FFE5A0", "#D4F1A8", "#A8E6CF", "#A0E7E5", "#B4D8FF", "#C7B8FF", "#E6B8FF", "#F5F0FF", "#E8E8E8", "#BFC5D2" }),
        new PaletteSet("Neutral", new[] { "#FFFFFF", "#F5F6F9", "#E6E8EE", "#B0B5C2", "#8B90A0", "#5A5F70", "#3A3F4F", "#2B3040", "#1E2029", "#12141B", "#0B0C11", "#000000" }),
    };

    public static bool TryParse(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string h = text.Trim().TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(c => new string(c, 2)));
        if (h.Length is not (6 or 8) || !h.All(Uri.IsHexDigit)) return false;
        int o = h.Length == 8 ? 2 : 0;
        byte a = h.Length == 8 ? Convert.ToByte(h[..2], 16) : (byte)255;
        color = Color.FromArgb(a, Convert.ToByte(h.Substring(o, 2), 16), Convert.ToByte(h.Substring(o + 2, 2), 16), Convert.ToByte(h.Substring(o + 4, 2), 16));
        return true;
    }

    /// <summary>"R, G, B" or "R G B" or "rgb(R,G,B)", each 0-255.</summary>
    public static bool TryParseRgb(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim().ToLowerInvariant().Replace("rgb(", "").Replace(")", "");
        string[] parts = t.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return false;
        var v = new byte[3];
        for (int i = 0; i < 3; i++)
        {
            if (!int.TryParse(parts[i], out int n) || n < 0 || n > 255) return false;
            v[i] = (byte)n;
        }

        color = Color.FromRgb(v[0], v[1], v[2]);
        return true;
    }

    /// <summary>"#RRGGBB" (alpha is dropped).</summary>
    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static string ToRgbText(Color c) => $"{c.R}, {c.G}, {c.B}";

    /// <summary>A valid "#RRGGBB" string, or the fallback when the text is not a colour.</summary>
    public static string Normalize(string? text, string fallback) => TryParse(text, out Color c) ? ToHex(c) : fallback;

    public static Color Parse(string? text, string fallback) => TryParse(text, out Color c) ? c : TryParse(fallback, out Color f) ? f : Colors.Gray;

    // ---- HSV (h 0-360, s and v 0-1) ----

    public static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 1e-9)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * (((b - r) / d) + 2);
            else h = 60 * (((r - g) / d) + 4);
        }

        if (h < 0) h += 360;
        return (h, max <= 0 ? 0 : d / max, max);
    }

    public static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        byte B(double n) => (byte)Math.Round((n + m) * 255);
        return Color.FromRgb(B(r), B(g), B(b));
    }

    // ---- mixing and contrast ----

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        byte L(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return Color.FromArgb(L(a.A, b.A), L(a.R, b.R), L(a.G, b.G), L(a.B, b.B));
    }

    public static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);

    public static Color Lighten(Color c, double amount) => Mix(c, Colors.White, amount);

    public static Color Darken(Color c, double amount) => Mix(c, Colors.Black, amount);

    public static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>White or near-black, whichever reads better on the given colour.</summary>
    public static Color ReadableOn(Color background) => Contrast(background, Colors.White) >= Contrast(background, Color.FromRgb(0x10, 0x12, 0x18)) ? Colors.White : Color.FromRgb(0x10, 0x12, 0x18);

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
