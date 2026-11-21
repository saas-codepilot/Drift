using System.Windows.Media;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>The gradient made from one picture: two tones that belong together, plus the colours it was made from.</summary>
internal sealed record ArtworkTheme(Color Start, Color End, double Angle, Color Dominant, Color Accent, bool Neutral);

/// <summary>
/// Makes a gradient from artwork. The picture is shrunk to a small grid, its pixels are grouped into six colour clusters with k-means (deterministic:
/// k-means++ starting points from a fixed seed, so the same picture always gives the same theme), and each cluster is scored by how many pixels it
/// holds and how vibrant it is (very dark, very light and grey clusters count for little). The best one is the dominant colour; the accent is the best
/// cluster whose hue differs enough, or, when the picture has only one hue, the dominant colour turned around the colour wheel. Both are then pulled
/// into a band of lightness and saturation that is neither muddy nor glaring, with the accent a little deeper so the gradient has depth. A grey picture
/// gives a calm neutral gradient.
/// </summary>
internal static class ArtworkPalette
{
    public const int Clusters = 6;
    public const int GridSize = 48;

    /// <summary>Extracts a theme from straight (non-premultiplied) BGRA pixels. Returns null when there is nothing usable (empty or fully transparent).</summary>
    public static ArtworkTheme? Extract(byte[] bgra, int width, int height)
    {
        if (bgra.Length < width * height * 4 || width <= 0 || height <= 0) return null;
        var px = new List<(double R, double G, double B)>(width * height);
        for (int i = 0; i < width * height; i++)
        {
            int o = i * 4;
            if (bgra[o + 3] < 128) continue;
            px.Add((bgra[o + 2], bgra[o + 1], bgra[o]));
        }

        if (px.Count < 8) return null;

        int k = Math.Min(Clusters, px.Count);
        var centers = Seed(px, k);
        var counts = new int[k];
        var assign = new int[px.Count];
        for (int iter = 0; iter < 10; iter++)
        {
            var sum = new (double R, double G, double B)[k];
            Array.Clear(counts);
            for (int i = 0; i < px.Count; i++)
            {
                int best = 0;
                double bd = double.MaxValue;
                for (int c = 0; c < k; c++)
                {
                    double d = Dist(px[i], centers[c]);
                    if (d < bd) { bd = d; best = c; }
                }

                assign[i] = best;
                counts[best]++;
                sum[best] = (sum[best].R + px[i].R, sum[best].G + px[i].G, sum[best].B + px[i].B);
            }

            for (int c = 0; c < k; c++)
            {
                if (counts[c] > 0) centers[c] = (sum[c].R / counts[c], sum[c].G / counts[c], sum[c].B / counts[c]);
            }
        }

        var clusters = new List<Cluster>();
        for (int c = 0; c < k; c++)
        {
            if (counts[c] == 0) continue;
            (double h, double s, double l) = Hsl(centers[c]);
            double share = counts[c] / (double)px.Count;
            double vibrancy = s * (1 - Math.Abs(2 * l - 1));
            double weight = (l < 0.08 || l > 0.94) ? 0.25 : 1.0;
            clusters.Add(new Cluster(h, s, l, share, vibrancy, share * (0.25 + 2.5 * vibrancy) * weight));
        }

        Cluster dom = clusters.OrderByDescending(c => c.Score).First();
        bool neutral = clusters.Max(c => c.Vibrancy) < 0.07;
        if (neutral)
        {
            // A grey / black-and-white picture: a calm, slightly cool neutral that follows its overall lightness.
            Cluster big = clusters.OrderByDescending(c => c.Share).First();
            double l0 = Math.Clamp(big.L, 0.24, 0.4);
            Color a = FromHsl(215, 0.10, l0), b = FromHsl(225, 0.12, Math.Max(0.17, l0 - 0.07));
            return new ArtworkTheme(a, b, 135, a, b, true);
        }

        Cluster? accent = clusters.Where(c => c != dom && c.Share >= 0.03 && c.Vibrancy >= 0.10 && HueGap(c.H, dom.H) >= 40)
            .OrderByDescending(c => c.Score * (0.5 + HueGap(c.H, dom.H) / 180.0)).FirstOrDefault();
        // The accent is the picture's own second colour, so the Island looks like the artwork (a blue-and-orange cover gives blue to burnt orange, not a
        // made-up green). Two tones far apart on the colour wheel meet in a muddy grey in the middle of a plain gradient, so their saturation is lowered and
        // the end tone is deepened; a one-colour picture gets a neighbour 40 degrees along.
        double accentHue = accent?.H ?? (dom.H + 40 + 360) % 360;
        double farApart = accent is null ? 0 : HueGap(dom.H, accent.H);
        double accentSat = accent is null ? dom.S * 0.9 : accent.S * (farApart > 75 ? 0.8 : 1.0);
        double accentLight = accent?.L ?? dom.L;

        (double h1, double s1, double l1) = Deepen(dom.H, Math.Clamp(dom.S, 0.30, 0.78), Math.Clamp(dom.L, 0.26, 0.46));
        (double h2, double s2, double l2) = Deepen(accentHue, Math.Clamp(accentSat, 0.28, 0.72), Math.Clamp(accentLight * 0.8, 0.18, 0.34));
        Color start = FromHsl(h1, s1, l1);
        Color end = FromHsl(h2, s2, l2);
        Color domColor = FromHsl(dom.H, dom.S, dom.L);
        Color accColor = FromHsl(accentHue, accentSat, accentLight);
        return new ArtworkTheme(start, end, 135, domColor, accColor, false);
    }

