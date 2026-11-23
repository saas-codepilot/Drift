using System.IO;
using System.Text.Json;
using MacAerialScreenSaver.Dynamic;
using System.Windows.Media;

namespace MacAerialScreenSaver.Audio;

internal sealed class VisualizerSettings
{
    public static readonly (string Key, string Label)[] Styles =
    {
        ("bars", "Spectrum Bars"), ("circular", "Circular"), ("waveform", "Waveform"), ("particles", "Particle Universe"),
        ("fluid", "Fluid"), ("aurora", "Aurora"), ("tunnel", "3D Tunnel"), ("edge", "Edge Glow"),
    };

    public static readonly (string Key, string Label)[] ColorModes = { ("drift", "Drift colours"), ("spectrum", "Rainbow spectrum"), ("single", "One colour") };

    public string Style { get; set; } = "bars";
    public double Sensitivity { get; set; } = 1.0;
    public double Smoothing { get; set; } = 0.6;
    public double MinHz { get; set; } = 30;
    public double MaxHz { get; set; } = 16000;
    public double Speed { get; set; } = 1.0;
    public string ColorMode { get; set; } = "drift";
    public string SingleColor { get; set; } = "#4F7CFF";

    /// <summary>Use the colours of the playing song's artwork (the Dynamic Island's theme) when they are known.</summary>
    public bool ArtworkColors { get; set; } = true;

    public double BeatReaction { get; set; } = 0.6;

    /// <summary>The frame rate cap: 60, 30 or 20.</summary>
    public int Fps { get; set; } = 60;

    /// <summary>Fewer bands and particles, for weak PCs and batteries.</summary>
    public bool PowerSaver { get; set; }

    /// <summary>Show a mini visualizer in the expanded Dynamic Island.</summary>
    public bool ShowInIsland { get; set; }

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
        Fps = Fps >= 60 ? 60 : Fps >= 30 ? 30 : 20;
    }

    public VisualizerSettings Clone() => JsonSerializer.Deserialize<VisualizerSettings>(JsonSerializer.Serialize(this)) ?? new VisualizerSettings();

    private static double Fix(double v, double min, double max, double fallback) => double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, max);
}

internal sealed class AudioStudioSettings
{
    public int Version { get; set; } = 1;
    public EqSettings Equalizer { get; set; } = new();
    public VisualizerSettings Visualizer { get; set; } = new();

    public void Normalize()
    {
        Equalizer ??= new EqSettings();
        Equalizer.Normalize();
        Visualizer ??= new VisualizerSettings();
        Visualizer.Normalize();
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

    private AudioStudioSettings Load()
    {
        AudioStudioSettings loaded = new();
        try
        {
            if (File.Exists(_path))
            {
                loaded = JsonSerializer.Deserialize<AudioStudioSettings>(File.ReadAllText(_path)) ?? new AudioStudioSettings();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Error("audio-studio.json could not be read; defaults are used", ex);
            try { File.Copy(_path, _path + ".bad", true); } catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            loaded = new AudioStudioSettings();
        }

        loaded.Normalize();
        return loaded;
    }

    public void Save()
    {
        lock (_lock)
        {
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
    public void Edited()
    {
        Settings.Normalize();
        Eq.Configure(Settings.Equalizer);
        Changed?.Invoke();
        SaveSoon();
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
