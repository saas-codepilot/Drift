namespace Drift.Audio;

internal enum EdgeSide { Top, Right, Bottom, Left }

/// <summary>The rendering styles of the edge visualizer. The preset's style chooses one (see <see cref="EdgeStyles.For"/>).</summary>
internal enum EdgeStyle { Glow, Bars, Wave, Aurora, Fluid, Particles }

/// <summary>The three frequency regions the edges show: the bottom edge is the bass, the left and right edges the mids, the top edge the treble.</summary>
internal enum EdgeGroup { Bass, Mid, Treble }

internal static class EdgeStyles
{
    /// <summary>The edge style a preset's own style is drawn as on the screen edges.</summary>
    public static EdgeStyle For(string? presetStyle) => presetStyle switch
    {
        "bars" => EdgeStyle.Bars,
        "waveform" => EdgeStyle.Wave,
        "aurora" => EdgeStyle.Aurora,
        "fluid" => EdgeStyle.Fluid,
        "circular" => EdgeStyle.Fluid,    // a ring pulsing with the sound becomes a liquid glow that swells with it
        "particles" => EdgeStyle.Particles,
        "tunnel" => EdgeStyle.Particles,  // streaks rushing in from the edges
        _ => EdgeStyle.Glow,
    };

    public static string Key(EdgeStyle s) => s.ToString().ToLowerInvariant();

    public static EdgeGroup GroupOf(EdgeSide side) => side switch { EdgeSide.Bottom => EdgeGroup.Bass, EdgeSide.Top => EdgeGroup.Treble, _ => EdgeGroup.Mid };

    /// <summary>The part of the (log-spaced) band list a group reads, as fractions of the band count: about 30-200 Hz, 200 Hz-2.2 kHz and 2.2-16 kHz with the default range.</summary>
    public static (double From, double To) Range(EdgeGroup g) => g switch
    {
        EdgeGroup.Bass => (0.0, 0.30),
        EdgeGroup.Mid => (0.30, 0.68),
        _ => (0.68, 1.0),
    };
}

internal struct EdgeParticle
{
    public EdgeSide Side;

    /// <summary>Where along the edge it started (0..1).</summary>
    public float A;

    /// <summary>How far in it is, as a share of the reach.</summary>
    public float Dist;
    public float Speed, Life, Drift, Size, Hue;
}

/// <summary>
/// The motion of the edge visualizer, with no drawing: it turns the numbers of a <see cref="BandMapper"/> (the FFT's log-spaced bands, the beat and the real
/// waveform) into a height for every position along each of the four edges. Bass drives the bottom edge, the mids the sides and the treble the top, each
/// scaled against its own recent range so that all three are always clearly alive, with a fast attack and an adjustable release. Nothing here is random and
/// nothing moves without sound: when the bands fall to zero the heights settle smoothly to zero.
/// </summary>
internal sealed class EdgeEngine
{
    public const int Cells = 128, WavePoints = 128, MaxParticles = 160;
    private const double GateLow = 0.16, GateSpan = 0.14; // band levels below 0.16 (about -68 dB) are noise, not music; fully open from 0.30

    private readonly float[][] _height = { new float[Cells], new float[Cells], new float[Cells], new float[Cells] };
    private readonly float[][] _peak = { new float[Cells], new float[Cells], new float[Cells], new float[Cells] };
    private readonly float[] _target = new float[Cells];
    private readonly float[] _tmp = new float[Cells];
    private readonly double[] _floor = new double[3], _top = new double[3], _gateOpen = new double[3];

    /// <summary>The noise gate opens at once but closes over this many seconds, so a band that dips below the cutoff for a moment between beats does not switch its edge off and on.</summary>
    private const double GateHoldSeconds = 0.5;
    private readonly float[] _groupLevel = new float[3];
    private readonly EdgeParticle[] _particles = new EdgeParticle[MaxParticles];
    private int _particleCount, _spawned;
    private double _wavePeak;

    public double Time { get; private set; }

    /// <summary>The beat pulse of the mapper (1 right after a beat, fading).</summary>
    public float Beat { get; private set; }

    /// <summary>The real waveform (-1..1), normalised, and zero when there is no sound.</summary>
    public float[] Wave { get; } = new float[WavePoints];

    public int ParticleCount => _particleCount;

    public ReadOnlySpan<EdgeParticle> Particles => new(_particles, 0, _particleCount);

    public float[] Heights(EdgeSide side) => _height[(int)side];

