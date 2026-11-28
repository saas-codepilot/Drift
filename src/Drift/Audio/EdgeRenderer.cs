using System.Windows;
using System.Windows.Media;

namespace Drift.Audio;

/// <summary>
/// Draws the edge visualizer from an <see cref="EdgeEngine"/>. Everything is soft: each column fades to nothing at its tip, so there is no hard outline, no
/// black fill and no rectangle, only coloured light that is fully transparent where the sound is quiet. The window is click-through and transparent; this
/// code never paints the middle of the screen. All sizes are in device-independent pixels of the monitor the window is on, so the picture follows the
/// resolution, aspect ratio and DPI of each screen.
/// </summary>
internal sealed class EdgeRenderer
{
    private readonly Dictionary<(uint, int, int, int), LinearGradientBrush> _fades = new();
    private readonly Dictionary<uint, SolidColorBrush> _solids = new();
    private readonly Dictionary<(uint, int), Pen> _pens = new();

    /// <summary>How many columns an edge of this length is drawn with (about one per 6 pixels, fewer in power-saver mode).</summary>
    internal static int Columns(double length, bool lowPower)
    {
        double each = lowPower ? 12 : 6;
        return (int)Math.Clamp(Math.Round(length / each), 24, 360);
    }

    public void Draw(DrawingContext dc, Size sz, EdgeEngine e, VisualizerPalette pal, EdgeStyle style, double reach, double react, bool lowPower)
    {
        if (!e.HasMotion || reach < 1 || sz.Width < 8 || sz.Height < 8) return;
        double beat = Math.Clamp(e.Beat * react, 0, 1);
        double swell = 0.88 + 0.12 * beat; // the glow breathes with the beat but never goes past the chosen reach
        for (int side = 0; side < 4; side++)
        {
            var edge = (EdgeSide)side;
            switch (style)
            {
                case EdgeStyle.Bars: DrawBars(dc, sz, e, pal, edge, reach, swell); break;
                case EdgeStyle.Wave: DrawWave(dc, sz, e, pal, edge, reach, swell); break;
                case EdgeStyle.Aurora: DrawAurora(dc, sz, e, pal, edge, reach, swell, lowPower); break;
                case EdgeStyle.Fluid: DrawFluid(dc, sz, e, pal, edge, reach, swell); break;
                case EdgeStyle.Particles: DrawColumns(dc, sz, e, pal, edge, reach, swell, lowPower, 0.6); break;
                default: DrawColumns(dc, sz, e, pal, edge, reach, swell, lowPower, 1.0); break;
            }
        }

        if (style == EdgeStyle.Particles) DrawParticles(dc, sz, e, pal, reach);
    }

    // ---------------- geometry ----------------

    internal static double Length(Size sz, EdgeSide s) => s is EdgeSide.Top or EdgeSide.Bottom ? sz.Width : sz.Height;

    /// <summary>The point a fraction of the way along an edge and a distance in from it.</summary>
    internal static Point At(Size sz, EdgeSide s, double a, double d) => s switch
    {
        EdgeSide.Top => new Point(a * sz.Width, d),
        EdgeSide.Right => new Point(sz.Width - d, a * sz.Height),
        EdgeSide.Bottom => new Point(a * sz.Width, sz.Height - d),
        _ => new Point(d, a * sz.Height),
    };

    /// <summary>A strip of an edge from one fraction to another, d deep. Always inside the picture.</summary>
    internal static Rect Strip(Size sz, EdgeSide s, double a0, double a1, double d)
    {
        a0 = Math.Clamp(a0, 0, 1);
        a1 = Math.Clamp(a1, a0, 1);
        d = Math.Clamp(d, 0, Math.Min(sz.Width, sz.Height));
        return s switch
        {
            EdgeSide.Top => new Rect(a0 * sz.Width, 0, (a1 - a0) * sz.Width, d),
            EdgeSide.Bottom => new Rect(a0 * sz.Width, sz.Height - d, (a1 - a0) * sz.Width, d),
            EdgeSide.Left => new Rect(0, a0 * sz.Height, d, (a1 - a0) * sz.Height),
            _ => new Rect(sz.Width - d, a0 * sz.Height, d, (a1 - a0) * sz.Height),
        };
    }

