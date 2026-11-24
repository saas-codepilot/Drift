using System.Numerics;
using System.Text;

namespace Drift.Audio;

internal static class EqBands
{
    public const int Count = 10;
    public const double MinGain = -12, MaxGain = 12, Q = 1.41;
    public static readonly double[] Frequencies = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    public static readonly string[] Labels = { "31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
}

/// <summary>One second-order filter (RBJ "peaking EQ"), coefficients already divided by a0.</summary>
internal readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A1, double A2)
{
    public static BiquadCoefficients Peaking(double sampleRate, double frequency, double gainDb, double q)
    {
        double a = Math.Pow(10, gainDb / 40);
        double w0 = 2 * Math.PI * frequency / sampleRate;
        double alpha = Math.Sin(w0) / (2 * q);
        double cos = Math.Cos(w0);
        double a0 = 1 + alpha / a;
        return new BiquadCoefficients((1 + alpha * a) / a0, -2 * cos / a0, (1 - alpha * a) / a0, -2 * cos / a0, (1 - alpha / a) / a0);
    }

    /// <summary>The size of the filter's response at a frequency (1.0 = unchanged).</summary>
    public double Magnitude(double frequency, double sampleRate)
    {
        double w = 2 * Math.PI * frequency / sampleRate;
        Complex z1 = Complex.FromPolarCoordinates(1, -w), z2 = z1 * z1;
        Complex num = B0 + B1 * z1 + B2 * z2;
        Complex den = 1 + A1 * z1 + A2 * z2;
        return (num / den).Magnitude;
    }
}

/// <summary>What the equalizer is set to. Saved in audio-studio.json.</summary>
internal sealed class EqSettings
{
    public bool Enabled { get; set; } = true;
    public double PreampDb { get; set; }
    public double[] Bands { get; set; } = new double[EqBands.Count];

    /// <summary>The name of the preset the sliders started from ("Flat", "Rock", a custom name...).</summary>
    public string Preset { get; set; } = "Flat";

    /// <summary>Lowers the volume by the largest boost so that boosting a band cannot push the sound past full scale (which would crackle).</summary>
    public bool PreventClipping { get; set; } = true;

    public List<EqPreset> Custom { get; set; } = new();

    public void Normalize()
    {
        PreampDb = Clamp(PreampDb);
        Bands = Fit(Bands);
        Preset = string.IsNullOrWhiteSpace(Preset) ? "Flat" : Preset.Trim();
        Custom ??= new List<EqPreset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Custom = Custom.Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Name)).Select(p => p.Normalized())
            .Where(p => !EqPresets.IsBuiltIn(p.Name) && seen.Add(p.Name)).ToList();
    }

    public EqSettings Clone() => new()
    {
        Enabled = Enabled, PreampDb = PreampDb, Bands = (double[])Bands.Clone(), Preset = Preset, PreventClipping = PreventClipping,
        Custom = Custom.Select(p => p.Normalized()).ToList(),
    };

    internal static double Clamp(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, EqBands.MinGain, EqBands.MaxGain);

    internal static double[] Fit(double[]? bands)
    {
        var result = new double[EqBands.Count];
        if (bands is null) return result;
        for (int i = 0; i < result.Length && i < bands.Length; i++) result[i] = Clamp(bands[i]);
        return result;
    }
}

internal sealed class EqPreset
{
    public EqPreset()
    {
    }

    public EqPreset(string name, double preamp, params double[] bands)
    {
        Name = name;
        PreampDb = preamp;
        Bands = bands;
    }

    public string Name { get; set; } = "";
    public double PreampDb { get; set; }
    public double[] Bands { get; set; } = new double[EqBands.Count];

    public EqPreset Normalized() => new((Name ?? "").Trim(), EqSettings.Clamp(PreampDb), EqSettings.Fit(Bands));
}

/// <summary>The nine built-in presets and the rules for the user's own: unique names, saved, renamed, deleted and reset without touching the built-ins.</summary>
internal static class EqPresets
{
    public const int MaxNameLength = 32;