    public float[] Peaks(EdgeSide side) => _peak[(int)side];

    /// <summary>The loudest height of a group's edge, 0..1.</summary>
    public float GroupLevel(EdgeGroup g) => _groupLevel[(int)g];

    /// <summary>The tallest height anywhere.</summary>
    public float Energy => Math.Max(Math.Max(_groupLevel[0], _groupLevel[1]), _groupLevel[2]);

    /// <summary>True when something is still showing: a height, a peak marker, a particle or the waveform.</summary>
    public bool HasMotion { get; private set; }

    /// <summary>True when nothing is moving any more: every height and peak is zero and no particle is left.</summary>
    public bool IsResting => !HasMotion;

    /// <summary>How open the noise gate of a group is, 0 (closed) to 1 (open); for tests of the hold.</summary>
    internal double GateOpen(EdgeGroup g) => _gateOpen[(int)g];

    /// <summary>The group's raw (before normalising) loudest band, for tests of the frequency mapping.</summary>
    public float RawGroupMax(EdgeGroup g) => _raw[(int)g];

    private readonly float[] _raw = new float[3];

    public void Update(BandMapper m, VisualizerSettings s, double dt)
    {
        dt = Math.Clamp(dt, 0.001, 0.1);
        Time += dt * Math.Clamp(double.IsFinite(s.Speed) ? s.Speed : 1, 0.1, 4);
        double sens = Math.Pow(Math.Clamp(double.IsFinite(s.Sensitivity) ? s.Sensitivity : 1, 0.1, 6), 0.5);
        double smooth = Math.Clamp(double.IsFinite(s.Smoothing) ? s.Smoothing : 0.6, 0, 0.95);
        double kAttack = 1 - Math.Exp(-dt / 0.02);
        double kRelease = 1 - Math.Exp(-dt / (0.05 + smooth * 0.45));
        Beat = m.Beat;

        int half = Cells / 2;
        var samples = new float[3][];
        for (int g = 0; g < 3; g++)
        {
            samples[g] = new float[half];
            (double from, double to) = EdgeStyles.Range((EdgeGroup)g);
            double max = 0, min = 1;
            for (int k = 0; k < half; k++)
            {
                double u = k / (double)(half - 1);
                double pos = (from + u * (to - from)) * (m.Count - 1);
                int i = (int)pos, j = Math.Min(i + 1, m.Count - 1);
                double v = m.Bands[i] + (m.Bands[j] - m.Bands[i]) * (pos - i);
                samples[g][k] = (float)v;
                max = Math.Max(max, v);
                min = Math.Min(min, v);
            }

            _raw[g] = (float)max;
            // Each group is scaled against its own recent range, so a quiet bass line and a loud hi-hat are both plainly visible. The range adapts over a few
            // seconds; below a small absolute level nothing is shown at all (the gate), so a near-silent signal is never blown up into a picture.
            double gateNow = Math.Clamp((max - GateLow) / GateSpan, 0, 1);
            _gateOpen[g] = gateNow >= _gateOpen[g] ? gateNow : Math.Max(gateNow, _gateOpen[g] - dt / GateHoldSeconds);
            double gate = _gateOpen[g];
            if (max > 0.02)
            {
                _top[g] = Math.Max(max, _top[g] - dt * 0.10);
                _floor[g] += (min - _floor[g]) * Math.Min(1, (min < _floor[g] ? 6.0 : 0.25) * dt);
            }
            else
            {
                _top[g] = Math.Max(0, _top[g] - dt * 0.5);
                _floor[g] += (0 - _floor[g]) * Math.Min(1, dt * 2);
            }

            double span = Math.Max(_top[g] - _floor[g], 0.30);
            for (int k = 0; k < half; k++)
            {
                double n = Math.Clamp((samples[g][k] - _floor[g]) / span, 0, 1);
                samples[g][k] = (float)Math.Clamp(Math.Pow(n, 1.1) * sens * gate, 0, 1);
            }
        }

        // The body of each region: its average height. A whole edge swells with the energy of its region (so it reads as one continuous shape that
        // breathes), and the individual frequencies rise out of that body. It is made only from the measured bands, so it is zero when they are zero.
        var body = new float[3];
        for (int g = 0; g < 3; g++)
        {
            float sum = 0;
            foreach (float v in samples[g]) sum += v;
            body[g] = sum / half;
        }

        for (int side = 0; side < 4; side++)
        {
            int g = (int)EdgeStyles.GroupOf((EdgeSide)side);
            for (int c = 0; c < Cells; c++)
            {
                // from the middle of the edge (the lowest frequency of the group) out to both ends (the highest)
                double a = (c + 0.5) / Cells;
                double u = Math.Abs(2 * a - 1);
                double pos = u * (half - 1);
                int i = (int)pos, j = Math.Min(i + 1, half - 1);
                _tmp[c] = samples[g][i] + (samples[g][j] - samples[g][i]) * (float)(pos - i);
            }

            // two passes of a [1 2 1] smoothing along the edge: neighbouring frequencies blend into flowing shapes instead of single-cell needles
            for (int pass = 0; pass < 2; pass++)
            {
                for (int c = 0; c < Cells; c++)
                {
                    float l = _tmp[Math.Max(0, c - 1)], r = _tmp[Math.Min(Cells - 1, c + 1)];
                    _target[c] = 0.25f * l + 0.5f * _tmp[c] + 0.25f * r;
                }

                Array.Copy(_target, _tmp, Cells);
            }

            float floorBody = 0.45f * body[g];
            for (int c = 0; c < Cells; c++) _target[c] = Math.Max(_target[c], floorBody);

            float[] h = _height[side], p = _peak[side];
            for (int c = 0; c < Cells; c++)
            {
                float before = h[c];
                double t = _target[c];
                double v = before + (t - before) * (t > before ? kAttack : kRelease);
                if (v < 0.003 && t < 0.003) v = 0;
                h[c] = (float)Math.Clamp(v, 0, 1);
                p[c] = Math.Max(h[c], (float)(p[c] - dt * 0.45));
                if (p[c] < 0.003f) p[c] = 0;
                if (c % 3 == 0 && h[c] - before > 0.10 && h[c] > 0.35) Spawn((EdgeSide)side, (c + 0.5f) / Cells, h[c]);
            }
        }

        for (int g = 0; g < 3; g++) _groupLevel[g] = 0;
        for (int side = 0; side < 4; side++)
        {
            int g = (int)EdgeStyles.GroupOf((EdgeSide)side);
            foreach (float v in _height[side]) if (v > _groupLevel[g]) _groupLevel[g] = v;
        }

        UpdateWave(m, dt);
        MoveParticles(dt);
        bool motion = Energy > 0 || _particleCount > 0;
        for (int side = 0; side < 4 && !motion; side++)
            foreach (float v in _peak[side]) if (v > 0) { motion = true; break; }
        if (!motion) foreach (float v in Wave) if (v != 0) { motion = true; break; }
        HasMotion = motion;
    }

