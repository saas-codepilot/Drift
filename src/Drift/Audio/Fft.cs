namespace Drift.Audio;

/// <summary>A small radix-2 fast Fourier transform. It works in memory on the numbers it is given; nothing is recorded or stored.</summary>
internal static class Fft
{
    public static bool IsPowerOfTwo(int n) => n > 1 && (n & (n - 1)) == 0;

    /// <summary>In-place forward transform of <paramref name="re"/> + i·<paramref name="im"/>. The length must be a power of two.</summary>
    public static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        if (!IsPowerOfTwo(n) || im.Length != n) throw new ArgumentException("The length must be a power of two and the same for both arrays.");
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len;
            double wlr = Math.Cos(angle), wli = Math.Sin(angle);
            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                double wr = 1, wi = 0;
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    double xr = re[b] * wr - im[b] * wi;
                    double xi = re[b] * wi + im[b] * wr;
                    re[b] = (float)(re[a] - xr);
                    im[b] = (float)(im[a] - xi);
                    re[a] = (float)(re[a] + xr);
                    im[a] = (float)(im[a] + xi);
                    double t = wr * wlr - wi * wli;
                    wi = wr * wli + wi * wlr;
                    wr = t;
                }
            }
        }
    }
}

/// <summary>
/// One analysed slice of sound: the amplitude of each frequency (1.0 = a full-scale sine) and a short picture of the wave. Only these numbers
/// leave the analyser; the samples themselves are never kept.
/// </summary>
internal sealed class AudioFrame
{
    public AudioFrame(float[] spectrum, float[] waveform, int sampleRate, double rms, long tickMs, double bpm = 0, double bpmConfidence = 0)
    {
        Bpm = bpm;
        BpmConfidence = bpmConfidence;
        Spectrum = spectrum;
        Waveform = waveform;
        SampleRate = sampleRate;
        Rms = rms;
        TickMs = tickMs;
    }

    /// <summary>Linear amplitude per FFT bin (bin i is i·SampleRate/FftSize Hz).</summary>
    public float[] Spectrum { get; }

    /// <summary>256 points, -1..1.</summary>
    public float[] Waveform { get; }

    public int SampleRate { get; }
    public double Rms { get; }

    /// <summary>The tempo found in the audio so far (0 = none), and how sure the detector is, 0..1.</summary>
    public double Bpm { get; }

    public double BpmConfidence { get; }

    /// <summary>When it was made (Environment.TickCount64), so old frames can be recognised as "nothing is playing".</summary>
    public long TickMs { get; }
}

/// <summary>
/// Turns a stream of interleaved samples into <see cref="AudioFrame"/>s: the channels are mixed to mono, the last 2048 samples are windowed (Hann) and
/// transformed every 512 new samples. It is fed from the capture thread; <see cref="Latest"/> can be read from any thread.
/// </summary>
internal sealed class SpectrumAnalyzer
{
    public const int FftSize = 2048;
    public const int Hop = 512;
    public const int WaveformPoints = 256;