    public static readonly IReadOnlyList<EqPreset> BuiltIn = new[]
    {
        new EqPreset("Flat", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
        new EqPreset("Bass Boost", 0, 6, 5, 4, 2, 0, 0, 0, 0, 0, 0),
        new EqPreset("Treble Boost", 0, 0, 0, 0, 0, 0, 1, 2, 4, 5, 6),
        new EqPreset("Vocal", 0, -2, -3, -3, 1, 3, 4, 3, 1, 0, -1),
        new EqPreset("Rock", 0, 5, 4, 3, 1, -1, -1, 1, 3, 4, 5),
        new EqPreset("Pop", 0, -1, 2, 4, 5, 3, 0, -1, -1, -1, -1),
        new EqPreset("Jazz", 0, 3, 2, 1, 2, -2, -2, 0, 1, 2, 3),
        new EqPreset("Classical", 0, 4, 3, 3, 2, -1, -1, 0, 2, 3, 3),
        new EqPreset("Electronic", 0, 5, 4, 1, 0, -2, 2, 1, 1, 4, 5),
    };

    public static bool IsBuiltIn(string name) => BuiltIn.Any(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static EqPreset? Find(EqSettings s, string name) =>
        BuiltIn.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? s.Custom.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<string> Names(EqSettings s) => BuiltIn.Select(p => p.Name).Concat(s.Custom.Select(p => p.Name));

    /// <summary>Loads a preset into the sliders.</summary>
    public static bool Apply(EqSettings s, string name)
    {
        EqPreset? p = Find(s, name);
        if (p is null) return false;
        s.Bands = EqSettings.Fit(p.Bands);
        s.PreampDb = EqSettings.Clamp(p.PreampDb);
        s.Preset = p.Name;
        return true;
    }

    /// <summary>True when the sliders no longer match the preset they started from.</summary>
    public static bool IsModified(EqSettings s)
    {
        EqPreset? p = Find(s, s.Preset);
        if (p is null) return true;
        return Math.Abs(p.PreampDb - s.PreampDb) > 0.001 || Enumerable.Range(0, EqBands.Count).Any(i => Math.Abs(p.Bands[i] - s.Bands[i]) > 0.001);
    }

    /// <summary>Gives the current sliders back their preset's values (Flat when the preset is gone).</summary>
    public static void Reset(EqSettings s)
    {
        if (!Apply(s, s.Preset)) Apply(s, "Flat");
    }

    public static string? ValidateName(EqSettings s, string? name, string? renamingFrom = null)
    {
        string n = (name ?? "").Trim();
        if (n.Length == 0) return "Give the preset a name.";
        if (n.Length > MaxNameLength) return $"Use at most {MaxNameLength} characters.";
        if (IsBuiltIn(n)) return "That name belongs to a built-in preset. Choose another name.";
        bool taken = s.Custom.Any(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase) && !string.Equals(p.Name, renamingFrom, StringComparison.OrdinalIgnoreCase));
        return taken ? "You already have a preset with that name." : null;
    }

    /// <summary>Saves the current sliders as a custom preset (replacing a custom preset of the same name) and selects it.</summary>
    public static string? SaveCustom(EqSettings s, string name)
    {
        string? error = ValidateName(s, name, name);
        if (error is not null) return error;
        string n = name.Trim();
        var preset = new EqPreset(n, s.PreampDb, (double[])s.Bands.Clone());
        int at = s.Custom.FindIndex(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) s.Custom[at] = preset;
        else s.Custom.Add(preset);
        s.Preset = n;
        return null;
    }

    public static string? Rename(EqSettings s, string from, string to)
    {
        int at = s.Custom.FindIndex(p => string.Equals(p.Name, from, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return "Only your own presets can be renamed.";
        string? error = ValidateName(s, to, from);
        if (error is not null) return error;
        s.Custom[at].Name = to.Trim();
        if (string.Equals(s.Preset, from, StringComparison.OrdinalIgnoreCase)) s.Preset = to.Trim();
        return null;
    }

    /// <summary>Deletes one of the user's presets; the sliders stay as they are and the selection falls back to Flat's name.</summary>
    public static string? Delete(EqSettings s, string name)
    {
        int at = s.Custom.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return "Only your own presets can be deleted.";
        s.Custom.RemoveAt(at);
        if (string.Equals(s.Preset, name, StringComparison.OrdinalIgnoreCase)) s.Preset = "Flat";
        return null;
    }
}

/// <summary>
/// The sound processing itself: ten peaking filters in a row plus a preamp, per channel. Used by <see cref="DriftPlayer"/> on the audio thread; the
/// sliders change the settings from the window thread. The audio thread owns the filter plan and its memory: it notices a new settings object on its next
/// buffer and rebuilds the plan from exactly that object (the window thread never touches the plan, so a change can never be lost to a race). The filters'
/// memory is kept per band, and the overall gain is ramped across the buffer, so changing a slider or the preamp does not click.
/// </summary>
internal sealed class EqEngine
{
    private sealed class Plan
    {
        public EqSettings Source = new();
        public int SampleRate;
        public float Gain = 1;
        public bool[] Active = new bool[EqBands.Count];
        public BiquadCoefficients[] Filters = new BiquadCoefficients[EqBands.Count];
    }

    /// <summary>Output above this is bent smoothly towards full scale instead of being cut off flat (a flat cut is what sounds like crackle).</summary>
    internal const double Knee = 0.9;

    private volatile EqSettings _settings = new();
    private Plan? _plan;

    // Filter memory: one slot per band per channel, so the memory stays attached to its band when other bands are switched on or off.
    private double[] _z1 = Array.Empty<double>(), _z2 = Array.Empty<double>();
    private int _stateChannels;
    private float _gainNow = 1;

    public EqSettings Settings => _settings;

    public void Configure(EqSettings settings)
    {
        EqSettings copy = settings.Clone();
        copy.Normalize();
        _settings = copy; // the audio thread picks this object up on its next buffer
    }

    /// <summary>The effective preamp in dB, including the automatic headroom for boosted bands.</summary>
    public static double EffectivePreampDb(EqSettings s) => s.PreampDb - (s.PreventClipping ? Math.Max(0, s.Bands.Max()) : 0);

    /// <summary>The overall response in dB at a frequency (what the curve in the window shows).</summary>
    public static double ResponseDb(EqSettings s, double frequency, double sampleRate = 48000)
    {
        double mag = 1;
        for (int i = 0; i < EqBands.Count; i++)
        {
            if (Math.Abs(s.Bands[i]) < 0.01) continue;
            mag *= BiquadCoefficients.Peaking(sampleRate, EqBands.Frequencies[i], s.Bands[i], EqBands.Q).Magnitude(frequency, sampleRate);
        }

        return 20 * Math.Log10(mag) + EffectivePreampDb(s);
    }

    /// <summary>Bends a sample that is close to or beyond full scale: unchanged up to <see cref="Knee"/>, then a smooth curve that never passes 1.</summary>
    internal static float SoftLimit(double x)
    {
        double a = Math.Abs(x);
        if (a <= Knee) return (float)x;
        double room = 1 - Knee;
        double y = Knee + room * Math.Tanh((a - Knee) / room);
        return (float)(x < 0 ? -y : y);
    }

    /// <summary>Processes interleaved samples in place. Does nothing (the samples stay exactly as they are) while the equalizer is off.</summary>
    public void Process(float[] buffer, int offset, int count, int channels, int sampleRate)
    {
        EqSettings s = _settings;
        if (!s.Enabled || count <= 0 || channels < 1) return;
        Plan? plan = _plan;
        if (plan is null || !ReferenceEquals(plan.Source, s) || plan.SampleRate != sampleRate)
        {
            bool first = plan is null;
            _plan = plan = Build(s, sampleRate);
            if (first) _gainNow = plan.Gain; // nothing to ramp from the very first time
        }
        if (_stateChannels != channels)
        {
            _stateChannels = channels;
            _z1 = new double[channels * EqBands.Count];
            _z2 = new double[_z1.Length];
        }

        int frames = count / channels;
        float from = _gainNow, to = plan.Gain;
        for (int f = 0; f < frames; f++)
        {
            int at = offset + f * channels;
            float gain = from == to ? to : from + (to - from) * ((f + 1) / (float)frames);
            for (int c = 0; c < channels; c++)
            {
                double x = buffer[at + c];
                for (int b = 0; b < EqBands.Count; b++)
                {
                    if (!plan.Active[b]) continue;
                    BiquadCoefficients k = plan.Filters[b];
                    int si = c * EqBands.Count + b;
                    double y = k.B0 * x + _z1[si];
                    _z1[si] = k.B1 * x - k.A1 * y + _z2[si];
                    _z2[si] = k.B2 * x - k.A2 * y;
                    x = y;
                }

                buffer[at + c] = SoftLimit(x * gain);
            }
        }

        _gainNow = to;
    }

    private static Plan Build(EqSettings s, int sampleRate)
    {
        var plan = new Plan { Source = s, SampleRate = sampleRate, Gain = (float)Math.Pow(10, EffectivePreampDb(s) / 20) };
        for (int i = 0; i < EqBands.Count; i++)
        {
            if (Math.Abs(s.Bands[i]) < 0.01 || EqBands.Frequencies[i] >= sampleRate * 0.45) continue;
            plan.Active[i] = true;
            plan.Filters[i] = BiquadCoefficients.Peaking(sampleRate, EqBands.Frequencies[i], s.Bands[i], EqBands.Q);
        }

        return plan;
    }
}

/// <summary>
/// The same ten bands in the text format of Equalizer APO, a free, open-source system-wide equalizer that the user installs separately. Drift never
/// installs it and never edits its main config: the user adds one "Include" line.
/// </summary>
internal static class EqualizerApoExport
{
    public const string FileName = "drift-eq.txt";

    public static string Build(EqSettings s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Drift equalizer settings for Equalizer APO");
        sb.AppendLine("# Add this line to Equalizer APO's config.txt:  Include: " + FileName);
        sb.AppendLine(FormattableString.Invariant($"Preamp: {EffectivePreampDbForExport(s):0.0} dB"));
        for (int i = 0; i < EqBands.Count; i++)
        {
            sb.AppendLine(FormattableString.Invariant($"Filter {i + 1}: ON PK Fc {EqBands.Frequencies[i]:0} Hz Gain {s.Bands[i]:0.0} dB Q {EqBands.Q:0.00}"));
        }

        return sb.ToString();
    }

    private static double EffectivePreampDbForExport(EqSettings s) => EqEngine.EffectivePreampDb(s);

    /// <summary>The config folder of an installed Equalizer APO, or null when it is not installed. Only reads the registry.</summary>
    public static string? FindConfigFolder()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
            if (key?.GetValue("InstallPath") is string path && path.Length > 0)
            {
                string config = System.IO.Path.Combine(path, "config");
                if (System.IO.Directory.Exists(config)) return config;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            // Not readable: treat as not installed.
        }

        return null;
    }
}
