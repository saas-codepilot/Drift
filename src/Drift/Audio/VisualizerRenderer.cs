using System.Windows;
using System.Windows.Media;
using Drift.Dynamic;

namespace Drift.Audio;

/// <summary>Colours for a picture: the Drift gradient, a rainbow, one chosen colour, or the song artwork's own two colours.</summary>
internal sealed class VisualizerPalette
{
    private readonly Func<double, Color> _at;

    private VisualizerPalette(Func<double, Color> at) => _at = at;

    public Color At(double t) => _at(Math.Clamp(t, 0, 1));

    public static VisualizerPalette Create(VisualizerSettings s, Color? artworkStart = null, Color? artworkEnd = null)
    {
        // The artwork's colours only stand in for the default "Drift colours" mode: a colour mode the user picked (rainbow, one colour) must show as chosen.
        if (s.ArtworkColors && s.ColorMode == "drift" && artworkStart is { } a && artworkEnd is { } b)
        {
            Color from = Lift(a), to = Lift(b);
            return new VisualizerPalette(t => Lerp(from, to, t));
        }

        switch (s.ColorMode)
        {
            case "spectrum":
                return new VisualizerPalette(t => FromHsv(t * 300, 0.72, 1));
            case "single":
                ColorMath.TryParse(s.SingleColor, out Color one);
                if (one == default) one = Color.FromRgb(0x4F, 0x7C, 0xFF);
                return new VisualizerPalette(t => Lerp(one, Colors.White, t * 0.4));
            case "custom":
                Color k1 = ParseOr(s.CustomColor1, "#FF4F8B"), k2 = ParseOr(s.CustomColor2, "#FFD166"), k3 = ParseOr(s.CustomColor3, "#4FD1FF");
                return new VisualizerPalette(t => t < 0.5 ? Lerp(k1, k2, t * 2) : Lerp(k2, k3, (t - 0.5) * 2));
            default:
                Color c0 = Color.FromRgb(0x4F, 0x7C, 0xFF), c1 = Color.FromRgb(0xA6, 0x6B, 0xFF), c2 = Color.FromRgb(0xFF, 0x6B, 0xB5);
                return new VisualizerPalette(t => t < 0.5 ? Lerp(c0, c1, t * 2) : Lerp(c1, c2, (t - 0.5) * 2));
        }
    }

    private static Color ParseOr(string text, string fallback)
    {
        if (ColorMath.TryParse(text, out Color c)) return c;
        ColorMath.TryParse(fallback, out c);
        return c;
    }

    /// <summary>Artwork colours can be very dark; a picture drawn in near-black would vanish on a dark background.</summary>
    private static Color Lift(Color c) => ColorMath.Luminance(c) < 0.12 ? Lerp(c, Colors.White, 0.45) : c;