    private static double Sample(float[] a, double t)
    {
        double x = Math.Clamp(t, 0, 1) * (a.Length - 1);
        int i = (int)x, j = Math.Min(i + 1, a.Length - 1);
        return a[i] + (a[j] - a[i]) * (x - i);
    }

    private static double Tri(double x)
    {
        x -= Math.Floor(x);
        return 1 - Math.Abs(2 * x - 1);
    }

    /// <summary>The colour at a place on an edge. Position 0 is the middle of the edge, so both halves match; the colours drift slowly while the sound plays.</summary>
    private static Color Hue(VisualizerPalette pal, EdgeEngine e, EdgeSide side, double a)
    {
        double u = Math.Abs(2 * a - 1);
        return pal.At(Tri(u * 0.85 + e.Time * 0.02 + (int)side * 0.13));
    }

    // ---------------- brushes ----------------

    private SolidColorBrush Solid(Color c, double alpha)
    {
        byte al = (byte)Math.Clamp(alpha * 255, 0, 255);
        uint key = ((uint)al << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        if (_solids.TryGetValue(key, out SolidColorBrush? b)) return b;
        if (_solids.Count > 500) _solids.Clear();
        b = new SolidColorBrush(Color.FromArgb(al, c.R, c.G, c.B));
        b.Freeze();
        _solids[key] = b;
        return b;
    }

    private Pen Stroke(Color c, double alpha, double width)
    {
        byte al = (byte)Math.Clamp(alpha * 255, 0, 255);
        uint key = ((uint)al << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        int w = (int)Math.Round(width * 4);
        if (_pens.TryGetValue((key, w), out Pen? p)) return p;
        if (_pens.Count > 500) _pens.Clear();
        p = new Pen(Solid(c, alpha), w / 4.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        p.Freeze();
        _pens[(key, w)] = p;
        return p;
    }

    /// <summary>
    /// A fade from the screen edge inwards, mapped to the strip it fills, so every column fades to nothing at its own tip. The colour never changes (only
    /// the opacity does), so no grey or black appears where it fades out. Shape 0: soft glow. 1: bar (stays solid longer). 2: curtain (clear at the edge).
    /// </summary>
    private LinearGradientBrush Fade(EdgeSide side, Color c, double alpha, int shape)
    {
        int aq = (int)Math.Clamp(Math.Round(alpha * 24), 0, 24);
        uint rgb = ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        var key = (rgb, (int)side, aq, shape);
        if (_fades.TryGetValue(key, out LinearGradientBrush? b)) return b;
        if (_fades.Count > 900) _fades.Clear();
        double a = aq / 24.0 * 255;
        (Point from, Point to) = side switch
        {
            EdgeSide.Top => (new Point(0, 0), new Point(0, 1)),
            EdgeSide.Bottom => (new Point(0, 1), new Point(0, 0)),
            EdgeSide.Left => (new Point(0, 0), new Point(1, 0)),
            _ => (new Point(1, 0), new Point(0, 0)),
        };
        b = new LinearGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox, StartPoint = from, EndPoint = to };
        Color At(double f) => Color.FromArgb((byte)Math.Clamp(a * f, 0, 255), c.R, c.G, c.B);
        switch (shape)
        {
            case 1:
                b.GradientStops.Add(new GradientStop(At(1.0), 0));
                b.GradientStops.Add(new GradientStop(At(0.78), 0.55));
                b.GradientStops.Add(new GradientStop(At(0.40), 1));
                break;
            case 2:
                b.GradientStops.Add(new GradientStop(At(0.25), 0));
                b.GradientStops.Add(new GradientStop(At(1.0), 0.22));
                b.GradientStops.Add(new GradientStop(At(0.35), 0.6));
                b.GradientStops.Add(new GradientStop(At(0), 1));
                break;
            default:
                b.GradientStops.Add(new GradientStop(At(1.0), 0));
                b.GradientStops.Add(new GradientStop(At(0.45), 0.32));
                b.GradientStops.Add(new GradientStop(At(0.12), 0.7));
                b.GradientStops.Add(new GradientStop(At(0), 1));
                break;
        }

        b.Freeze();
        _fades[key] = b;
        return b;
    }

    // ---------------- styles ----------------

    /// <summary>Flowing light: a soft outer glow with a brighter core, a column per few pixels. Brightness follows each column's own height.</summary>
    private void DrawColumns(DrawingContext dc, Size sz, EdgeEngine e, VisualizerPalette pal, EdgeSide side, double reach, double swell, bool lowPower, double strength)
    {
        float[] h = e.Heights(side);
        double len = Length(sz, side);
        int cols = Columns(len, lowPower);
        double over = 0.8 / len;
        for (int i = 0; i < cols; i++)
        {
            double a0 = i / (double)cols, a1 = (i + 1) / (double)cols, ac = (a0 + a1) / 2;
            double v = Sample(h, ac) * swell;
            if (v < 0.01) continue;
            Color c = Hue(pal, e, side, ac);
            double outer = Math.Min(v, 1) * reach;
            dc.DrawRectangle(Fade(side, c, (0.30 + 0.55 * v) * strength, 0), null, Strip(sz, side, a0, a1 + over, outer));
            Color core = VisualizerPalette.Lerp(c, Colors.White, 0.30);
            dc.DrawRectangle(Fade(side, core, (0.40 + 0.55 * v) * strength, 0), null, Strip(sz, side, a0, a1 + over, outer * 0.42));
        }
    }

    /// <summary>Separate bars with a gap, rounded, each with a small peak marker that falls slowly.</summary>
    private void DrawBars(DrawingContext dc, Size sz, EdgeEngine e, VisualizerPalette pal, EdgeSide side, double reach, double swell)
    {
        float[] h = e.Heights(side), pk = e.Peaks(side);
        double len = Length(sz, side);
        int bars = (int)Math.Clamp(Math.Round(len / 18), 12, 120);
        double gap = Math.Min(4.0, len / bars * 0.25) / len;
        // the side edges stop short of the corners, where the top and bottom bars already are, so the corners are not a pile of overlapping bars
        double cut = side is EdgeSide.Left or EdgeSide.Right ? Math.Min(0.25, reach / len) : 0;
        for (int i = 0; i < bars; i++)
        {
            double a0 = i / (double)bars, a1 = (i + 1) / (double)bars, ac = (a0 + a1) / 2;
            if (ac < cut || ac > 1 - cut) continue;
            double v = Sample(h, ac) * swell;
            Color c = Hue(pal, e, side, ac);
            if (v >= 0.012)
            {
                Rect r = Strip(sz, side, a0 + gap / 2, a1 - gap / 2, Math.Min(v, 1) * reach);
                if (r.Width > 0 && r.Height > 0) dc.DrawRoundedRectangle(Fade(side, c, 0.55 + 0.4 * v, 1), null, r, Math.Min(3, Math.Min(r.Width, r.Height) / 2), Math.Min(3, Math.Min(r.Width, r.Height) / 2));
            }

            double p = Sample(pk, ac) * swell;
            if (p > v + 0.04)
            {
                Rect cap = Strip(sz, side, a0 + gap / 2, a1 - gap / 2, Math.Min(p, 1) * reach);
                Rect line = side switch
                {
                    EdgeSide.Top => new Rect(cap.X, cap.Bottom - 2.5, cap.Width, 2.5),
                    EdgeSide.Bottom => new Rect(cap.X, cap.Y, cap.Width, 2.5),
                    EdgeSide.Left => new Rect(cap.Right - 2.5, cap.Y, 2.5, cap.Height),
                    _ => new Rect(cap.X, cap.Y, 2.5, cap.Height),
                };
                dc.DrawRectangle(Solid(VisualizerPalette.Lerp(c, Colors.White, 0.5), 0.85), null, line);
            }
        }
    }

    /// <summary>A glowing line that follows the spectrum's outline and carries the real waveform on top of it.</summary>
    private void DrawWave(DrawingContext dc, Size sz, EdgeEngine e, VisualizerPalette pal, EdgeSide side, double reach, double swell)
    {
        float[] h = e.Heights(side);
        double len = Length(sz, side);
        int pts = (int)Math.Clamp(Math.Round(len / 10), 24, 200);
        var points = new Point[pts + 1];
        double maxD = 0;
        int shift = (int)side * 23;
        for (int i = 0; i <= pts; i++)
        {
            double a = i / (double)pts;
            double env = Sample(h, a) * swell;
            double wave = e.Wave[(int)(a * (EdgeEngine.WavePoints - 1) + shift) % EdgeEngine.WavePoints];
            double d = reach * Math.Clamp(env * 0.78 + wave * (0.10 + 0.14 * env) * (env > 0.02 ? 1 : 0), 0, 1);
            maxD = Math.Max(maxD, d);
            points[i] = At(sz, side, a, d);
        }

        if (maxD < 1.2) return;
        var line = new StreamGeometry();
        using (StreamGeometryContext g = line.Open())
        {
            g.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Length - 1; i++) g.QuadraticBezierTo(points[i], new Point((points[i].X + points[i + 1].X) / 2, (points[i].Y + points[i + 1].Y) / 2), true, true);
            g.LineTo(points[^1], true, true);
        }

        line.Freeze();
        var fill = new StreamGeometry();
        using (StreamGeometryContext g = fill.Open())
        {
            g.BeginFigure(At(sz, side, 0, 0), true, true);
            foreach (Point p in points) g.LineTo(p, true, false);
            g.LineTo(At(sz, side, 1, 0), true, false);
        }

        fill.Freeze();
        Color mid = Hue(pal, e, side, 0.5), end = Hue(pal, e, side, 0.05);
        dc.DrawGeometry(Fade(side, mid, 0.22, 0), null, fill);
        LinearGradientBrush along = AlongBrush(sz, side, mid, end);
        dc.DrawGeometry(null, new Pen(along, 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }.FrozenWithOpacity(0.20), line);
        dc.DrawGeometry(null, new Pen(along, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }.FrozenWithOpacity(0.95), line);
    }

    private static LinearGradientBrush AlongBrush(Size sz, EdgeSide side, Color mid, Color end)
    {
        bool horizontal = side is EdgeSide.Top or EdgeSide.Bottom;
        var b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = horizontal ? new Point(sz.Width, 0) : new Point(0, sz.Height) };
        b.GradientStops.Add(new GradientStop(end, 0));
        b.GradientStops.Add(new GradientStop(mid, 0.5));
        b.GradientStops.Add(new GradientStop(end, 1));
        b.Freeze();
        return b;
    }

