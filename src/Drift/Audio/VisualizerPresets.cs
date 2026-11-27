using System.Windows;
using Drift.Dynamic;

namespace Drift.Audio;

/// <summary>
/// A named look for the visualizer: the style and every setting that shapes how it moves and what colours it uses. Applying one copies these values into the
/// live visualizer settings, so whatever is on screen changes on its next frame; the audio listener is not touched.
/// </summary>
internal sealed class VisualizerPreset
{
    public VisualizerPreset()
    {
    }

    public VisualizerPreset(string name, string style, double sensitivity, double smoothing, double minHz, double maxHz, double speed, double beat, string colorMode, string singleColor, bool artwork)
    {
        Name = name;
        Style = style;
        Sensitivity = sensitivity;
        Smoothing = smoothing;
        MinHz = minHz;
        MaxHz = maxHz;
        Speed = speed;
        BeatReaction = beat;
        ColorMode = colorMode;
        SingleColor = singleColor;
        ArtworkColors = artwork;
    }

    public string Name { get; set; } = "";
    public string Style { get; set; } = "bars";
    public double Sensitivity { get; set; } = 1;
    public double Smoothing { get; set; } = 0.6;
    public double MinHz { get; set; } = 30;
    public double MaxHz { get; set; } = 16000;
    public double Speed { get; set; } = 1;
    public double BeatReaction { get; set; } = 0.6;
    public string ColorMode { get; set; } = "drift";
    public string SingleColor { get; set; } = "#4F7CFF";
    public bool ArtworkColors { get; set; } = true;
    public string CustomColor1 { get; set; } = "#FF4F8B";
    public string CustomColor2 { get; set; } = "#FFD166";
    public string CustomColor3 { get; set; } = "#4FD1FF";

    public static VisualizerPreset From(string name, VisualizerSettings v) =>
        new(name, v.Style, v.Sensitivity, v.Smoothing, v.MinHz, v.MaxHz, v.Speed, v.BeatReaction, v.ColorMode, v.SingleColor, v.ArtworkColors)
        {
            CustomColor1 = v.CustomColor1, CustomColor2 = v.CustomColor2, CustomColor3 = v.CustomColor3,
        };

    /// <summary>A cleaned copy (values in range, a known style and colour mode), using the same rules as the live settings.</summary>
    public VisualizerPreset Normalized()
    {
        var v = new VisualizerSettings();
        CopyTo(v);
        v.Normalize();
        return From((Name ?? "").Trim(), v);
    }

    public VisualizerPreset Clone() => From(Name, this.ToSettings());

    internal VisualizerSettings ToSettings()
    {
        var v = new VisualizerSettings();
        CopyTo(v);
        return v;
    }

    /// <summary>Writes the preset's values into live settings (leaving the frame rate, power saver, Island option and the preset list alone).</summary>
    public void CopyTo(VisualizerSettings v)
    {
        v.Style = Style;
        v.Sensitivity = Sensitivity;
        v.Smoothing = Smoothing;
        v.MinHz = MinHz;
        v.MaxHz = MaxHz;
        v.Speed = Speed;
        v.BeatReaction = BeatReaction;
        v.ColorMode = ColorMode;
        v.SingleColor = SingleColor;
        v.CustomColor1 = CustomColor1;
        v.CustomColor2 = CustomColor2;
        v.CustomColor3 = CustomColor3;
        v.ArtworkColors = ArtworkColors;
    }

    internal bool SameAs(VisualizerSettings v)
    {
        VisualizerPreset a = Normalized(), b = From("", v).Normalized();
        return a.Style == b.Style && a.ColorMode == b.ColorMode && a.ArtworkColors == b.ArtworkColors
            && string.Equals(a.SingleColor, b.SingleColor, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.CustomColor1, b.CustomColor1, StringComparison.OrdinalIgnoreCase) && string.Equals(a.CustomColor2, b.CustomColor2, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.CustomColor3, b.CustomColor3, StringComparison.OrdinalIgnoreCase)
            && Near(a.Sensitivity, b.Sensitivity) && Near(a.Smoothing, b.Smoothing) && Near(a.MinHz, b.MinHz, 0.5) && Near(a.MaxHz, b.MaxHz, 0.5)
            && Near(a.Speed, b.Speed) && Near(a.BeatReaction, b.BeatReaction);
    }

    private static bool Near(double x, double y, double tolerance = 0.001) => Math.Abs(x - y) <= tolerance;
}

/// <summary>The built-in looks and the rules for the user's own: unique names, saved, overwritten, duplicated, renamed and deleted without touching the built-ins.</summary>
internal static class VisualizerPresets
{
    public const int MaxNameLength = 32;
    public const string DefaultName = "Drift Classic";

    private static readonly VisualizerPreset[] Original =
    {
        new VisualizerPreset(DefaultName, "bars", 1.0, 0.60, 30, 16000, 1.0, 0.6, "drift", "#4F7CFF", true),
        new VisualizerPreset("Neon Spectrum", "bars", 1.3, 0.45, 40, 14000, 1.2, 0.8, "spectrum", "#4F7CFF", false),
        new VisualizerPreset("Deep Bass", "circular", 1.5, 0.70, 20, 3000, 0.9, 1.0, "single", "#FF3B6B", false),
        new VisualizerPreset("Crystal Highs", "waveform", 1.4, 0.35, 800, 20000, 1.4, 0.4, "single", "#7DF9FF", false),
        new VisualizerPreset("Aurora Night", "aurora", 1.1, 0.80, 60, 12000, 0.7, 0.3, "drift", "#4F7CFF", true),
        new VisualizerPreset("Fluid Calm", "fluid", 0.9, 0.90, 40, 8000, 0.5, 0.5, "drift", "#4F7CFF", true),
        new VisualizerPreset("Particle Storm", "particles", 1.5, 0.40, 30, 16000, 1.8, 0.9, "spectrum", "#4F7CFF", false),
        new VisualizerPreset("Warp Tunnel", "tunnel", 1.2, 0.55, 30, 10000, 1.5, 1.0, "single", "#A66BFF", false),
        new VisualizerPreset("Edge Glow", "edge", 1.2, 0.65, 30, 12000, 1.0, 0.8, "drift", "#4F7CFF", true),
        new VisualizerPreset("Minimal Mono", "bars", 0.8, 0.85, 60, 10000, 0.6, 0.2, "single", "#E8ECF4", false),
    };

