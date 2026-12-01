using System.IO;
using System.Text.Json;
using Drift.Dynamic;
using System.Windows.Media;

namespace Drift.Audio;

internal sealed class VisualizerSettings
{
    public static readonly (string Key, string Label)[] Styles =
    {
        ("bars", "Spectrum Bars"), ("circular", "Circular"), ("waveform", "Waveform"), ("particles", "Particle Universe"),
        ("fluid", "Fluid"), ("aurora", "Aurora"), ("tunnel", "3D Tunnel"), ("edge", "Edge Glow"),
    };

    public static readonly (string Key, string Label)[] ColorModes = { ("drift", "Drift colours"), ("spectrum", "Rainbow spectrum"), ("single", "One colour"), ("custom", "Custom spectrum (colour wheel)") };

    public string Style { get; set; } = "bars";
    public double Sensitivity { get; set; } = 1.0;
    public double Smoothing { get; set; } = 0.6;
    public double MinHz { get; set; } = 30;
    public double MaxHz { get; set; } = 16000;
    public double Speed { get; set; } = 1.0;
    public string ColorMode { get; set; } = "drift";
    public string SingleColor { get; set; } = "#4F7CFF";

    /// <summary>The three colours of the "custom" spectrum: low sounds, middle sounds, high sounds. Each is chosen with the colour wheel.</summary>
    public string CustomColor1 { get; set; } = "#FF4F8B";

    public string CustomColor2 { get; set; } = "#FFD166";

    public string CustomColor3 { get; set; } = "#4FD1FF";

    /// <summary>Use the colours of the playing song's artwork (the Dynamic Island's theme) when they are known.</summary>
    public bool ArtworkColors { get; set; } = true;

    public double BeatReaction { get; set; } = 0.6;

    /// <summary>The frame rate cap: 60, 30 or 20.</summary>
    public int Fps { get; set; } = 60;

    /// <summary>Fewer bands and particles, for weak PCs and batteries.</summary>
    public bool PowerSaver { get; set; }

    /// <summary>Draw in the lighter power-saver mode (20 fps, fewer details) while the PC runs on its battery, whatever the Performance setting says. Has no effect on a PC with no battery.</summary>
    public bool PowerSaverOnBattery { get; set; } = true;

    /// <summary>Show a mini visualizer in the expanded Dynamic Island.</summary>
    public bool ShowInIsland { get; set; }

    /// <summary>The name of the preset the settings started from (a built-in or one of the user's).</summary>
    public string Preset { get; set; } = VisualizerPresets.DefaultName;

    /// <summary>The user's own presets.</summary>
    public List<VisualizerPreset> Custom { get; set; } = new();

    public static bool IsStyle(string? key) => Styles.Any(s => s.Key == key);

    public void Normalize()
    {
        if (!IsStyle(Style)) Style = "bars";
        Sensitivity = Fix(Sensitivity, 0.25, 4, 1);
        Smoothing = Fix(Smoothing, 0, 0.95, 0.6);
        MinHz = Fix(MinHz, 20, 2000, 30);
        MaxHz = Fix(MaxHz, 2000, 20000, 16000);
        if (MaxHz < MinHz * 2) MaxHz = Math.Min(20000, MinHz * 2);
        Speed = Fix(Speed, 0.25, 3, 1);
        BeatReaction = Fix(BeatReaction, 0, 1, 0.6);
        if (!ColorModes.Any(m => m.Key == ColorMode)) ColorMode = "drift";
        SingleColor = ColorMath.Normalize(SingleColor, "#4F7CFF");
        CustomColor1 = ColorMath.Normalize(CustomColor1, "#FF4F8B");
        CustomColor2 = ColorMath.Normalize(CustomColor2, "#FFD166");
        CustomColor3 = ColorMath.Normalize(CustomColor3, "#4FD1FF");
        Fps = Fps >= 60 ? 60 : Fps >= 30 ? 30 : 20;
        Custom ??= new List<VisualizerPreset>();
        // A preset of the user's whose name is now taken by one of the added built-in presets is kept under a new name, never dropped.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<VisualizerPreset>();
        string selected = (Preset ?? "").Trim();
        foreach (VisualizerPreset p in Custom.Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Name)).Select(p => p.Normalized()))
        {
            if (p.Name.Length > VisualizerPresets.MaxNameLength) continue;
            if (VisualizerPresetCatalog.Added.Any(a => string.Equals(a.Name, p.Name, StringComparison.OrdinalIgnoreCase)))
            {
                string was = p.Name;
                p.Name = FreeName(p.Name, seen, Custom);
                if (string.Equals(was, selected, StringComparison.OrdinalIgnoreCase)) Preset = p.Name; // it was the user's own look that was selected
            }

            if (VisualizerPresets.IsBuiltIn(p.Name)) continue; // a saved preset that borrows one of the original ten names is invalid, as before
            if (seen.Add(p.Name)) kept.Add(p);
        }

        Custom = kept;
        Preset = string.IsNullOrWhiteSpace(Preset) ? VisualizerPresets.DefaultName : Preset.Trim();
    }

    private static string FreeName(string name, HashSet<string> seen, List<VisualizerPreset> all)
    {
        string stem = name.Length > VisualizerPresets.MaxNameLength - 9 ? name[..(VisualizerPresets.MaxNameLength - 9)] : name;
        string candidate = stem + " (mine)";
        for (int i = 2; i < 1000 && (seen.Contains(candidate) || VisualizerPresets.IsBuiltIn(candidate) || all.Any(o => o is not null && string.Equals(o.Name?.Trim(), candidate, StringComparison.OrdinalIgnoreCase))); i++) candidate = stem + " (mine " + i + ")";
        return candidate;
    }

    public VisualizerSettings Clone() => JsonSerializer.Deserialize<VisualizerSettings>(JsonSerializer.Serialize(this)) ?? new VisualizerSettings();

    private static double Fix(double v, double min, double max, double fallback) => double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, max);
}