    /// <summary>Soft curtains of light that sway slowly. The sway only scales what the sound has already raised, so nothing moves in silence.</summary>
    private void DrawAurora(DrawingContext dc, Size sz, EdgeEngine e, VisualizerPalette pal, EdgeSide side, double reach, double swell, bool lowPower)
    {
        float[] h = e.Heights(side);
        double len = Length(sz, side);
        int cols = Columns(len, lowPower);
        double over = 5.0 / len;
        for (int layer = 0; layer < 2; layer++)
        {
            for (int i = 0; i < cols; i++)
            {
                double a0 = i / (double)cols, a1 = (i + 1) / (double)cols, ac = (a0 + a1) / 2;
                double v = Sample(h, ac) * swell;
                if (v < 0.015) continue;
                double sway = 0.5 + 0.5 * Math.Sin(ac * (11 + layer * 5) * Math.PI + e.Time * (1.1 + layer * 0.7) + (int)side * 1.7);
                double d = Math.Min(1, v * (0.62 + 0.38 * sway)) * reach * (layer == 0 ? 1.0 : 0.72);
                Color c = VisualizerPalette.Lerp(Hue(pal, e, side, ac), Colors.White, layer == 0 ? 0.0 : 0.22);
                dc.DrawRectangle(Fade(side, c, (layer == 0 ? 0.50 : 0.42) * (0.5 + 0.5 * v), 2), null, Strip(sz, side, a0 - over, a1 + over, d));
            }
        }
    }