    private sealed record Cluster(double H, double S, double L, double Share, double Vibrancy, double Score);

    private static (double R, double G, double B)[] Seed(List<(double R, double G, double B)> px, int k)
    {
        var rng = new Random(7);
        var centers = new (double R, double G, double B)[k];
        centers[0] = px[rng.Next(px.Count)];
        var d = new double[px.Count];
        for (int c = 1; c < k; c++)
        {
            double total = 0;
            for (int i = 0; i < px.Count; i++)
            {
                double m = double.MaxValue;
                for (int j = 0; j < c; j++) m = Math.Min(m, Dist(px[i], centers[j]));
                d[i] = m;
                total += m;
            }

            if (total <= 0) { centers[c] = centers[0]; continue; }
            double pick = rng.NextDouble() * total, run = 0;
            int chosen = px.Count - 1;
            for (int i = 0; i < px.Count; i++)
            {
                run += d[i];
                if (run >= pick) { chosen = i; break; }
            }

            centers[c] = px[chosen];
        }

        return centers;
    }

    private static double Dist((double R, double G, double B) a, (double R, double G, double B) b)
    {
        double r = a.R - b.R, g = a.G - b.G, bl = a.B - b.B;
        return r * r + g * g + bl * bl;
    }

    /// <summary>Darkens a tone until white text reads on it (contrast at least 4.5), so the text colour never has to flip and no scrim is needed.</summary>
    private static (double H, double S, double L) Deepen(double h, double s, double l)
    {
        for (int i = 0; i < 30 && Luminance(FromHsl(h, s, l)) > 0.17; i++) l *= 0.94;
        return (h, s, l);
    }

    internal static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            double x = v / 255.0;
            return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>The signed shortest turn from hue a to hue b, in degrees (-180 to 180).</summary>
    internal static double SignedGap(double a, double b)
    {
        double d = (b - a + 540) % 360 - 180;
        return d;
    }

    internal static double HueGap(double a, double b)
    {
        double d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    internal static (double H, double S, double L) Hsl((double R, double G, double B) c)
    {
        double r = c.R / 255, g = c.G / 255, b = c.B / 255;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = d / (1 - Math.Abs(2 * l - 1));
        double h = max == r ? ((g - b) / d) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        if (h < 0) h += 360;
        return (h, Math.Clamp(s, 0, 1), l);
    }

    internal static Color FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
