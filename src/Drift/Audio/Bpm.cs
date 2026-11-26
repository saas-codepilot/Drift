namespace Drift.Audio;

/// <summary>
/// Live tempo detection from the real audio. It is fed one "onset strength" number per analysis slice (how much the spectrum grew since the slice before:
/// spectral flux), keeps the last 8 seconds of them, and every half second looks for the repeat period in that history with an autocorrelation. A tempo is
/// only published once several estimates agree, is smoothed while it stays the same, switches to a different tempo only after the new one has been
/// found again and again, and is withdrawn (0 = unknown) when the sound is silent or has no clear pulse. Nothing here is random or invented: with no rhythm
/// in the sound there is no number.
/// </summary>
internal sealed class BpmEstimator
{
    /// <summary>Below this confidence the number is not shown as a tempo.</summary>
    public const double ShowConfidence = 0.4;

    /// <summary>Below this level (linear RMS, about -60 dBFS) the sound counts as silence.</summary>
    public const double SilenceRms = 0.001;

    public const double MinBpm = 55, MaxBpm = 200;
    private const double WindowSeconds = 8, MinSeconds = 4, EstimateEverySeconds = 0.5;
    private const double MinOnsetStrength = 0.05; // the detrended onset signal must move at least this much (a steady tone or hum does not)
    private const double MinPulsiness = 4.0;     // the strongest onset must be at least 4 times the average onset (beats: 9 and up in tests; pads: about 3; noise: 1)
    private const double SameTempo = 0.04;        // within 4 %: the same tempo

    private readonly double _rate;
    private readonly double[] _ring;
    private readonly double[] _ordered;
    private readonly int _estimateEvery;
    private int _write, _count, _sinceEstimate, _silent, _weak, _pendingCount, _unsupported, _dead;
    private double _pending;

    /// <summary>Onset slices per second (the analyser's sample rate divided by its hop).</summary>
    public BpmEstimator(double envelopeRate)
    {
        _rate = Math.Max(10, envelopeRate);
        _ring = new double[(int)Math.Ceiling(_rate * WindowSeconds)];
        _ordered = new double[_ring.Length];
        _estimateEvery = Math.Max(1, (int)(_rate * EstimateEverySeconds));
    }

    /// <summary>The tempo in beats per minute, or 0 when there is none to report.</summary>
    public double Bpm { get; private set; }

    /// <summary>0..1: how clear the pulse is.</summary>
    public double Confidence { get; private set; }

    public void Reset()
    {
        _write = _count = _sinceEstimate = _weak = _pendingCount = _unsupported = _dead = 0;
        _pending = 0;
        Bpm = 0;
        Confidence = 0;
    }

    /// <summary>Adds one slice: its onset strength and its loudness (RMS).</summary>
    public void Push(double flux, double rms)
    {
        if (rms < SilenceRms)
        {
            if (++_silent > _rate) Reset(); // a second of silence forgets everything: a new song starts from scratch
            else Add(0);
            return;
        }

        _silent = 0;
        Add(flux);
    }

    private void Add(double flux)
    {
        _ring[_write] = double.IsFinite(flux) ? flux : 0;
        _write = (_write + 1) % _ring.Length;
        if (_count < _ring.Length) _count++;
        if (++_sinceEstimate < _estimateEvery || _count < _rate * MinSeconds) return;
        _sinceEstimate = 0;
        int start = _count < _ring.Length ? 0 : _write;
        for (int i = 0; i < _count; i++) _ordered[i] = _ring[(start + i) % _ring.Length];
        if (BeatStopped(_ordered, _count, _rate))
        {
            // The last couple of seconds hold no onsets at all, although the history still has some (a breakdown, a pause, a fade out): the beat that
            // was playing is gone, so its number is withdrawn instead of being held on the strength of old history. Nothing is estimated from half-empty history.
            Confidence *= 0.7;
            if (++_dead >= 2)
            {
                Bpm = 0;
                Confidence = 0;
                _pendingCount = _unsupported = _weak = 0;
            }

            return;
        }

        _dead = 0;
        (double bpm, double confidence) = Estimate(_ordered, _count, _rate);
        Accept(bpm, confidence);
    }

    private const double RecentSeconds = 2.5, RecentShare = 0.12;

    /// <summary>True when the newest 2.5 seconds of the onset history are almost flat compared with the strongest onset in the whole history.</summary>
    internal static bool BeatStopped(double[] history, int count, double rate)
    {
        int recent = (int)(RecentSeconds * rate);
        if (count < recent * 2) return false;
        double all = 0, newest = 0;
        for (int i = 0; i < count; i++)
        {
            double v = history[i];
            if (v > all) all = v;
            if (i >= count - recent && v > newest) newest = v;
        }

        return all > 0 && newest < all * RecentShare;
    }