    private readonly float[] _ring = new float[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly float[] _re = new float[FftSize];
    private readonly float[] _im = new float[FftSize];
    private readonly double _windowSum;
    private int _pos;
    private int _since;
    private long _filled;
    private volatile AudioFrame? _latest;
    private readonly BpmEstimator _bpm;
    private double[]? _previousBins;

    public SpectrumAnalyzer(int sampleRate)
    {
        SampleRate = Math.Max(8000, sampleRate);
        _bpm = new BpmEstimator(SampleRate / (double)Hop);
        for (int i = 0; i < FftSize; i++) _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FftSize));
        _windowSum = _window.Sum(w => (double)w);
    }

    public int SampleRate { get; }

    public AudioFrame? Latest => _latest;

    /// <summary>Adds interleaved samples (<paramref name="count"/> values in total, <paramref name="channels"/> per frame).</summary>
    public void Write(float[] interleaved, int count, int channels)
    {
        if (channels < 1) channels = 1;
        int frames = Math.Min(count, interleaved.Length) / channels;
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            int at = f * channels;
            for (int c = 0; c < channels; c++) sum += interleaved[at + c];
            _ring[_pos] = sum / channels;
            _pos = (_pos + 1) % FftSize;
            _filled++;
            if (++_since >= Hop && _filled >= FftSize)
            {
                _since = 0;
                Compute();
            }
        }
    }

    /// <summary>
    /// How much the sound between about 45 Hz and 6 kHz grew since the slice before (spectral flux of the compressed spectrum): kicks, snares and
    /// plucks make it jump, a steady tone or hum does not. This is the signal the tempo detector listens to.
    /// </summary>
    private double OnsetStrength(float[] spectrum)
    {
        double binHz = SampleRate / (double)FftSize;
        int first = 2, last = Math.Min(spectrum.Length - 1, (int)(6000 / binHz));
        bool first_ = _previousBins is null;
        _previousBins ??= new double[last + 1];
        double flux = 0;
        for (int i = first; i <= last; i++)
        {
            double c = Math.Log(1 + 200 * spectrum[i]);
            double d = c - _previousBins[i];
            if (d > 0) flux += d;
            _previousBins[i] = c;
        }

        return first_ ? 0 : flux; // the very first slice has nothing before it to compare with
    }

    private void Compute()
    {
        double energy = 0;
        for (int i = 0; i < FftSize; i++)
        {
            float s = _ring[(_pos + i) % FftSize]; // oldest first
            energy += s * s;
            _re[i] = s * _window[i];
            _im[i] = 0;
        }

        Fft.Transform(_re, _im);
        var spectrum = new float[FftSize / 2];
        double scale = 2.0 / _windowSum;
        for (int i = 0; i < spectrum.Length; i++) spectrum[i] = (float)(Math.Sqrt(_re[i] * (double)_re[i] + _im[i] * (double)_im[i]) * scale);

        var wave = new float[WaveformPoints];
        int span = FftSize / 4; // the newest quarter of the buffer, about 10 ms
        for (int i = 0; i < WaveformPoints; i++) wave[i] = _ring[(_pos + FftSize - span + i * span / WaveformPoints) % FftSize];
        double rms = Math.Sqrt(energy / FftSize);
        _bpm.Push(OnsetStrength(spectrum), rms);
        _latest = new AudioFrame(spectrum, wave, SampleRate, rms, Environment.TickCount64, _bpm.Bpm, _bpm.Confidence);
    }
}

/// <summary>
/// Turns the raw spectrum into what a picture needs: a number of log-spaced bands (0..1) between the chosen low and high frequency, with sensitivity,
/// smoothing and a beat pulse. Every picture has its own mapper, so the mini and full-screen visualizers can differ.
/// </summary>
internal sealed class BandMapper
{
    private const double FloorDb = -80, RangeDb = 70;
    private readonly double[] _bandHz;
    private double _bassAverage;
    private long _lastBeatMs;
    private double _minHz, _maxHz;
    private int _rate;
    private double _sinceLive = 10; // seconds since a live frame; starts "long ago" so a mapper that never heard anything holds nothing

    /// <summary>
    /// When the frames stop for a moment (the capture restarting, a late packet, a busy moment), the last measured bands are held this long instead of
    /// dropping to zero at once, so a short gap does not blank the picture. After that the picture falls away exactly as before, so a real pause or
    /// silence still settles; nothing is invented, the held numbers are the last real ones.
    /// </summary>
    internal const double HoldSeconds = 0.5;

    public BandMapper(int bands)
    {
        Count = Math.Clamp(bands, 4, 256);
        Bands = new float[Count];
        Peaks = new float[Count];
        _bandHz = new double[Count + 1];
    }

    public int Count { get; }
    public float[] Bands { get; }
    public float[] Peaks { get; }
    public float[] Waveform { get; } = new float[SpectrumAnalyzer.WaveformPoints];

    /// <summary>Average of the bands, 0..1.</summary>
    public float Level { get; private set; }

    /// <summary>Low-frequency energy, 0..1.</summary>
    public float Bass { get; private set; }

    /// <summary>1 right after a beat, then fading.</summary>
    public float Beat { get; private set; }

    /// <summary>The detected tempo in BPM (0 = none: silence, no clear pulse, or no sound).</summary>
    public double Bpm { get; private set; }

    public double BpmConfidence { get; private set; }

    /// <summary>The shortest time between two beats, from the tempo when there is one (else a fixed 140 ms).</summary>
    public double BeatSpacingMs => Bpm > 0 ? Math.Clamp(60000.0 / Bpm * 0.55, 140, 450) : 140;

    /// <summary>The lower edge of band i in Hz (index Count is the top edge).</summary>
    public double EdgeHz(int i) => _bandHz[Math.Clamp(i, 0, Count)];

