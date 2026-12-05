using System.IO;
using System.Text.Json;

namespace Drift.Dynamic;

/// <summary>A look for the Island: which layout and surface it uses. Presets only set looks; behaviour settings are never touched by choosing one.</summary>
internal sealed record IslandPreset(string Key, string Name, string Description, string Layout, string Surface, double CornerRadius, bool ShowArtwork, bool ShowProgress, bool ShowSource, string Gradient = "aurora")
{
    public const string Pill = "pill", Card = "card", Bar = "bar";
    public const string Black = "black", Glass = "glass", Light = "light";
}

internal static class IslandPresets
{
    public static readonly IReadOnlyList<IslandPreset> All = new[]
    {
        new IslandPreset("classic", "Classic Island", "Black pill, artwork on the left. Expands into a full player.", IslandPreset.Pill, IslandPreset.Black, 26, true, true, true, "midnight"),
        new IslandPreset("glass", "Glass", "Frosted glass pill that lets the video show through.", IslandPreset.Pill, IslandPreset.Glass, 26, true, true, true, "aurora"),
        new IslandPreset("artwork", "Artwork Card", "A rounded card that leads with large artwork.", IslandPreset.Card, IslandPreset.Glass, 22, true, true, true, "ocean"),
        new IslandPreset("minimal", "Minimal", "Just the title and the play button.", IslandPreset.Pill, IslandPreset.Black, 20, false, false, false, "graphite"),
        new IslandPreset("bar", "Slim Bar", "A wide, low bar with progress along the bottom edge.", IslandPreset.Bar, IslandPreset.Black, 14, true, true, false, "sunset"),
        new IslandPreset("light", "Light", "Bright surface with dark text.", IslandPreset.Pill, IslandPreset.Light, 26, true, true, true, "mist"),
    };

    public const string DefaultKey = "classic";

    public static IslandPreset Find(string? key) =>
        All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}

/// <summary>
/// The Dynamic Island's own settings, kept in dynamic-island.json next to settings.json and widgets.json,
/// so nothing about the existing settings or widgets changes. It is off until the user switches it on.
/// </summary>
internal sealed class IslandSettings
{
    public bool Enabled { get; set; }

    public string Preset { get; set; } = IslandPresets.DefaultKey;

    /// <summary>Id of the chosen media source; empty means "automatic" (the one that is playing).</summary>
    public string PreferredSourceId { get; set; } = "";

    public bool StartExpanded { get; set; }

    /// <summary>Where the top centre of the Island sits, as a fraction of the monitor (0 to 1).</summary>
    public double PositionX { get; set; } = 0.5;

    public double PositionY { get; set; } = 0.04;

    public double Scale { get; set; } = 1.0;

    public double Opacity { get; set; } = 0.92;

    public double CornerRadius { get; set; } = 26;

    public bool ShowArtwork { get; set; } = true;

    public bool ShowProgress { get; set; } = true;

    public bool ShowSource { get; set; } = true;

    public bool AutoHide { get; set; }

    // ---- looks (an older file without these gets the defaults below) ----

    /// <summary>A key from <see cref="IslandGradients"/>, "custom" (use the colours below) or empty (the preset's flat surface).</summary>
    public string GradientKey { get; set; } = "aurora";

    public string GradientStart { get; set; } = "#4F7CFF";

    public string GradientEnd { get; set; } = "#9B5CFF";

    /// <summary>0 = left to right, 90 = top to bottom.</summary>
    public double GradientAngle { get; set; } = 135;

    public bool ShowBorder { get; set; } = true;

    public bool ShowShadow { get; set; } = true;

    /// <summary>True once the user picked a gradient or a saved style themselves; then choosing a layout preset no longer replaces it.</summary>
    public bool GradientChosenByUser { get; set; }