    /// <summary>A liquid silhouette: three nested smooth shapes that follow the bands, each fading out at its top.</summary>
    private void DrawFluid(DrawingContext dc, Size sz, EdgeEngine e, VisualizerPalette pal, EdgeSide side, double reach, double swell)
    {
        float[] h = e.Heights(side);
        int n = 48;
        double[] d = new double[n + 1];
        double max = 0;
        for (int i = 0; i <= n; i++)
        {
            d[i] = Math.Min(1, Sample(h, i / (double)n) * swell) * reach;
            max = Math.Max(max, d[i]);
        }

        if (max < 1.2) return;
        double[] scale = { 1.0, 0.66, 0.38 };
        double[] alpha = { 0.40, 0.50, 0.60 };
        for (int layer = 0; layer < 3; layer++)
        {
            var pts = new Point[n + 1];
            for (int i = 0; i <= n; i++) pts[i] = At(sz, side, i / (double)n, d[i] * scale[layer]);
            var geo = new StreamGeometry();
            using (StreamGeometryContext g = geo.Open())
            {
                g.BeginFigure(At(sz, side, 0, 0), true, true);
                g.LineTo(pts[0], true, false);
                for (int i = 1; i < n; i++) g.QuadraticBezierTo(pts[i], new Point((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2), true, false);
                g.LineTo(pts[n], true, false);
                g.LineTo(At(sz, side, 1, 0), true, false);
            }

            geo.Freeze();
            Color c = pal.At(Tri(e.Time * 0.05 + (int)side * 0.2 + layer * 0.16));
            dc.DrawGeometry(Fade(side, layer == 2 ? VisualizerPalette.Lerp(c, Colors.White, 0.3) : c, alpha[layer], 0), null, geo);
        }
    }

    /// <summary>Sparks thrown inwards from the places where the sound just rose. Each one starts where the audio data jumped; none is invented.</summary>
    private void DrawParticles(DrawingContext dc, Size sz, EdgeEngine e, VisualizerPalette pal, double reach)
    {
        foreach (EdgeParticle q in e.Particles)
        {
            double life = Math.Clamp(q.Life, 0, 1);
            Color c = VisualizerPalette.Lerp(Hue(pal, e, q.Side, Math.Clamp(q.A, 0, 1)), Colors.White, 0.35);
            Point head = At(sz, q.Side, Math.Clamp(q.A, 0, 1), Math.Min(q.Dist, 1) * reach);
            Point tail = At(sz, q.Side, Math.Clamp(q.A, 0, 1), Math.Max(0, Math.Min(q.Dist, 1) - 0.12) * reach);
            dc.DrawLine(Stroke(c, 0.45 * life, q.Size * 0.8), tail, head);
            dc.DrawEllipse(Solid(c, 0.95 * life), null, head, q.Size * (0.6 + 0.4 * life), q.Size * (0.6 + 0.4 * life));
        }
    }
}

internal static class PenExtensions
{
    /// <summary>The pen with its brush made partly transparent, frozen so it can be drawn quickly.</summary>
    public static Pen FrozenWithOpacity(this Pen pen, double opacity)
    {
        Brush b = pen.Brush.CloneCurrentValue();
        b.Opacity = opacity;
        b.Freeze();
        pen.Brush = b;
        pen.Freeze();
        return pen;
    }
}
