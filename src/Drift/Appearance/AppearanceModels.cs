using System.Text.Json.Serialization;

namespace Drift.Appearance;

/// <summary>The six colours a theme is built from.</summary>
internal sealed class ThemeColors
{
    public string Accent { get; set; } = "#6CB1FF";
    public string Background { get; set; } = "#12141B";
    public string Surface { get; set; } = "#232734";
    public string Text { get; set; } = "#F5F6F9";
    public string Border { get; set; } = "#3A3F4F";
    public string Highlight { get; set; } = "#8EC4FF";

    /// <summary>How see-through panels are: 0.4 (glassy) to 1 (solid).</summary>
    public double SurfaceOpacity { get; set; } = 0.82;

    /// <summary>Strength of the soft coloured glow behind the window: 0 (none) to 1.5.</summary>
    public double GlowStrength { get; set; } = 1.0;

    public static ThemeColors DarkDefault() => new();

    public static ThemeColors LightDefault() => new()
    {
        Accent = "#2F7BF2", Background = "#EEF1F7", Surface = "#FFFFFF", Text = "#171A22", Border = "#C5CBD8", Highlight = "#5C9BFF", SurfaceOpacity = 0.9, GlowStrength = 0.6,
    };

    public ThemeColors Clone() => (ThemeColors)MemberwiseClone();

    public void Normalize()
    {
        ThemeColors d = DarkDefault();
        Accent = ColorPalette.Normalize(Accent, d.Accent);
        Background = ColorPalette.Normalize(Background, d.Background);
        Surface = ColorPalette.Normalize(Surface, d.Surface);
        Text = ColorPalette.Normalize(Text, d.Text);
        Border = ColorPalette.Normalize(Border, d.Border);
        Highlight = ColorPalette.Normalize(Highlight, d.Highlight);
        SurfaceOpacity = double.IsNaN(SurfaceOpacity) ? 0.82 : Math.Clamp(SurfaceOpacity, 0.4, 1);
        GlowStrength = double.IsNaN(GlowStrength) ? 1 : Math.Clamp(GlowStrength, 0, 1.5);
    }
}

internal sealed class CustomTheme
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "My theme";
    public ThemeColors Colors { get; set; } = new();

    public CustomTheme Clone() => new() { Id = Id, Name = Name, Colors = Colors.Clone() };
}

/// <summary>How the Favourites heart looks (Dynamic Island button and the previews). Behaviour is never affected.</summary>
internal sealed class HeartSettings
{
    public const string DefaultActive = "#FF5D7A";

    /// <summary>One of <see cref="HeartIcon.Styles"/> keys: heart, star, diamond, circle, note, or "custom".</summary>
    public string Style { get; set; } = "heart";

    /// <summary>The user's own symbol or emoji, used when Style is "custom" (one character or emoji).</summary>
    public string CustomGlyph { get; set; } = "";

    /// <summary>Colour when the song is a favourite.</summary>
    public string ActiveColor { get; set; } = DefaultActive;

    /// <summary>Colour when it is not. Empty = follow the Island's text colour.</summary>
    public string InactiveColor { get; set; } = "";

    /// <summary>Size multiplier, 0.7 to 1.8.</summary>
    public double Size { get; set; } = 1.0;

    /// <summary>A soft glow around the active icon.</summary>
    public bool Glow { get; set; }

    /// <summary>The active icon pops slightly larger.</summary>
    public bool Pop { get; set; } = true;

    public HeartSettings Clone() => (HeartSettings)MemberwiseClone();

    public void Normalize()
    {
        if (!HeartIcon.IsKnownStyle(Style)) Style = "heart";
        CustomGlyph = HeartIcon.CleanGlyph(CustomGlyph);
        if (Style == "custom" && CustomGlyph.Length == 0) Style = "heart";
        ActiveColor = ColorPalette.Normalize(ActiveColor, DefaultActive);
        InactiveColor = string.IsNullOrWhiteSpace(InactiveColor) ? "" : ColorPalette.Normalize(InactiveColor, "");
        Size = double.IsNaN(Size) ? 1 : Math.Clamp(Size, 0.7, 1.8);
    }
}

internal sealed class AppearanceSettings
{
    public const int MaxCustomColors = 16;
    public const int MaxThemes = 24;

    /// <summary>"" = use the plain Dark or Light theme chosen in settings.json; otherwise the Id of a custom theme.</summary>
    public string ActiveThemeId { get; set; } = "";

    public List<CustomTheme> Themes { get; set; } = new();

    /// <summary>Colours the user saved from any colour picker.</summary>
    public List<string> CustomColors { get; set; } = new();

    public HeartSettings Heart { get; set; } = new();

    [JsonIgnore]
    public CustomTheme? Active => string.IsNullOrEmpty(ActiveThemeId) ? null : Themes.FirstOrDefault(t => t.Id == ActiveThemeId);

    public void Normalize()
    {
        Themes ??= new();
        CustomColors ??= new();
        Heart ??= new();
        Heart.Normalize();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Themes = Themes.Where(t => t is not null).Take(MaxThemes).ToList();
        foreach (CustomTheme t in Themes)
        {
            t.Colors ??= new();
            t.Colors.Normalize();
            if (string.IsNullOrWhiteSpace(t.Id) || !seen.Add(t.Id)) t.Id = Guid.NewGuid().ToString("N");
            t.Name = string.IsNullOrWhiteSpace(t.Name) ? "My theme" : t.Name.Trim();
            if (t.Name.Length > 40) t.Name = t.Name[..40];
        }

        CustomColors = CustomColors.Select(c => ColorPalette.Normalize(c, "")).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxCustomColors).ToList();
        if (ActiveThemeId is null || (ActiveThemeId.Length > 0 && Themes.All(t => t.Id != ActiveThemeId))) ActiveThemeId = "";
    }
}
