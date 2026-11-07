namespace MacAerialScreenSaver.Widgets;

/// <summary>A named look (background, border, glass, glow, colours). Themes are starting points: applying one only sets the appearance fields, and every field can be changed afterwards.</summary>
internal sealed record WidgetTheme(string Id, string Name, string Description);

internal static class WidgetThemes
{
    public const string DefaultId = "premium-glass";

    public static readonly IReadOnlyList<WidgetTheme> All = new List<WidgetTheme>
    {
        new("premium-glass", "Premium Glass", "Frosted translucent panel, thin bright edge, soft highlight."),
        new("minimal", "Minimal", "No panel: clean text with a soft shadow."),
        new("classic", "Classic", "Warm paper tones on a quiet dark panel."),
        new("modern-dark", "Modern Dark", "Deep, nearly opaque panel with a hairline border."),
        new("luxury", "Luxury", "Dark panel, gold text and a fine gold edge."),
        new("neon", "Neon", "Dark panel with a bright cyan edge and glow."),
    };

    public static WidgetTheme? Find(string? id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sets the appearance of a widget from a theme. Position, size, clock style, data settings and fonts are kept. An empty or unknown id only clears the theme name.</summary>
    public static void Apply(WidgetConfig w, string? id)
    {
        WidgetTheme? t = Find(id);
        if (t is null)
        {
            w.Theme = "";
            return;
        }

        w.Theme = t.Id;
        w.BorderThickness = 0;
        w.PaddingPx = 0;
        w.Glow = 0;
        w.Shadow = true;
        w.GlassIntensity = 0.6;
        switch (t.Id)
        {
            case "premium-glass":
                w.Background = WidgetBackground.Glass;
                w.GlassIntensity = 0.65;
                w.CornerRadius = 28;
                w.TextColor = "#FFFFFF";
                w.AccentColor = "#9AD0FF";
                w.Glow = 0.12;
                break;
            case "minimal":
                w.Background = WidgetBackground.Transparent;
                w.CornerRadius = 0;
                w.TextColor = "#FFFFFF";
                w.AccentColor = "#FFFFFF";
                break;
            case "classic":
                w.Background = WidgetBackground.Solid;
                w.BackgroundColor = "#1B1712";
                w.BackgroundOpacity = 0.6;
                w.BorderThickness = 1;
                w.BorderColor = "#D9C79A";
                w.CornerRadius = 6;
                w.TextColor = "#F4EBD9";
                w.AccentColor = "#D9C79A";
                break;
            case "modern-dark":
                w.Background = WidgetBackground.Solid;
                w.BackgroundColor = "#0B0D12";
                w.BackgroundOpacity = 0.74;
                w.BorderThickness = 1;
                w.BorderColor = "#3A4254";
                w.CornerRadius = 18;
                w.TextColor = "#F2F4F8";
                w.AccentColor = "#5B8CFF";
                break;
            case "luxury":
                w.Background = WidgetBackground.Solid;
                w.BackgroundColor = "#0E0C09";
                w.BackgroundOpacity = 0.62;
                w.BorderThickness = 1;
                w.BorderColor = "#C9A961";
                w.CornerRadius = 4;
                w.TextColor = "#E8D5A3";
                w.AccentColor = "#C9A961";
                w.Glow = 0.1;
                break;
            case "neon":
                w.Background = WidgetBackground.Solid;
                w.BackgroundColor = "#05060F";
                w.BackgroundOpacity = 0.58;
                w.BorderThickness = 2;
                w.BorderColor = "#00E5FF";
                w.CornerRadius = 14;
                w.TextColor = "#BFF7FF";
                w.AccentColor = "#00E5FF";
                w.Glow = 0.75;
                break;
        }
    }
}