internal sealed class AudioStudioSettings
{
    public int Version { get; set; } = 1;
    public EqSettings Equalizer { get; set; } = new();
    public VisualizerSettings Visualizer { get; set; } = new();

    /// <summary>Which sound the visualizer and the tempo detector listen to.</summary>
    public AudioSourceSettings Source { get; set; } = new();

    /// <summary>The small visualizer that floats on the desktop.</summary>
    public FloatingModeSettings Floating { get; set; } = new();

    /// <summary>The visualizer along the screen edges.</summary>
    public EdgeModeSettings Edge { get; set; } = new();

    public void Normalize()
    {
        Equalizer ??= new EqSettings();
        Equalizer.Normalize();
        Visualizer ??= new VisualizerSettings();
        Visualizer.Normalize();
        Source ??= new AudioSourceSettings();
        Source.Normalize();
        Floating ??= new FloatingModeSettings();
        Floating.Normalize();
        Edge ??= new EdgeModeSettings();
        Edge.Normalize();
    }
}

/// <summary>The floating mini visualizer: whether it is on, and where it was left (physical pixels in Windows' virtual-desktop coordinates; negative values are normal on a monitor left of the main one).</summary>
internal sealed class FloatingModeSettings
{
    public const int MinWidth = 160, MinHeight = 60, DefaultWidth = 360, DefaultHeight = 120;

    public bool Enabled { get; set; }
    public bool HasPosition { get; set; }
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; } = DefaultWidth;
    public int Height { get; set; } = DefaultHeight;
    public double Opacity { get; set; } = 0.92;
    public bool AlwaysOnTop { get; set; } = true;

    public void Normalize()
    {
        Width = Math.Clamp(Width, MinWidth, 8000);
        Height = Math.Clamp(Height, MinHeight, 8000);
        Left = Math.Clamp(Left, -40000, 40000);
        Top = Math.Clamp(Top, -40000, 40000);
        Opacity = double.IsNaN(Opacity) ? 0.92 : Math.Clamp(Opacity, 0.3, 1);
    }
}

/// <summary>The edge visualizer: click-through glow along the edges of the screen(s).</summary>
internal sealed class EdgeModeSettings
{
    public bool Enabled { get; set; }

    /// <summary>On every monitor (true) or only the main one.</summary>
    public bool AllMonitors { get; set; } = true;

    public double Opacity { get; set; } = 0.85;

    /// <summary>
    /// Step aside while a full-screen app, game, video or presentation is in front (true, as before) or stay on top of it (false). Drift's own screen
    /// saver always wins, because the glow would only cover it.
    /// </summary>
    public bool HideInFullscreen { get; set; } = true;

    public const double MinCoverage = 0.03, MaxCoverage = 0.5, DefaultCoverage = 0.12;

    /// <summary>How far the glow may reach into the screen from each edge, as a share of the screen's shorter side (3 % to 50 %).</summary>
    public double Coverage { get; set; } = DefaultCoverage;

    public void Normalize()
    {
        Opacity = double.IsNaN(Opacity) ? 0.85 : Math.Clamp(Opacity, 0.2, 1);
        Coverage = double.IsNaN(Coverage) || double.IsInfinity(Coverage) ? DefaultCoverage : Math.Clamp(Coverage, MinCoverage, MaxCoverage);
    }
}