    /// <summary>
    /// Automatic Artwork Theme: the Island's gradient is made from the artwork of the track playing (see <see cref="ArtworkPalette"/>). Null in an older settings
    /// file means "on, unless the user had picked a gradient themselves". Picking a gradient or colours by hand switches it off (the manual choice wins);
    /// the Studio switch turns it on again. When a track has no artwork the saved gradient is used.
    /// </summary>
    public bool? AutoArtworkTheme { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool ArtworkThemeActive => AutoArtworkTheme ?? true;

    /// <summary>Settings-file revision. Files written before revision 2 (the artwork theme was off for anyone who had once picked a gradient) are switched to the automatic theme once, when loaded.</summary>
    public int Revision { get; set; }

    internal const int CurrentRevision = 2;

    public List<IslandCustomStyle> SavedStyles { get; set; } = new();

    // ---- operating modes: Enabled above is Screensaver Mode ----

    /// <summary>Desktop Mode: the Island floats on the normal Windows desktop while Drift runs in the tray.</summary>
    public bool DesktopEnabled { get; set; }

    public double DesktopX { get; set; } = 0.5;

    public double DesktopY { get; set; } = 0.05;

    /// <summary>The monitor the desktop Island floats on, as a <see cref="Widgets.MonitorKeys"/> name such as "DISPLAY2". Empty means the main monitor. A monitor that is not attached falls back to the main one.</summary>
    public string DesktopMonitor { get; set; } = "";

    /// <summary>Keep the desktop Island out of the way of full-screen apps and games.</summary>
    public bool DesktopHideInFullscreen { get; set; } = true;

    /// <summary>Show lyrics in the expanded Island. Only then does the Island ask a lyrics service (with the track's title, artist, album and length).</summary>
    public bool ShowLyrics { get; set; } = true;

    /// <summary>When the Island is collapsed, the line being sung is shown in place of the song title (the title returns when there is no synced line).</summary>
    public bool LyricsInCompact { get; set; } = true;

    /// <summary>Size, weight, style, font and colour of the lyric line shown in the collapsed Island (the title keeps its own look).</summary>
    public double CompactLyricsSize { get; set; } = 17;
    public string CompactLyricsWeight { get; set; } = "semibold";
    public bool CompactLyricsItalic { get; set; }
    public string CompactLyricsFont { get; set; } = "";
    public string CompactLyricsColor { get; set; } = "";

    /// <summary>Close the lyrics area of the expanded Island on a song that has no lyrics (it comes back by itself on the next song that has some).</summary>
    public bool AutoHideEmptyLyrics { get; set; } = true;

    /// <summary>A heart button on the Island that saves the playing song to Favourites.</summary>
    public bool ShowFavouriteButton { get; set; } = true;

    /// <summary>Lets the optional browser helper tell the Island about YouTube ads (a local-only listener; off until switched on).</summary>
    public bool AdHelper { get; set; }

    /// <summary>With the helper: press YouTube's own Skip button as soon as YouTube shows it.</summary>
    public bool AdAutoSkip { get; set; } = true;

    /// <summary>How the lyrics text looks (font, size, colours, alignment, lines shown...).</summary>
    public LyricsStyle LyricsText { get; set; } = new();

    /// <summary>Own sizes, independent of each other and of <see cref="Scale"/>. 0 = the preset's size. Width is in Island units (before Scale).</summary>
    public double ExpandedWidth { get; set; }

    public double CompactWidth { get; set; }

    /// <summary>Height of the lyrics area of the expanded Island.</summary>
    public double LyricsHeight { get; set; } = IslandSizes.DefaultLyricsHeight;

    /// <summary>Extra height added to the collapsed Island (top and bottom padding together).</summary>
    public double CompactExtraHeight { get; set; }

    /// <summary>Lyrics sources. LRCLIB is free and needs no key; Musixmatch (official API) is tried only when switched on AND the user saved their own key (stored encrypted, never in this file).</summary>
    public bool LyricsLrclib { get; set; } = true;

    public bool LyricsMusixmatch { get; set; }

    /// <summary>Optional address of another LRCLIB-compatible server (https, or http on this computer).</summary>
    public string LyricsCustomServer { get; set; } = "";

    /// <summary>How lyrics are shown: "original", "urdu" (Urdu script) or "roman". Changing it never fetches anything again.</summary>
    public string LyricsDisplay { get; set; } = "original";

    [System.Text.Json.Serialization.JsonIgnore]
    public LyricsScript ScriptMode => LyricsDisplay switch { "urdu" => LyricsScript.Urdu, "roman" => LyricsScript.Roman, _ => LyricsScript.Original };

    public static string ScriptKey(LyricsScript m) => m switch { LyricsScript.Urdu => "urdu", LyricsScript.Roman => "roman", _ => "original" };

    /// <summary>The global show / hide shortcut, saved as text such as "Ctrl+Alt+Space".</summary>
    public string ToggleShortcut { get; set; } = ShortcutSpec.DefaultText;

    public bool ToggleShortcutEnabled { get; set; } = true;

    /// <summary>The global play / pause shortcut for the music the Island shows, saved as text such as "Ctrl+Alt+P".</summary>
    public string PlayPauseShortcut { get; set; } = PlayPauseShortcuts.DefaultText;

    public bool PlayPauseShortcutEnabled { get; set; } = true;

    /// <summary>The Island opens for a few seconds when a new song starts (artwork, title, artist), then goes back to compact.</summary>
    public bool TrackPopupEnabled { get; set; } = true;

    /// <summary>How long the popup stays open (2 to 20 seconds).</summary>
    public int TrackPopupSeconds { get; set; } = 5;

    /// <summary>A daily window with no popups and no extra visual effects.</summary>
    public QuietHoursSettings QuietHours { get; set; } = new();

    /// <summary>What Focus Mode shows and hides.</summary>
    public FocusModeSettings Focus { get; set; } = new();

    public int AutoHideSeconds { get; set; } = 8;

    /// <summary>Keep the Island out of the way while no source is playing or paused.</summary>
    public bool HideWhenNoMedia { get; set; } = true;

    public const double MinScale = 0.6, MaxScale = 2.0;

    public void Normalize()
    {
        IslandPreset p = IslandPresets.Find(Preset);
        Preset = p.Key;
        PreferredSourceId ??= "";
        DesktopMonitor = (DesktopMonitor ?? "").Trim();
        PositionX = Clamp(PositionX, 0, 1, 0.5);
        PositionY = Clamp(PositionY, 0, 1, 0.04);
        Scale = Clamp(Scale, MinScale, MaxScale, 1.0);
        ExpandedWidth = ExpandedWidth <= 0 || double.IsNaN(ExpandedWidth) ? 0 : Math.Clamp(ExpandedWidth, IslandSizes.MinExpandedWidth, IslandSizes.MaxExpandedWidth);
        CompactWidth = CompactWidth <= 0 || double.IsNaN(CompactWidth) ? 0 : Math.Clamp(CompactWidth, IslandSizes.MinCompactWidth, IslandSizes.MaxCompactWidth);
        LyricsHeight = Clamp(LyricsHeight, IslandSizes.MinLyricsHeight, IslandSizes.MaxLyricsHeight, IslandSizes.DefaultLyricsHeight);
        CompactExtraHeight = Clamp(CompactExtraHeight, 0, IslandSizes.MaxCompactExtra, 0);
        LyricsText ??= new LyricsStyle();
        LyricsText.Normalize();
        CompactLyricsSize = Clamp(CompactLyricsSize, MinCompactLyricsSize, MaxCompactLyricsSize, 17);
        CompactLyricsWeight = CompactLyricsWeight is "light" or "normal" or "bold" ? CompactLyricsWeight : "semibold";
        CompactLyricsFont = (CompactLyricsFont ?? "").Trim();
        CompactLyricsColor = string.IsNullOrWhiteSpace(CompactLyricsColor) ? "" : ColorMath.Normalize(CompactLyricsColor, "");
        Opacity = Clamp(Opacity, 0.4, 1.0, 0.92);
        CornerRadius = Clamp(CornerRadius, 6, 40, 26);
        AutoHideSeconds = Math.Clamp(AutoHideSeconds, 3, 120);
        DesktopX = Clamp(DesktopX, 0, 1, 0.5);
        DesktopY = Clamp(DesktopY, 0, 1, 0.05);
        ShortcutSpec? shortcut = ShortcutSpec.Parse(ToggleShortcut);
        ToggleShortcut = shortcut is not null && shortcut.Validate() is null ? shortcut.ToString() : ShortcutSpec.DefaultText;
        ShortcutSpec? playPause = ShortcutSpec.Parse(PlayPauseShortcut);
        PlayPauseShortcut = playPause is not null && playPause.Validate() is null ? playPause.ToString() : PlayPauseShortcuts.DefaultText;
        TrackPopupSeconds = Math.Clamp(TrackPopupSeconds, 2, 20);
        QuietHours ??= new QuietHoursSettings();
        QuietHours.Normalize();
        Focus ??= new FocusModeSettings();
        Focus.Normalize();
        LyricsDisplay = LyricsDisplay is "urdu" or "roman" ? LyricsDisplay : "original";
        LyricsCustomServer = (LyricsCustomServer ?? "").Trim();
        GradientKey = (GradientKey ?? "").Trim();
        if (GradientKey.Length > 0 && IslandGradients.Find(GradientKey) is null) GradientKey = IslandGradients.Custom;
        GradientStart = ColorMath.Normalize(GradientStart, "#4F7CFF");
        GradientEnd = ColorMath.Normalize(GradientEnd, "#9B5CFF");
        GradientAngle = Clamp(GradientAngle, 0, 360, 135);
        SavedStyles = (SavedStyles ?? new()).Where(x => x is not null && !string.IsNullOrWhiteSpace(x.Name)).Take(24).ToList();
        foreach (IslandCustomStyle st in SavedStyles)
        {
            st.Start = ColorMath.Normalize(st.Start, "#4F7CFF");
            st.End = ColorMath.Normalize(st.End, "#9B5CFF");
            st.Angle = Clamp(st.Angle, 0, 360, 135);
            st.Opacity = Clamp(st.Opacity, 0.4, 1.0, 0.92);
            st.CornerRadius = Clamp(st.CornerRadius, 6, 40, 26);
        }
    }

    /// <summary>Picks a built-in gradient; its colours are copied so editing them afterwards starts from there.</summary>
    public void ApplyGradient(IslandGradient g, bool byUser = false)
    {
        if (byUser)
        {
            GradientChosenByUser = true;
            AutoArtworkTheme = false; // a gradient picked by hand overrides the artwork theme
        }
        GradientKey = g.Key;
        GradientStart = g.Start;
        GradientEnd = g.End;
        GradientAngle = g.Angle;
    }

    public void ApplyCustomStyle(IslandCustomStyle st)
    {
        GradientChosenByUser = true;
        AutoArtworkTheme = false;
        GradientKey = IslandGradients.Custom;
        GradientStart = st.Start;
        GradientEnd = st.End;
        GradientAngle = st.Angle;
        Opacity = st.Opacity;
        CornerRadius = st.CornerRadius;
        ShowBorder = st.ShowBorder;
        ShowShadow = st.ShowShadow;
        Normalize();
    }

    public IslandCustomStyle ToCustomStyle(string name)
    {
        IslandStyleSnapshot();
        return new IslandCustomStyle
        {
            Name = name.Trim(), Start = GradientStart, End = GradientEnd, Angle = GradientAngle, Opacity = Opacity,
            CornerRadius = CornerRadius, ShowBorder = ShowBorder, ShowShadow = ShowShadow,
        };
    }

    // Saving while a built-in gradient is selected stores that gradient's real colours.
    private void IslandStyleSnapshot()
    {
        if (IslandGradients.Find(GradientKey) is { } g)
        {
            GradientStart = g.Start;
            GradientEnd = g.End;
            GradientAngle = g.Angle;
        }
    }

    private static double Clamp(double v, double lo, double hi, double fallback) => double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, lo, hi);