    private void Spawn(EdgeSide side, float a, float h)
    {
        if (_particleCount >= MaxParticles) return;
        _spawned++;
        _particles[_particleCount++] = new EdgeParticle
        {
            Side = side, A = a, Dist = 0.02f, Speed = 0.55f + 1.3f * h, Life = 1,
            Drift = (float)(((_spawned * 0.6180339887) % 1.0 - 0.5) * 0.05), // a fixed sequence, not chance
            Size = 1.4f + 2.6f * h, Hue = a,
        };
    }

    private void MoveParticles(double dt)
    {
        int keep = 0;
        for (int i = 0; i < _particleCount; i++)
        {
            EdgeParticle q = _particles[i];
            q.Dist += q.Speed * (float)dt;
            q.A += q.Drift * (float)dt;
            q.Life -= (float)(dt / 1.1);
            if (q.Life > 0 && q.Dist < 1.0f) _particles[keep++] = q;
        }

        _particleCount = keep;
    }

    private void UpdateWave(BandMapper m, double dt)
    {
        float[] w = m.Waveform;
        double max = 0;
        foreach (float x in w) max = Math.Max(max, Math.Abs(x));
        _wavePeak = Math.Max(max, _wavePeak - dt * 0.3);
        double gate = Math.Clamp((m.Level - 0.02) / 0.08, 0, 1);
        double scale = gate / Math.Max(_wavePeak, 0.05);
        for (int i = 0; i < WavePoints; i++)
        {
            double pos = i / (double)(WavePoints - 1) * (w.Length - 1);
            int a = (int)pos, b = Math.Min(a + 1, w.Length - 1);
            double v = (w[a] + (w[b] - w[a]) * (pos - a)) * scale;
            Wave[i] = Math.Abs(v) < 0.002 ? 0 : (float)Math.Clamp(v, -1, 1);
        }
    }
}
