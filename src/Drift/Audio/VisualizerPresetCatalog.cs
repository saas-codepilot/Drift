namespace Drift.Audio;

/// <summary>Where a visualizer is drawn. All three read the one shared look, so a preset applied anywhere is applied everywhere.</summary>
internal enum VisualizerSurface
{
    /// <summary>The click-through glow along the screen edges.</summary>
    Edge,

    /// <summary>The small window that floats on the desktop.</summary>
    Floating,

    /// <summary>The strip inside the expanded Dynamic Island.</summary>
    Island,
}

/// <summary>The groups the preset picker shows, in display order. Presets of the user come last.</summary>
internal static class PresetCategories
{
    public const string Classic = "Classic", Bass = "Bass & Energy", Neon = "Neon & Colour", Ambient = "Ambient", Cinematic = "Cinematic", Minimal = "Minimal", Mine = "My presets";

    public static readonly string[] All = { Classic, Bass, Neon, Ambient, Cinematic, Minimal, Mine };
}

/// <summary>
/// The extra built-in looks and the facts the picker needs about every preset: its group, a one-line description, the three colours of its swatch and
/// which surfaces it suits. Everything here is a plain value, so it is saved and restored exactly like the older presets.
/// </summary>
internal static class VisualizerPresetCatalog
{
    private static VisualizerPreset P(string name, string style, double sens, double smooth, double min, double max, double speed, double beat, string mode, string single, string c1 = "", string c2 = "", string c3 = "") =>
        new(name, style, sens, smooth, min, max, speed, beat, mode, single, mode == "drift")
        {
            CustomColor1 = c1.Length > 0 ? c1 : "#FF4F8B", CustomColor2 = c2.Length > 0 ? c2 : "#FFD166", CustomColor3 = c3.Length > 0 ? c3 : "#4FD1FF",
        };

    /// <summary>The 29 presets added after the first ten. Their names are reserved: a user's own preset with the same name is kept under a new name.</summary>
    public static readonly IReadOnlyList<VisualizerPreset> Added = new[]
    {
        // Bass & Energy
        P("Sub Pulse", "circular", 1.6, 0.75, 20, 2500, 0.8, 1.0, "single", "#FF2D55"),
        P("Club Night", "bars", 1.4, 0.40, 30, 15000, 1.3, 0.9, "custom", "#4F7CFF", "#FF2BD6", "#7B2FFF", "#00E5FF"),
        P("Bass Cannon", "bars", 1.8, 0.55, 20, 2200, 1.1, 1.0, "custom", "#FF3B30", "#FF3B30", "#FF9500", "#FFD60A"),
        P("Festival Fire", "particles", 1.6, 0.35, 30, 14000, 1.9, 0.9, "custom", "#FF4500", "#FF4500", "#FF9E00", "#FFE066"),
        P("Kick Drum", "tunnel", 1.5, 0.50, 25, 2500, 1.4, 1.0, "single", "#FF5A36"),
        P("Drop Zone", "edge", 1.5, 0.50, 30, 12000, 1.3, 1.0, "custom", "#00F0FF", "#00F0FF", "#8A2BE2", "#FF0080"),
        P("Thunder Roll", "waveform", 1.7, 0.60, 20, 2200, 0.9, 0.9, "single", "#6EA8FF"),

        // Neon & Colour
        P("Cyberpunk", "bars", 1.3, 0.40, 40, 16000, 1.2, 0.8, "custom", "#FF00C8", "#FF00C8", "#00F0FF", "#FCEE0A"),
        P("Synthwave", "aurora", 1.2, 0.70, 40, 14000, 0.8, 0.6, "custom", "#FF3CAC", "#FF3CAC", "#784BA0", "#2B86C5"),
        P("Vaporwave", "fluid", 1.0, 0.85, 50, 12000, 0.6, 0.5, "custom", "#FF71CE", "#FF71CE", "#B967FF", "#01CDFE"),
        P("Rainbow Pulse", "circular", 1.3, 0.50, 30, 16000, 1.2, 0.8, "spectrum", "#4F7CFF"),
        P("Electric Blue", "waveform", 1.3, 0.40, 60, 18000, 1.3, 0.6, "single", "#2E9BFF"),
        P("Toxic Green", "particles", 1.4, 0.45, 40, 14000, 1.5, 0.8, "single", "#39FF14"),
        P("Laser Show", "tunnel", 1.3, 0.45, 30, 16000, 1.8, 0.9, "spectrum", "#4F7CFF"),
        P("Hot Magenta", "edge", 1.3, 0.55, 30, 12000, 1.0, 0.8, "single", "#FF1493"),

        // Ambient
        P("Ocean Drift", "fluid", 0.9, 0.90, 30, 6000, 0.45, 0.4, "custom", "#00B4D8", "#0077B6", "#00B4D8", "#90E0EF"),
        P("Northern Lights", "aurora", 1.0, 0.85, 50, 10000, 0.6, 0.3, "custom", "#00FF9C", "#00FF9C", "#00B8FF", "#B388FF"),
        P("Sunset Glow", "edge", 1.0, 0.80, 30, 9000, 0.6, 0.5, "custom", "#FF512F", "#FF512F", "#F09819", "#FFD27F"),
        P("Forest Mist", "fluid", 0.8, 0.92, 40, 7000, 0.4, 0.3, "custom", "#52B788", "#2D6A4F", "#52B788", "#B7E4C7"),
        P("Moonlight", "aurora", 0.85, 0.90, 50, 9000, 0.45, 0.25, "single", "#C7D2FE"),
        P("Lava Lamp", "fluid", 1.1, 0.88, 20, 4000, 0.5, 0.6, "custom", "#FF9F1C", "#FF4D4D", "#FF9F1C", "#FFD6A5"),
        P("Deep Space", "particles", 1.0, 0.80, 30, 12000, 0.6, 0.4, "custom", "#5B2A86", "#5B2A86", "#2E5BFF", "#9AE6FF"),

        // Cinematic
        P("Golden Hour", "bars", 1.0, 0.75, 40, 12000, 0.7, 0.4, "custom", "#F6D365", "#F6D365", "#FDA085", "#FFFFFF"),
        P("Midnight Jazz", "waveform", 0.9, 0.80, 60, 9000, 0.6, 0.3, "single", "#E0B050"),
        P("Ice Cave", "aurora", 1.1, 0.70, 80, 18000, 0.7, 0.35, "custom", "#7DF9FF", "#A8EDEA", "#7DF9FF", "#FFFFFF"),
        P("Album Art Glow", "edge", 1.1, 0.70, 30, 12000, 0.8, 0.6, "drift", "#4F7CFF"),

        // Minimal
        P("Studio Monitor", "bars", 1.0, 0.50, 30, 18000, 1.0, 0.3, "single", "#7CFC9A"),
        P("Retro Terminal", "waveform", 1.1, 0.50, 60, 12000, 1.1, 0.4, "single", "#33FF66"),
        P("Soft Mono", "bars", 0.8, 0.85, 60, 10000, 0.6, 0.2, "single", "#CBD5E1"),
    };