    /// <summary>Applies a preset's look. Source, position, auto-hide and the other behaviour settings stay as they are.</summary>
    public void ApplyPreset(IslandPreset p)
    {
        Preset = p.Key;
        CornerRadius = p.CornerRadius;
        ShowArtwork = p.ShowArtwork;
        ShowProgress = p.ShowProgress;
        ShowSource = p.ShowSource;
        if (!GradientChosenByUser && IslandGradients.Find(p.Gradient) is { } g) ApplyGradient(g); // a gradient the user picked is theirs to keep
        Normalize();
    }

    public const double MinCompactLyricsSize = 11, MaxCompactLyricsSize = 30;

    public IslandSettings Clone() => JsonSerializer.Deserialize<IslandSettings>(JsonSerializer.Serialize(this)) ?? new IslandSettings();
}

/// <summary>Reads and writes dynamic-island.json. Loading never throws; a damaged file is kept as a .bad copy and defaults are used.</summary>
internal static class IslandStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static string? FolderOverride { get; set; }

    private static string Folder => FolderOverride ?? SettingsStore.FolderPath;

    /// <summary>Where Drift keeps the Island's own files (settings, saved lyrics, the protected API-key file). Tests redirect it with FolderOverride.</summary>
    public static string DataFolder => Folder;

    public static string FilePath => Path.Combine(Folder, "dynamic-island.json");

    public static IslandSettings Load() => StoredFile.LoadJson(
        FilePath,
        () =>
        {
            var fresh = new IslandSettings();
            fresh.Normalize();
            return fresh;
        },
        text =>
        {
            IslandSettings s = JsonSerializer.Deserialize<IslandSettings>(text, JsonOptions) ?? throw new JsonException("The file is empty.");
            if (s.Revision < IslandSettings.CurrentRevision)
            {
                s.AutoArtworkTheme = true; // one-time: older builds left it off for users who had picked a gradient, so the artwork never showed
                s.Revision = IslandSettings.CurrentRevision;
            }

            s.Normalize();
            return s;
        },
        moveDamaged: true,
        "Could not read dynamic-island.json (it is in use or cannot be opened); using the defaults for now and keeping the file as it is",
        "Could not read dynamic-island.json; using the defaults");

    public static bool Save(IslandSettings settings)
    {
        if (!StoredFile.MaySave(settings, FilePath, "dynamic-island.json")) return false;
        try
        {
            settings.Normalize();
            settings.Revision = IslandSettings.CurrentRevision;
            Directory.CreateDirectory(Folder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not save dynamic-island.json", ex);
            return false;
        }
    }
}