/// <summary>audio-studio.json next to the Island's settings. Written through a temp file; a damaged file is kept as .bad and defaults are used.</summary>
internal sealed class AudioStudioStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _lock = new();
    private readonly string _path;

    public AudioStudioStore(string? path = null)
    {
        _path = path ?? Path.Combine(IslandStore.DataFolder, "audio-studio.json");
        Settings = Load();
    }

    public AudioStudioSettings Settings { get; }

    public string FilePath => _path;

    private AudioStudioSettings Load() => StoredFile.LoadJson(
        _path,
        () =>
        {
            var fresh = new AudioStudioSettings();
            fresh.Normalize();
            return fresh;
        },
        text =>
        {
            AudioStudioSettings loaded = JsonSerializer.Deserialize<AudioStudioSettings>(text) ?? new AudioStudioSettings();
            loaded.Normalize();
            return loaded;
        },
        moveDamaged: false,
        "audio-studio.json could not be read (it is in use or cannot be opened); defaults are used for now and the file is kept as it is",
        "audio-studio.json could not be read; defaults are used");

    public void Save()
    {
        lock (_lock)
        {
            if (!StoredFile.MaySave(Settings, _path, "audio-studio.json")) return;
            try
            {
                Settings.Normalize();
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(Settings, JsonOptions));
                File.Move(temp, _path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("audio-studio.json could not be saved", ex);
            }
        }
    }
}

/// <summary>
/// The one place the rest of the app talks to: the saved settings, the equalizer engine that <see cref="DriftPlayer"/> uses, the loopback analysis
/// (started only while something is showing a visualizer) and the artwork colours the Island last picked.
/// </summary>
internal sealed class AudioStudio
{
    private static readonly Lazy<AudioStudio> SharedLazy = new(() => new AudioStudio(new AudioStudioStore(), new AudioAnalysisService()));
    private Timer? _saveTimer;

    public static AudioStudio Shared => SharedLazy.Value;

    public AudioStudio(AudioStudioStore store, AudioAnalysisService analysis)
    {
        Store = store;
        Analysis = analysis;
        Eq = new EqEngine();
        Eq.Configure(store.Settings.Equalizer);
        Analysis.SetSource(store.Settings.Source.ToSelection()); // nothing is opened until a visualizer asks to listen
    }

    public AudioStudioStore Store { get; }
    public AudioAnalysisService Analysis { get; }
    public EqEngine Eq { get; }
    public AudioStudioSettings Settings => Store.Settings;

    public Color? ArtworkStart { get; private set; }
    public Color? ArtworkEnd { get; private set; }

    /// <summary>Raised on any change, from any thread.</summary>
    public event Action? Changed;

    /// <summary>Called by the Island whenever a new song's colours are picked (null clears them).</summary>
    public void SetArtwork(Color? start, Color? end)
    {
        ArtworkStart = start;
        ArtworkEnd = end;
    }

    /// <summary>Applies the equalizer settings to the engine, raises <see cref="Changed"/> and saves shortly afterwards (slider drags are collapsed into one write).</summary>
    public void Edited(object? origin = null)
    {
        Settings.Normalize();
        Eq.Configure(Settings.Equalizer);
        Changed?.Invoke();
        EqEdited?.Invoke(origin);
        SaveSoon();
    }

    /// <summary>
    /// Raised (from the thread that made the change) after the equalizer settings changed. The argument is whoever made the change, so a view can ignore its
    /// own edits and redraw only for the others (the Audio Studio window and the Dynamic Island show the same settings and stay in step through this).
    /// </summary>
    public event Action<object?>? EqEdited;

    /// <summary>Changes the one equalizer through the one engine: used by every place that shows the sliders.</summary>
    public void EditEqualizer(Action<EqSettings> change, object? origin = null)
    {
        change(Settings.Equalizer);
        Edited(origin);
    }

    /// <summary>
    /// Chooses what to listen to: all system audio, one application, or the Drift Player. The choice is saved, and a running visualizer switches
    /// over at once (the old capture is released first).
    /// </summary>
    public void SelectSource(AudioSourceSelection selection)
    {
        Settings.Source.Set(selection);
        Analysis.SetSource(Settings.Source.ToSelection());
        Changed?.Invoke();
        SaveSoon();
    }

    /// <summary>Raised (from the UI thread) when a visualizer preset was applied from somewhere other than the Audio Studio window, so an open window can show it.</summary>
    public event Action? VisualizerChanged;

    /// <summary>Switches the live visualizer to a preset. Only the settings change: the audio listener keeps running and every visualizer on screen redraws on its next frame.</summary>
    public bool ApplyVisualizerPreset(string name)
    {
        if (!VisualizerPresets.Apply(Settings.Visualizer, name)) return false;
        Changed?.Invoke();
        VisualizerChanged?.Invoke();
        SaveSoon();
        return true;
    }

    public void SaveSoon()
    {
        _saveTimer?.Dispose();
        _saveTimer = new Timer(_ => Store.Save(), null, 400, Timeout.Infinite);
    }

    public void SaveNow()
    {
        _saveTimer?.Dispose();
        _saveTimer = null;
        Store.Save();
    }
}