    public static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255), (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255), (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255));

    private static Color FromHsv(double h, double s, double v)
    {
        h = (h % 360 + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}

/// <summary>
/// Draws the eight visualizer styles with a <see cref="DrawingContext"/>. It only reads the numbers of a <see cref="BandMapper"/>; the particles, the
/// tunnel's position and the other animations keep their state here, so each picture on screen has its own renderer.
/// </summary>
internal sealed class VisualizerRenderer
{
    private const int MaxParticles = 240;
    private readonly Random _rng = new(7);
    private readonly Dictionary<uint, SolidColorBrush> _brushes = new();
    private readonly Dictionary<(uint, int), Pen> _pens = new();
    private readonly float[] _pr = new float[MaxParticles], _pa = new float[MaxParticles], _pv = new float[MaxParticles], _pl = new float[MaxParticles], _ph = new float[MaxParticles];
    private int _particleCount;
    private double _tunnel, _spin;

    public void Draw(DrawingContext dc, Size size, BandMapper m, VisualizerSettings s, VisualizerPalette pal, double time, double dt, bool lowPower, string? styleOverride = null, double edgeCoverage = EdgeModeSettings.DefaultCoverage)
    {
        if (size.Width < 4 || size.Height < 4) return;
        dt = Math.Clamp(dt, 0, 0.1);
        double react = s.BeatReaction;
        switch (styleOverride ?? s.Style)
        {
            case "circular": Circular(dc, size, m, pal, time, react); break;
            case "waveform": Wave(dc, size, m, s, pal, react); break;
            case "particles": Particles(dc, size, m, s, pal, dt, lowPower); break;
            case "fluid": Fluid(dc, size, m, pal, time, react); break;
            case "aurora": Aurora(dc, size, m, pal, time); break;
            case "tunnel": Tunnel(dc, size, m, s, pal, dt, lowPower); break;
            case "edge": Edge(dc, size, m, pal, time, react, edgeCoverage); break;
            default: Bars(dc, size, m, pal, react, lowPower); break;
        }
    }

    // ---- helpers ----
    private SolidColorBrush Brush(Color c, double alpha)
    {
        byte a = (byte)Math.Clamp(alpha * 255, 0, 255);
        uint key = ((uint)a << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        if (_brushes.TryGetValue(key, out SolidColorBrush? b)) return b;
        if (_brushes.Count > 600) _brushes.Clear();
        b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        b.Freeze();
        _brushes[key] = b;
        return b;
    }

    private Pen Pen(Color c, double thickness, double alpha)
    {
        uint key = ((uint)(byte)Math.Clamp(alpha * 255, 0, 255) << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        int th = (int)Math.Round(thickness * 4);
        if (_pens.TryGetValue((key, th), out Pen? p)) return p;
        if (_pens.Count > 600) _pens.Clear();
        p = new Pen(Brush(c, alpha), th / 4.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        p.Freeze();
        _pens[(key, th)] = p;
        return p;
    }

    private static double BandAt(BandMapper m, double t)
    {
        double x = Math.Clamp(t, 0, 1) * (m.Count - 1);
        int i = (int)x;
        int j = Math.Min(i + 1, m.Count - 1);
        return m.Bands[i] + (m.Bands[j] - m.Bands[i]) * (x - i);
    }

    // ---- 1. Spectrum bars ----
    private void Bars(DrawingContext dc, Size sz, BandMapper m, VisualizerPalette pal, double react, bool low)
    {
        int n = m.Count;
        double gap = Math.Max(1, sz.Width / n * 0.22);
        double bw = Math.Max(1, (sz.Width - gap * (n - 1)) / n);
        double pulse = 1 + m.Beat * react * 0.12;
        for (int i = 0; i < n; i++)
        {
            double v = Math.Min(1, m.Bands[i] * pulse);
            double h = Math.Max(2, v * sz.Height * 0.94);
            double x = i * (bw + gap);
            Color c = pal.At(n == 1 ? 0 : i / (double)(n - 1));
            double r = Math.Min(bw / 2, 4);
            dc.DrawRoundedRectangle(Brush(c, 0.92), null, new Rect(x, sz.Height - h, bw, h), r, r);
            if (!low)
            {
                double peak = Math.Min(1, m.Peaks[i]) * sz.Height * 0.94;
                dc.DrawRectangle(Brush(c, 0.8), null, new Rect(x, Math.Max(0, sz.Height - peak - 4), bw, 2));
            }
        }
    }

    // ---- 2. Circular ----
    private void Circular(DrawingContext dc, Size sz, BandMapper m, VisualizerPalette pal, double time, double react)
    {
        double cx = sz.Width / 2, cy = sz.Height / 2, dim = Math.Min(sz.Width, sz.Height);
        double baseR = dim * 0.22 * (1 + m.Beat * react * 0.14);
        double maxLen = dim * 0.26;
        int n = m.Count, segs = n * 2;
        double thick = Math.Max(1.5, 2 * Math.PI * baseR / segs * 0.55);
        double rot = time * 0.15 - Math.PI / 2;
        for (int seg = 0; seg < segs; seg++)
        {
            int idx = seg < n ? seg : segs - 1 - seg;
            double a = rot + seg / (double)segs * 2 * Math.PI;
            double len = 2 + m.Bands[idx] * maxLen;
            double cos = Math.Cos(a), sin = Math.Sin(a);
            Color c = pal.At(seg / (double)segs);
            dc.DrawLine(Pen(c, thick, 0.95), new Point(cx + cos * baseR, cy + sin * baseR), new Point(cx + cos * (baseR + len), cy + sin * (baseR + len)));
        }

        dc.DrawEllipse(null, Pen(pal.At(0.5), 2, 0.5 + m.Beat * 0.4), new Point(cx, cy), baseR * 0.9, baseR * 0.9);
        dc.DrawEllipse(Brush(pal.At(0.2), 0.10 + m.Level * 0.25), null, new Point(cx, cy), baseR * 0.85, baseR * 0.85);
    }

    // ---- 3. Waveform ----
    private void Wave(DrawingContext dc, Size sz, BandMapper m, VisualizerSettings s, VisualizerPalette pal, double react)
    {
        double cy = sz.Height / 2;
        double amp = sz.Height * 0.46 * Math.Clamp(s.Sensitivity * 1.6, 0.2, 6) * (1 + m.Beat * react * 0.15);
        int n = m.Waveform.Length;
        var geo = new StreamGeometry();
        using (StreamGeometryContext g = geo.Open())
        {
            for (int i = 0; i < n; i++)
            {
                double y = cy - Math.Clamp(m.Waveform[i], -1, 1) * amp;
                var p = new Point(i / (double)(n - 1) * sz.Width, Math.Clamp(y, 1, sz.Height - 1));
                if (i == 0) g.BeginFigure(p, false, false);
                else g.LineTo(p, true, true);
            }
        }

        geo.Freeze();
        var gradient = new LinearGradientBrush(pal.At(0), pal.At(1), 0);
        gradient.Freeze();
        dc.DrawLine(Pen(pal.At(0.5), 1, 0.18), new Point(0, cy), new Point(sz.Width, cy));
        dc.DrawGeometry(null, new Pen(gradient, 7 + m.Beat * react * 4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, Brush = Opacity(gradient, 0.2) }, geo);
        dc.DrawGeometry(null, new Pen(gradient, 2.4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
    }

    private static Brush Opacity(LinearGradientBrush b, double o)
    {
        LinearGradientBrush c = b.Clone();
        c.Opacity = o;
        c.Freeze();
        return c;
    }

    // ---- 4. Particle universe ----
    private void Particles(DrawingContext dc, Size sz, BandMapper m, VisualizerSettings s, VisualizerPalette pal, double dt, bool low)
    {
        int max = low ? 80 : MaxParticles;
        double speed = s.Speed;
        double maxR = Math.Min(sz.Width, sz.Height) * 0.5;
        double cx = sz.Width / 2, cy = sz.Height / 2;
        _spin += dt * 0.12 * speed;

        int spawn = (int)(m.Level * 70 * dt * 60 / 6) + 1;
        if (m.Beat > 0.9) spawn += low ? 10 : 26;
        for (int k = 0; k < spawn && _particleCount < max; k++)
        {
            int i = _particleCount++;
            _pr[i] = 0;
            _pa[i] = (float)(_rng.NextDouble() * Math.PI * 2);
            _pv[i] = (float)(0.12 + _rng.NextDouble() * 0.35);
            _pl[i] = 0;
            _ph[i] = (float)_rng.NextDouble();
        }

        double push = (0.5 + m.Level * 1.8 + m.Beat * s.BeatReaction) * speed;
        dc.DrawEllipse(Brush(pal.At(0.3), 0.08 + m.Level * 0.3), null, new Point(cx, cy), maxR * 0.12 * (1 + m.Beat * s.BeatReaction * 0.4), maxR * 0.12 * (1 + m.Beat * s.BeatReaction * 0.4));
        for (int i = 0; i < _particleCount; i++)
        {
            _pr[i] += (float)(_pv[i] * push * dt);
            _pl[i] += (float)(dt * 0.35 * speed);
            _pa[i] += (float)(dt * 0.1 * speed);
            if (_pr[i] > 1.05f || _pl[i] > 1f)
            {
                _particleCount--;
                _pr[i] = _pr[_particleCount];
                _pa[i] = _pa[_particleCount];
                _pv[i] = _pv[_particleCount];
                _pl[i] = _pl[_particleCount];
                _ph[i] = _ph[_particleCount];
                i--;
                continue;
            }

            double a = _pa[i] + _spin;
            double r = _pr[i] * maxR;
            double size = 1 + _pr[i] * (2.5 + m.Level * 3);
            double alpha = Math.Clamp((1 - _pl[i]) * Math.Min(1, _pr[i] * 6), 0, 1) * 0.95;
            dc.DrawEllipse(Brush(pal.At(_ph[i]), alpha), null, new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r), size, size);
        }
    }

    // ---- 5. Fluid ----
    private void Fluid(DrawingContext dc, Size sz, BandMapper m, VisualizerPalette pal, double time, double react)
    {
        const int blobs = 7;
        double dim = Math.Min(sz.Width, sz.Height);
        for (int pass = 0; pass < 2; pass++)
        {
            for (int k = 0; k < blobs; k++)
            {
                double a = time * (0.2 + 0.07 * k) + k * 1.1;
                double x = sz.Width / 2 + Math.Cos(a * 1.3 + k) * sz.Width * 0.3;
                double y = sz.Height / 2 + Math.Sin(a + k * 0.7) * sz.Height * 0.28;
                double v = BandAt(m, k / (double)(blobs - 1));
                double r = dim * (0.18 + 0.24 * v + 0.07 * m.Beat * react) * (pass == 0 ? 1.5 : 0.9);
                Color c = pal.At(k / (double)(blobs - 1));
                var brush = new RadialGradientBrush(Color.FromArgb((byte)(pass == 0 ? 90 : 170), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
                brush.Freeze();
                dc.DrawEllipse(brush, null, new Point(x, y), r, r);
            }
        }
    }

    // ---- 6. Aurora ----
    private void Aurora(DrawingContext dc, Size sz, BandMapper m, VisualizerPalette pal, double time)
    {
        const int layers = 4;
        int points = Math.Max(16, (int)(sz.Width / 14));
        for (int layer = 0; layer < layers; layer++)
        {
            double baseY = sz.Height * (0.42 + 0.09 * layer);
            double k = 1 + layer * 0.3;
            var geo = new StreamGeometry();
            using (StreamGeometryContext g = geo.Open())
            {
                for (int i = 0; i <= points; i++)
                {
                    double t = i / (double)points, x = t * sz.Width;
                    double y = baseY - Math.Sin(x * 0.008 * k + time * 0.5 * k) * sz.Height * 0.07 - BandAt(m, t) * sz.Height * 0.38 * (1 - layer * 0.15) - m.Beat * sz.Height * 0.02;
                    var p = new Point(x, Math.Clamp(y, 0, sz.Height));
                    if (i == 0) g.BeginFigure(p, true, true);
                    else g.LineTo(p, true, false);
                }

                g.LineTo(new Point(sz.Width, sz.Height), true, false);
                g.LineTo(new Point(0, sz.Height), true, false);
            }

            geo.Freeze();
            Color c = pal.At(layer / (double)(layers - 1));
            var brush = new LinearGradientBrush(Color.FromArgb(150, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
            brush.Freeze();
            dc.DrawGeometry(brush, null, geo);
        }
    }

    // ---- 7. 3D tunnel ----
    private void Tunnel(DrawingContext dc, Size sz, BandMapper m, VisualizerSettings s, VisualizerPalette pal, double dt, bool low)
    {
        int rings = low ? 12 : 22, sides = low ? 20 : 30;
        _tunnel += dt * 0.28 * s.Speed * (1 + m.Level * 1.5 + m.Beat * s.BeatReaction * 1.8);
        double frac = _tunnel - Math.Floor(_tunnel);
        double dim = Math.Max(sz.Width, sz.Height);
        double cx = sz.Width / 2 + Math.Sin(_tunnel * 2) * sz.Width * 0.03, cy = sz.Height / 2 + Math.Cos(_tunnel * 1.7) * sz.Height * 0.03;
        for (int r = 0; r < rings; r++)
        {
            double t = (r + frac) / rings; // 0 = far away, 1 = close
            double radius = dim * 0.7 * t * t * 1.2 + 2;
            double thickness = 0.8 + 3.2 * t;
            double alpha = Math.Clamp(t * 1.2, 0, 1) * 0.95;
            var geo = new StreamGeometry();
            using (StreamGeometryContext g = geo.Open())
            {
                for (int i = 0; i < sides; i++)
                {
                    double a = i / (double)sides * Math.PI * 2 + t * 0.6 + _tunnel * 0.3;
                    double wobble = 1 + 0.3 * BandAt(m, i / (double)sides) * t;
                    var p = new Point(cx + Math.Cos(a) * radius * wobble, cy + Math.Sin(a) * radius * wobble * (sz.Height / Math.Max(1, sz.Width) * 0.6 + 0.4));
                    if (i == 0) g.BeginFigure(p, false, true);
                    else g.LineTo(p, true, true);
                }
            }

            geo.Freeze();
            dc.DrawGeometry(null, Pen(pal.At(1 - t), thickness, alpha), geo);
        }
    }

    // ---- 8. Edge glow ----
    private void Edge(DrawingContext dc, Size sz, BandMapper m, VisualizerPalette pal, double time, double react, double coverage)
    {
        // No sound, no glow: the picture is drawn only as far as the audio numbers say there is something playing.
        double presence = Math.Clamp(m.Level * 6 + m.Bass * 2, 0, 1);
        if (presence < 0.02) return;
        // The glow never reaches further than the chosen share of the screen's shorter side, however loud the sound is.
        double dim = Math.Min(sz.Width, sz.Height);
        double reach = dim * Math.Clamp(double.IsFinite(coverage) ? coverage : EdgeModeSettings.DefaultCoverage, EdgeModeSettings.MinCoverage, EdgeModeSettings.MaxCoverage);
        double depth = reach * Math.Clamp(0.45 + m.Level * 1.5 + m.Beat * react * 0.2, 0.45, 1);
        int points = Math.Max(16, Math.Min(m.Count * 2, 96));
        for (int edge = 0; edge < 4; edge++)
        {
            bool horizontal = edge % 2 == 0;
            double length = horizontal ? sz.Width : sz.Height;
            var geo = new StreamGeometry();
            using (StreamGeometryContext g = geo.Open())
            {
                for (int i = 0; i <= points; i++)
                {
                    double t = i / (double)points;
                    double d = depth * (0.25 + 0.75 * Math.Clamp(BandAt(m, edge >= 2 ? 1 - t : t) * 1.4, 0, 1));
                    d = Math.Min(d, reach);
                    Point p = edge switch
                    {
                        0 => new Point(t * length, d), // top
                        1 => new Point(sz.Width - d, t * length), // right
                        2 => new Point(t * length, sz.Height - d), // bottom
                        _ => new Point(d, t * length), // left
                    };
                    if (i == 0)
                    {
                        Point start = edge switch { 0 => new Point(0, 0), 1 => new Point(sz.Width, 0), 2 => new Point(0, sz.Height), _ => new Point(0, 0) };
                        g.BeginFigure(start, true, true);
                    }

                    g.LineTo(p, true, false);
                }

                Point end = edge switch { 0 => new Point(sz.Width, 0), 1 => new Point(sz.Width, sz.Height), 2 => new Point(sz.Width, sz.Height), _ => new Point(0, sz.Height) };
                g.LineTo(end, true, false);
            }

            geo.Freeze();
            Color c = pal.At((edge * 0.27 + time * 0.03) % 1.0);
            Point from = edge switch { 0 => new Point(0, 0), 1 => new Point(sz.Width, 0), 2 => new Point(0, sz.Height), _ => new Point(0, 0) };
            Point to = edge switch { 0 => new Point(0, reach), 1 => new Point(sz.Width - reach, 0), 2 => new Point(0, sz.Height - reach), _ => new Point(reach, 0) };
            var brush = new LinearGradientBrush(Color.FromArgb((byte)(210 * presence), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 0) { MappingMode = BrushMappingMode.Absolute, StartPoint = from, EndPoint = to };
            brush.Freeze();
            dc.DrawGeometry(brush, null, geo);
        }
    }
}
