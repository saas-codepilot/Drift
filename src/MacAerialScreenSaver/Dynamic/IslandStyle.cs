using System.Windows.Media;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>A named two-colour gradient. Angle 0 runs left to right, 90 top to bottom.</summary>
internal sealed record IslandGradient(string Key, string Name, string Start, string End, double Angle);

internal static class IslandGradients
{
    public const string Custom = "custom", FromPreset = "";

    public static readonly IReadOnlyList<IslandGradient> All = new[]
    {
        new IslandGradient("aurora", "Aurora", "#4F7CFF", "#9B5CFF", 135),
        new IslandGradient("sunset", "Sunset", "#FF7A59", "#E0287A", 120),
        new IslandGradient("ocean", "Ocean", "#0AA5E8", "#0B4FCB", 120),
        new IslandGradient("emerald", "Emerald", "#0E8F7E", "#2FD27A", 135),
        new IslandGradient("midnight", "Midnight", "#0F1B26", "#2C4A60", 135),
        new IslandGradient("rosegold", "Rose Gold", "#F7D28A", "#F09A8A", 135),
        new IslandGradient("graphite", "Graphite", "#1E2022", "#3C4044", 90),
        new IslandGradient("neon", "Neon", "#7A1CFF", "#D81BE8", 135),
        new IslandGradient("lava", "Lava", "#F2480A", "#F7B21E", 120),
        new IslandGradient("mist", "Mist", "#E8ECF5", "#C9D3EA", 120),
    };

    public static IslandGradient? Find(string? key) => All.FirstOrDefault(g => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A style the user saved: colours, direction and the look switches. Applying one never touches source, position or auto-hide.</summary>
internal sealed class IslandCustomStyle
{
    public string Name { get; set; } = "";
    public string Start { get; set; } = "#4F7CFF";
    public string End { get; set; } = "#9B5CFF";
    public double Angle { get; set; } = 135;
    public double Opacity { get; set; } = 0.92;
    public double CornerRadius { get; set; } = 26;
    public bool ShowBorder { get; set; } = true;
    public bool ShowShadow { get; set; } = true;
}

internal static class ColorMath
{
    public static bool TryParse(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string h = hex.Trim().TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(c => new string(c, 2)));
        if (h.Length != 6 || !h.All(Uri.IsHexDigit)) return false;
        color = Color.FromRgb(Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16));
        return true;
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static string Normalize(string? hex, string fallback) => TryParse(hex, out Color c) ? ToHex(c) : fallback;

    private static double Lin(byte v)
    {
        double s = v / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    public static double Luminance(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);

    /// <summary>WCAG contrast ratio, 1 to 21.</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public static Color Mix(Color from, Color to, double t) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * t), (byte)Math.Round(from.G + (to.G - from.G) * t), (byte)Math.Round(from.B + (to.B - from.B) * t));
}

/// <summary>Everything the Island view needs to paint itself, worked out from the settings.</summary>
internal sealed record ResolvedIslandStyle(Color Start, Color End, double Angle, byte Alpha, Color Fg, Color FgDim, Color Scrim, double ScrimAlpha, bool Border, Color BorderColor, bool Shadow)
{
    public const double MinPrimaryContrast = 4.5, MinSecondaryContrast = 3.5;
}

internal static class IslandStyleResolver
{
    private static readonly Color Light = Color.FromRgb(0xFF, 0xFF, 0xFF), Dark = Color.FromRgb(0x10, 0x12, 0x16);

    /// <summary>Resolves the look. When <paramref name="art"/> is given and the Automatic Artwork Theme is on, its colours replace the saved gradient (the text colour and scrim still come from the same contrast rules).</summary>
    public static ResolvedIslandStyle Resolve(IslandSettings s, ArtworkTheme? art = null)
    {
        IslandPreset preset = IslandPresets.Find(s.Preset);
        Color start, end;
        double angle;
        IslandGradient? g = IslandGradients.Find(s.GradientKey);
        if (art is not null && s.ArtworkThemeActive)
        {
            start = art.Start;
            end = art.End;
            angle = art.Angle;
        }
        else if (string.Equals(s.GradientKey, IslandGradients.Custom, StringComparison.OrdinalIgnoreCase))
        {
            ColorMath.TryParse(s.GradientStart, out start);
            ColorMath.TryParse(s.GradientEnd, out end);
            angle = s.GradientAngle;
        }
        else if (g is not null)
        {
            ColorMath.TryParse(g.Start, out start);
            ColorMath.TryParse(g.End, out end);
            angle = g.Angle;
        }
        else
        {
            // "Preset surface": the flat looks the first presets shipped with.
            (start, end, angle) = preset.Surface switch
            {
                IslandPreset.Glass => (Color.FromRgb(0x3A, 0x3F, 0x52), Color.FromRgb(0x1E, 0x21, 0x2B), 90.0),
                IslandPreset.Light => (Color.FromRgb(0xF4, 0xF5, 0xF8), Color.FromRgb(0xF4, 0xF5, 0xF8), 90.0),
                _ => (Color.FromRgb(0x0B, 0x0B, 0x0D), Color.FromRgb(0x0B, 0x0B, 0x0D), 90.0),
            };
        }

        // Text colour: the one that reads best on the worse end of the gradient. If neither reaches the target, a scrim darkens or lightens the surface until it does.
        Color fg = Worst(Light, start, end) >= Worst(Dark, start, end) ? Light : Dark;
        Color scrim = fg == Light ? Colors.Black : Colors.White;
        double scrimAlpha = 0;
        Color dim = Dim(fg, start, end, 0, scrim);
        while (scrimAlpha < 0.85 && !Readable(fg, dim, start, end, scrim, scrimAlpha))
        {
            scrimAlpha += 0.05;
            dim = Dim(fg, start, end, scrimAlpha, scrim);
        }

        byte alpha = (byte)Math.Round(255 * s.Opacity);
        Color border = Color.FromArgb(0x40, fg.R, fg.G, fg.B);
        return new ResolvedIslandStyle(start, end, angle, alpha, fg, dim, scrim, scrimAlpha, s.ShowBorder, border, s.ShowShadow);
    }

    private static Color Under(Color c, Color scrim, double a) => a <= 0 ? c : ColorMath.Mix(c, scrim, a);

    private static double Worst(Color fg, Color a, Color b) => Math.Min(ColorMath.Contrast(fg, a), ColorMath.Contrast(fg, b));

    private static Color Dim(Color fg, Color start, Color end, double a, Color scrim) =>
        ColorMath.Mix(fg, Under(ColorMath.Mix(start, end, 0.5), scrim, a), 0.22);

    private static bool Readable(Color fg, Color dim, Color start, Color end, Color scrim, double a)
    {
        Color s = Under(start, scrim, a), e = Under(end, scrim, a);
        return Worst(fg, s, e) >= ResolvedIslandStyle.MinPrimaryContrast && Worst(dim, s, e) >= ResolvedIslandStyle.MinSecondaryContrast;
    }

    /// <summary>The gradient's end points for a WPF brush using relative coordinates.</summary>
    public static (System.Windows.Point Start, System.Windows.Point End) Points(double angleDegrees)
    {
        double r = angleDegrees * Math.PI / 180;
        double dx = Math.Cos(r) / 2, dy = Math.Sin(r) / 2;
        return (new System.Windows.Point(0.5 - dx, 0.5 - dy), new System.Windows.Point(0.5 + dx, 0.5 + dy));
    }
}