    public void Update(AudioFrame? frame, VisualizerSettings s, double dt, long nowMs)
    {
        dt = Math.Clamp(dt, 0.001, 0.25);
        bool live = frame is not null && nowMs - frame.TickMs < 400;
        _sinceLive = live ? 0 : _sinceLive + dt;
        bool holding = !live && _sinceLive < HoldSeconds;
        double sens = Math.Clamp(s.Sensitivity, 0.1, 6);
        double minHz = Math.Clamp(s.MinHz, 20, 4000), maxHz = Math.Clamp(s.MaxHz, minHz * 2, 22000);
        if (live && (frame!.SampleRate != _rate || minHz != _minHz || maxHz != _maxHz)) Layout(minHz, maxHz, frame.SampleRate);

        double attack = Rate(0.65, dt);
        double release = Rate(0.02 + (1 - Math.Clamp(s.Smoothing, 0, 0.95)) * 0.35, dt);
        double bassNow = 0;
        double sum = 0;
        for (int i = 0; i < Count; i++)
        {
            if (holding)
            {
                sum += Bands[i];
                continue;
            }

            double target = 0;
            if (live)
            {
                double lo = _bandHz[i], hi = _bandHz[i + 1];
                double mag = MagnitudeAt(frame!, lo, hi) * sens;
                double centre = Math.Sqrt(lo * hi);
                double db = 20 * Math.Log10(mag + 1e-9) + 3.0 * Math.Log2(Math.Max(centre, 20) / 500.0);
                target = Math.Clamp((db - FloorDb) / RangeDb, 0, 1);
            }

            double v = Bands[i];
            v += (target - v) * (target > v ? attack : release);
            if (v < 0.0005) v = 0;
            Bands[i] = (float)v;
            Peaks[i] = (float)Math.Max(v, Peaks[i] - dt * 0.45);
            sum += v;
        }

        Level = (float)(sum / Count);

        if (live)
        {
            double mag = MagnitudeAt(frame!, 40, 160) * sens;
            bassNow = Math.Clamp((20 * Math.Log10(mag + 1e-9) - FloorDb) / RangeDb, 0, 1);
        }

        if (!holding) Bass = (float)(Bass + (bassNow - Bass) * Rate(0.5, dt));

        // The tempo is the detector's real finding, shown only when it is confident; it shapes the beat below (spacing and fade) and never invents beats.
        double bpmNow = live && frame!.BpmConfidence >= BpmEstimator.ShowConfidence ? frame.Bpm : 0;
        BpmConfidence = live ? frame!.BpmConfidence : 0;
        if (!holding) Bpm = bpmNow <= 0 ? 0 : Bpm <= 0 ? bpmNow : Bpm + (bpmNow - Bpm) * Rate(0.1, dt);

        if (bassNow > _bassAverage * 1.25 + 0.04 && bassNow > 0.25 && nowMs - _lastBeatMs > BeatSpacingMs)
        {
            Beat = 1;
            _lastBeatMs = nowMs;
        }
        else
        {
            Beat = (float)(Beat * Math.Exp(-dt * (Bpm > 0 ? Math.Clamp(Bpm / 60 * 3.5, 5, 12) : 7))); // a faster tempo: a quicker pulse
        }

        if (!holding) _bassAverage += (bassNow - _bassAverage) * Math.Min(1, dt * 1.2);

        for (int i = 0; i < Waveform.Length && !holding; i++)
        {
            float w = live ? frame!.Waveform[i] : 0;
            Waveform[i] += (w - Waveform[i]) * (live ? 0.85f : 0.2f);
        }
    }

    private void Layout(double minHz, double maxHz, int rate)
    {
        _minHz = minHz;
        _maxHz = maxHz;
        _rate = rate;
        double top = Math.Min(maxHz, rate / 2.0 - 1);
        for (int i = 0; i <= Count; i++) _bandHz[i] = minHz * Math.Pow(top / minHz, i / (double)Count);
    }

    private static double Rate(double ratePer60Fps, double dt) => 1 - Math.Pow(1 - ratePer60Fps, dt * 60);

    /// <summary>The strongest amplitude between two frequencies; a band narrower than one FFT bin is read by interpolating between its neighbours.</summary>
    private static double MagnitudeAt(AudioFrame f, double loHz, double hiHz)
    {
        float[] spec = f.Spectrum;
        double binHz = f.SampleRate / (double)SpectrumAnalyzer.FftSize;
        double lo = loHz / binHz, hi = hiHz / binHz;
        if (hi - lo < 1)
        {
            double c = (lo + hi) / 2;
            int i0 = Math.Clamp((int)c, 0, spec.Length - 1);
            int i1 = Math.Min(i0 + 1, spec.Length - 1);
            double frac = c - Math.Floor(c);
            return spec[i0] * (1 - frac) + spec[i1] * frac;
        }

        int a = Math.Clamp((int)Math.Ceiling(lo), 0, spec.Length - 1);
        int b = Math.Clamp((int)Math.Floor(hi), a, spec.Length - 1);
        double max = 0;
        for (int i = a; i <= b; i++) max = Math.Max(max, spec[i]);
        return max;
    }
}