    private void Accept(double candidate, double confidence)
    {
        if (confidence < 0.3 || candidate <= 0)
        {
            Confidence *= 0.85;
            if (++_weak >= 6) // three seconds without a clear pulse: there is no tempo to show
            {
                Bpm = 0;
                Confidence = 0;
                _pendingCount = 0;
            }

            return;
        }

        _weak = 0;
        if (Bpm <= 0)
        {
            Agree(candidate);
            if (_pendingCount >= 3) Take(_pending, confidence); // three estimates in a row agree: now it is a tempo
            return;
        }

        if (Near(candidate, Bpm))
        {
            // Follows the music: a slowly drifting tempo is tracked, and the confidence follows how clear the pulse is right now.
            Bpm += (candidate - Bpm) * 0.4;
            Confidence += (confidence - Confidence) * 0.4;
            _pendingCount = 0;
            _unsupported = 0;
            return;
        }

        if (Near(candidate, Bpm * 2) || Near(candidate, Bpm / 2)) // double or half time of the same pulse: keep the tempo we have
        {
            _unsupported = 0;
            return;
        }

        // Something else was found. The tempo we hold is no longer supported by what is playing: if that goes on for 5 seconds it is withdrawn
        // (a stale number is worse than none), and a new tempo found again and again takes its place quickly.
        _unsupported++;
        Agree(candidate);
        if (_pendingCount >= 4 && confidence >= ShowConfidence)
        {
            Take(_pending, confidence);
            return;
        }

        if (_unsupported >= 10)
        {
            Bpm = 0;
            Confidence = 0;
            _unsupported = 0;
        }
    }

    private void Agree(double candidate)
    {
        if (_pendingCount > 0 && Near(candidate, _pending))
        {
            _pending += (candidate - _pending) / (_pendingCount + 1);
            _pendingCount++;
        }
        else
        {
            _pending = candidate;
            _pendingCount = 1;
        }
    }

    private void Take(double bpm, double confidence)
    {
        Bpm = bpm;
        Confidence = confidence;
        _pendingCount = 0;
        _unsupported = 0;
    }

    private static bool Near(double a, double b) => b > 0 && Math.Abs(a - b) / b <= SameTempo;

    /// <summary>
    /// The most likely tempo in an onset history (oldest first) and how clear it is. The onset signal is detrended, its autocorrelation is
    /// searched between <see cref="MinBpm"/> and <see cref="MaxBpm"/> with a mild preference for everyday tempi (so a pulse and its slower
    /// multiples do not trade places), and the peak is refined by parabolic interpolation to a fraction of a slice.
    /// </summary>
    internal static (double Bpm, double Confidence) Estimate(double[] history, int n, double rate)
    {
        if (n < rate * 2) return (0, 0);
        int w = Math.Max(3, (int)(rate * 0.6));
        var x = new double[n];
        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + history[i];
        double energy = 0;
        for (int i = 0; i < n; i++)
        {
            int lo = Math.Max(0, i - w / 2), hi = Math.Min(n, i + w / 2 + 1);
            x[i] = history[i] - (prefix[hi] - prefix[lo]) / (hi - lo);
            energy += x[i] * x[i];
        }

        if (Math.Sqrt(energy / n) < MinOnsetStrength || energy < 1e-9) return (0, 0);

        // A rhythm is made of sharp onsets: the strongest ones stand well above the average. A sustained pad, a hum or noise wobbles around its average
        // without peaks, and its wobble can repeat by accident at some "tempo" - that is not a beat, so it gets no number.
        double peak = 0, mean = 0;
        for (int i = 0; i < n; i++)
        {
            if (history[i] > peak) peak = history[i];
            mean += history[i];
        }

        mean /= n;
        if (mean > 0 && peak / mean < MinPulsiness) return (0, 0);

        int lagMin = (int)Math.Ceiling(rate * 60 / MaxBpm), lagMax = Math.Min((int)(rate * 60 / MinBpm), n / 2);
        if (lagMax - lagMin < 4) return (0, 0);
        var r = new double[lagMax + 2];
        for (int lag = lagMin - 1; lag <= lagMax + 1; lag++)
        {
            double sum = 0;
            for (int i = 0; i + lag < n; i++) sum += x[i] * x[i + lag];
            r[lag] = sum / energy;
        }

        double bestScore = double.MinValue, meanU = 0;
        int best = -1, counted = 0;
        for (int lag = lagMin; lag <= lagMax; lag++)
        {
            meanU += r[lag] * n / (n - lag);
            counted++;
            if (lag == lagMin || lag == lagMax || r[lag] < r[lag - 1] || r[lag] < r[lag + 1]) continue; // only peaks
            double bpm = 60 * rate / lag;
            double octaves = Math.Log2(bpm / 125);
            double score = r[lag] * Math.Exp(-0.5 * octaves * octaves);
            if (score > bestScore)
            {
                bestScore = score;
                best = lag;
            }
        }

        if (best < 0) return (0, 0);
        meanU /= counted;
        double a = r[best - 1], b = r[best], c = r[best + 1], d = a - 2 * b + c;
        double offset = Math.Abs(d) > 1e-12 ? Math.Clamp(0.5 * (a - c) / d, -1, 1) : 0;
        double prominence = r[best] * n / (n - best) - meanU;
        double confidence = Math.Clamp((prominence - 0.08) / 0.4, 0, 1);
        return (60 * rate / (best + offset), confidence);
    }
}

/// <summary>How a tempo is written in the window: "128 BPM", "~128 BPM" when the pulse is only fairly clear, and "— BPM" when there is nothing to show.</summary>
internal static class BpmDisplay
{
    public static string Format(double bpm, double confidence)
    {
        if (bpm <= 0 || confidence < BpmEstimator.ShowConfidence) return "— BPM";
        string number = Math.Round(bpm).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        return confidence < 0.65 ? "~" + number + " BPM" : number + " BPM";
    }

    public static string Describe(double bpm, double confidence, bool listening)
    {
        if (!listening) return "No sound is reaching the visualizer.";
        if (bpm <= 0 || confidence < BpmEstimator.ShowConfidence) return "Listening for a steady beat...";
        return confidence < 0.65 ? "Tempo found, still settling." : "Steady tempo.";
    }
}