    private static readonly Dictionary<string, (string Category, string Blurb)> Info = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Drift Classic"] = (PresetCategories.Classic, "Balanced bars in the song's own colours"),
        ["Edge Glow"] = (PresetCategories.Classic, "A soft glow along the edges"),
        ["Album Art Glow"] = (PresetCategories.Cinematic, "Edge glow tinted by the album artwork"),
        ["Neon Spectrum"] = (PresetCategories.Neon, "Bright rainbow bars, quick to react"),
        ["Crystal Highs"] = (PresetCategories.Neon, "Icy waveform for treble"),
        ["Deep Bass"] = (PresetCategories.Bass, "A red ring that pumps with the lows"),
        ["Particle Storm"] = (PresetCategories.Bass, "A burst of rainbow particles"),
        ["Warp Tunnel"] = (PresetCategories.Bass, "Violet tunnel that rushes on every beat"),
        ["Aurora Night"] = (PresetCategories.Ambient, "Slow ribbons of light"),
        ["Fluid Calm"] = (PresetCategories.Ambient, "Gentle, flowing shapes"),
        ["Minimal Mono"] = (PresetCategories.Minimal, "Quiet white bars"),

        ["Sub Pulse"] = (PresetCategories.Bass, "A crimson ring that throbs with the sub-bass"),
        ["Club Night"] = (PresetCategories.Bass, "Pink-to-cyan bars for a dance floor"),
        ["Bass Cannon"] = (PresetCategories.Bass, "Heavy low-end bars in hot red and amber"),
        ["Festival Fire"] = (PresetCategories.Bass, "Fast sparks in flame colours"),
        ["Kick Drum"] = (PresetCategories.Bass, "A tunnel that punches on every kick"),
        ["Drop Zone"] = (PresetCategories.Bass, "Edge glow built for big drops"),
        ["Thunder Roll"] = (PresetCategories.Bass, "A deep blue wave that rolls with the bass"),
        ["Cyberpunk"] = (PresetCategories.Neon, "Magenta, cyan and yellow bars"),
        ["Synthwave"] = (PresetCategories.Neon, "Retro sunset ribbons"),
        ["Vaporwave"] = (PresetCategories.Neon, "Pastel pink and aqua flow"),
        ["Rainbow Pulse"] = (PresetCategories.Neon, "A full-spectrum ring"),
        ["Electric Blue"] = (PresetCategories.Neon, "A crisp blue waveform"),
        ["Toxic Green"] = (PresetCategories.Neon, "Acid-green particles"),
        ["Laser Show"] = (PresetCategories.Neon, "A fast rainbow tunnel"),
        ["Hot Magenta"] = (PresetCategories.Neon, "A vivid pink edge glow"),
        ["Ocean Drift"] = (PresetCategories.Ambient, "Slow blue water"),
        ["Northern Lights"] = (PresetCategories.Ambient, "Green and violet aurora"),
        ["Sunset Glow"] = (PresetCategories.Ambient, "A warm orange edge glow"),
        ["Forest Mist"] = (PresetCategories.Ambient, "Soft greens, very slow"),
        ["Moonlight"] = (PresetCategories.Ambient, "A pale, quiet aurora"),
        ["Lava Lamp"] = (PresetCategories.Ambient, "Warm blobs that drift slowly"),
        ["Deep Space"] = (PresetCategories.Ambient, "Purple and blue star-dust"),
        ["Golden Hour"] = (PresetCategories.Cinematic, "Warm gold bars, unhurried"),
        ["Midnight Jazz"] = (PresetCategories.Cinematic, "A smooth amber wave"),
        ["Ice Cave"] = (PresetCategories.Cinematic, "Cold, glassy aurora"),
        ["Studio Monitor"] = (PresetCategories.Minimal, "Precise green level bars"),
        ["Retro Terminal"] = (PresetCategories.Minimal, "A phosphor-green scope"),
        ["Soft Mono"] = (PresetCategories.Minimal, "Slow, pale grey bars"),
    };

    /// <summary>The group a preset belongs to: its built-in group, or "My presets" for the user's own.</summary>
    public static string CategoryOf(string name) => Info.TryGetValue(name ?? "", out var i) && VisualizerPresets.IsBuiltIn(name) ? i.Category : PresetCategories.Mine;

    public static string BlurbOf(VisualizerSettings s, string name)
    {
        if (VisualizerPresets.IsBuiltIn(name) && Info.TryGetValue(name, out var i)) return i.Blurb;
        VisualizerPreset? p = VisualizerPresets.Find(s, name);
        return p is null ? "" : "Your own look - " + (VisualizerSettings.Styles.FirstOrDefault(x => x.Key == p.Style).Label ?? p.Style);
    }

    public static bool HasInfo(string name) => Info.ContainsKey(name);

    /// <summary>What the surface actually draws for a preset. The edge visualizer always draws the Edge Glow shape (with the preset's colours and movement); the others draw the preset's own style.</summary>
    public static string RenderedStyle(VisualizerPreset p, VisualizerSurface surface) => surface == VisualizerSurface.Edge ? "edge" : p.Style;

    /// <summary>
    /// True when the preset's own shape is at home on the surface. Every preset can be applied on every surface (they share one look), but some shapes are
    /// cramped on the Island's 56-pixel strip. The edge visualizer always suits every preset because it takes the colours and movement and draws its own shape.
    /// </summary>
    public static bool Suits(VisualizerPreset p, VisualizerSurface surface) => surface switch
    {
        VisualizerSurface.Island => p.Style is not ("circular" or "tunnel"),
        _ => true,
    };

    /// <summary>Three colours (as #RRGGBB) that represent the preset in the picker.</summary>
    public static string[] Swatch(VisualizerPreset p) => p.ColorMode switch
    {
        "custom" => new[] { p.CustomColor1, p.CustomColor2, p.CustomColor3 },
        "spectrum" => new[] { "#FF3B6B", "#FFD60A", "#32D4FF" },
        "single" => new[] { p.SingleColor, p.SingleColor, p.SingleColor },
        _ => new[] { "#4F7CFF", "#A66BFF", "#FF6BD5" },
    };

    /// <summary>The built-in presets of a group, in list order.</summary>
    public static IEnumerable<VisualizerPreset> InCategory(VisualizerSettings s, string category) =>
        category == PresetCategories.Mine ? s.Custom : VisualizerPresets.BuiltIn.Where(p => CategoryOf(p.Name) == category);
}