    /// <summary>The first ten looks followed by the added ones (see <see cref="VisualizerPresetCatalog"/>). The order is the order of the list.</summary>
    public static readonly IReadOnlyList<VisualizerPreset> BuiltIn = Original.Concat(VisualizerPresetCatalog.Added).ToArray();

    public static bool IsBuiltIn(string? name) => BuiltIn.Any(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static VisualizerPreset? Find(VisualizerSettings s, string? name) =>
        BuiltIn.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? s.Custom.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<string> Names(VisualizerSettings s) => BuiltIn.Select(p => p.Name).Concat(s.Custom.Select(p => p.Name));

    public static bool IsCustom(VisualizerSettings s, string? name) => s.Custom.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Loads a preset into the live settings. Nothing else changes, so a running visualizer simply starts drawing differently.</summary>
    public static bool Apply(VisualizerSettings s, string name)
    {
        VisualizerPreset? p = Find(s, name);
        if (p is null) return false;
        p.Normalized().CopyTo(s);
        s.Normalize();
        s.Preset = p.Name;
        return true;
    }

    /// <summary>True when the live settings no longer match the preset they started from.</summary>
    public static bool IsModified(VisualizerSettings s)
    {
        VisualizerPreset? p = Find(s, s.Preset);
        return p is null || !p.SameAs(s);
    }

    /// <summary>Puts the live settings back to the selected preset (the Classic look when that preset is gone).</summary>
    public static void Reset(VisualizerSettings s)
    {
        if (!Apply(s, s.Preset)) Apply(s, DefaultName);
    }

    public static string? ValidateName(VisualizerSettings s, string? name, string? renamingFrom = null)
    {
        string n = (name ?? "").Trim();
        if (n.Length == 0) return "Give the preset a name.";
        if (n.Length > MaxNameLength) return $"Use at most {MaxNameLength} characters.";
        if (IsBuiltIn(n)) return "That name belongs to a built-in preset. Choose another name.";
        bool taken = s.Custom.Any(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase) && !string.Equals(p.Name, renamingFrom, StringComparison.OrdinalIgnoreCase));
        return taken ? "You already have a preset with that name." : null;
    }

    /// <summary>Saves the live settings as a custom preset and selects it. A custom preset with the same name is overwritten (so "Save" on your own preset overwrites it).</summary>
    public static string? SaveCustom(VisualizerSettings s, string name)
    {
        string? error = ValidateName(s, name, name);
        if (error is not null) return error;
        string n = name.Trim();
        VisualizerPreset preset = VisualizerPreset.From(n, s).Normalized();
        int at = s.Custom.FindIndex(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) s.Custom[at] = preset;
        else s.Custom.Add(preset);
        s.Preset = n;
        return null;
    }

    /// <summary>Copies a preset (built-in or your own) under a new name and selects the copy. The live settings are not changed.</summary>
    public static string? Duplicate(VisualizerSettings s, string from, string newName)
    {
        VisualizerPreset? source = Find(s, from);
        if (source is null) return "That preset does not exist.";
        string? error = ValidateName(s, newName);
        if (error is not null) return error;
        VisualizerPreset copy = source.Normalized();
        copy.Name = newName.Trim();
        s.Custom.Add(copy);
        s.Preset = copy.Name;
        return null;
    }

    /// <summary>A free name for a copy: "Name copy", "Name copy 2"...</summary>
    public static string SuggestCopyName(VisualizerSettings s, string from)
    {
        string baseName = (from.Length > MaxNameLength - 7 ? from[..(MaxNameLength - 7)] : from) + " copy";
        string name = baseName;
        for (int i = 2; ValidateName(s, name) is not null && i < 1000; i++) name = baseName + " " + i;
        return name;
    }

    public static string? Rename(VisualizerSettings s, string from, string to)
    {
        int at = s.Custom.FindIndex(p => string.Equals(p.Name, from, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return "Only your own presets can be renamed.";
        string? error = ValidateName(s, to, from);
        if (error is not null) return error;
        s.Custom[at].Name = to.Trim();
        if (string.Equals(s.Preset, from, StringComparison.OrdinalIgnoreCase)) s.Preset = to.Trim();
        return null;
    }

    /// <summary>Deletes one of your presets. The live settings stay as they are and the selection falls back to the Classic look's name.</summary>
    public static string? Delete(VisualizerSettings s, string name)
    {
        int at = s.Custom.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return "Only your own presets can be deleted.";
        s.Custom.RemoveAt(at);
        if (string.Equals(s.Preset, name, StringComparison.OrdinalIgnoreCase)) s.Preset = DefaultName;
        return null;
    }

    /// <summary>The next (or previous) preset's name in the list, wrapping round: for quick switching.</summary>
    public static string Step(VisualizerSettings s, int by)
    {
        List<string> names = Names(s).ToList();
        int at = Math.Max(0, names.FindIndex(n => string.Equals(n, s.Preset, StringComparison.OrdinalIgnoreCase)));
        return names[((at + by) % names.Count + names.Count) % names.Count];
    }
}
