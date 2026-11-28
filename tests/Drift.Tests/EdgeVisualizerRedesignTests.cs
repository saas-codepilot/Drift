using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drift.Audio;
using Xunit;

namespace Drift.Tests;

/// <summary>Tests of the redesigned edge visualizer: the data flow from the FFT to the picture, frequency response, smoothing, silence, geometry and presets.</summary>
public class EdgeVisualizerRedesignTests
{
    // ---------- helpers: real samples through the real FFT ----------

    private static float[] Mix(int n, params (double Hz, double Amp)[] tones)
    {
        var s = new float[n];
        foreach ((double hz, double amp) in tones)
            for (int i = 0; i < n; i++) s[i] += (float)(amp * Math.Sin(2 * Math.PI * hz * i / 48000.0));
        return s;
    }

    private static AudioFrame Frame(params (double Hz, double Amp)[] tones)
    {
        var a = new SpectrumAnalyzer(48000);
        a.Write(Mix(4096, tones), 4096, 1);
        AudioFrame f = a.Latest!;
        return new AudioFrame(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, Environment.TickCount64);
    }

    /// <summary>A fuller, music-like spectrum for the preview pictures: 1/f harmonics from the bass up (fixed phases, no randomness) plus a kick-like low pulse.</summary>
    private static AudioFrame RichMusic(double gain = 1)
    {
        var tones = new List<(double, double)>();
        for (int k = 0; k < 90; k++)
        {
            double hz = 45 * Math.Pow(14000.0 / 45, k / 89.0);
            tones.Add((hz, gain * 0.16 / Math.Pow(hz / 45, 0.62) * (1 + 0.6 * Math.Sin(k * 1.7))));
        }

        tones.Add((62, gain * 0.35));
        return Frame(tones.ToArray());
    }

    private static AudioFrame Music() => Frame((70, 0.45), (110, 0.25), (900, 0.22), (2500, 0.16), (6000, 0.12), (11000, 0.08));

    private static (BandMapper Mapper, EdgeEngine Engine, VisualizerSettings S) Rig(VisualizerSettings? s = null) => (new BandMapper(64), new EdgeEngine(), s ?? new VisualizerSettings());

    private static void Run(BandMapper m, EdgeEngine e, VisualizerSettings s, AudioFrame? frame, int frames, double dt = 1 / 60.0)
    {
        for (int i = 0; i < frames; i++)
        {
            AudioFrame? f = frame is null ? null : new AudioFrame(frame.Spectrum, frame.Waveform, frame.SampleRate, frame.Rms, Environment.TickCount64);
            m.Update(f, s, dt, Environment.TickCount64);
            e.Update(m, s, dt);
        }
    }

    // ---------- FFT -> renderer data flow & frequency response ----------

    [Theory]
    [InlineData(60, 0)]
    [InlineData(1000, 1)]
    [InlineData(8000, 2)]
    public void ARealTone_RaisesItsOwnRegionMost_BassBottom_MidSides_TrebleTop(double hz, int group)
    {
        var expected = (EdgeGroup)group; // 0 bass, 1 mid, 2 treble
        var (m, e, s) = Rig();
        Run(m, e, s, Frame((hz, 0.5)), 90);
        float own = e.GroupLevel(expected);
        Assert.True(own > 0.35, $"{hz} Hz should clearly raise {expected}: {own}");
        foreach (EdgeGroup other in Enum.GetValues<EdgeGroup>().Where(g => g != expected))
            Assert.True(e.GroupLevel(other) < own * 0.6, $"{hz} Hz: {other} {e.GroupLevel(other)} vs {expected} {own}");
        // and the sides that belong to the region are the ones that move
        EdgeSide side = expected == EdgeGroup.Bass ? EdgeSide.Bottom : expected == EdgeGroup.Treble ? EdgeSide.Top : EdgeSide.Left;
        Assert.True(e.Heights(side).Max() > 0.35);
    }

    [Fact]
    public void BassMidAndTreble_MoveIndependently_OnRealisticMusic()
    {
        var (m, e, s) = Rig();
        Run(m, e, s, Music(), 120);
        Assert.All(Enum.GetValues<EdgeGroup>(), g => Assert.True(e.GroupLevel(g) > 0.3, $"{g} = {e.GroupLevel(g)}"));
        // a bass-only moment: the treble edge falls back while the bass edge stays up
        Run(m, e, s, Frame((70, 0.5)), 90);
        Assert.True(e.GroupLevel(EdgeGroup.Bass) > 0.4);
        Assert.True(e.GroupLevel(EdgeGroup.Treble) < 0.15, "treble " + e.GroupLevel(EdgeGroup.Treble));
        // a treble-only moment: the opposite
        Run(m, e, s, Frame((8000, 0.4)), 120);
        Assert.True(e.GroupLevel(EdgeGroup.Treble) > 0.4);
        Assert.True(e.GroupLevel(EdgeGroup.Bass) < 0.15, "bass " + e.GroupLevel(EdgeGroup.Bass));
    }

    [Fact]
    public void ARealMusicSpectrum_GivesAShapedEdge_NotAFlatBorder()
    {
        var (m, e, s) = Rig();
        Run(m, e, s, Music(), 120);
        foreach (EdgeSide side in Enum.GetValues<EdgeSide>())
        {
            float[] h = e.Heights(side);
            Assert.True(h.Max() - h.Min() > 0.25, $"{side} is flat: {h.Min()}..{h.Max()}");
        }
    }

    [Fact]
    public void TheEdgesFollowTheSpectrumInPlace_LowestFrequencyInTheMiddleOfTheEdge()
    {
        var (m, e, s) = Rig();
        Run(m, e, s, Frame((50, 0.5)), 90);
        float[] h = e.Heights(EdgeSide.Bottom);
        int mid = EdgeEngine.Cells / 2;
        Assert.True(h[mid] > h[2] + 0.2 && h[mid] > h[^3] + 0.2, "a low note lifts the middle of the bottom edge, not its ends");
        Assert.True(Math.Abs(h[mid - 8] - h[mid + 7]) < 0.12, "both halves of an edge match");
    }

    // ---------- smoothing, attack and release ----------

    [Fact]
    public void ARiseIsFast_AndTheFallIsGradualButComplete()
    {
        var (m, e, s) = Rig();
        Run(m, e, s, Frame((70, 0.5)), 4); // about 66 ms
        float early = e.GroupLevel(EdgeGroup.Bass);
        Run(m, e, s, Frame((70, 0.5)), 60);
        float settled = e.GroupLevel(EdgeGroup.Bass);
        Assert.True(early > settled * 0.35, $"attack too slow: {early} of {settled}");

        var seen = new List<float>();
        for (int i = 0; i < 180; i++)
        {
            Run(m, e, s, null, 1);
            seen.Add(e.GroupLevel(EdgeGroup.Bass));
        }

        Assert.True(seen[2] > 0.05, "it does not drop to nothing in a few frames");
        for (int i = 1; i < seen.Count; i++) Assert.True(seen[i] <= seen[i - 1] + 1e-4, $"the fall must never bounce back up (frame {i})");
        Assert.Equal(0, seen[^1]); // and it ends at exactly nothing
    }

    [Fact]
    public void MoreSmoothing_MeansASlowerRelease()
    {
        float Level(double smoothing)
        {
            var (m, e, s) = Rig(new VisualizerSettings { Smoothing = smoothing });
            Run(m, e, s, Frame((70, 0.5)), 60);
            Run(m, e, s, null, 18); // 0.3 s of silence
            return e.GroupLevel(EdgeGroup.Bass);
        }

        Assert.True(Level(0.9) > Level(0.1), "a smoother setting should hold on longer");
    }

    [Fact]
    public void FrameRateDoesNotChangeHowFastItMoves()
    {
        float After(double dt, int frames)
        {
            var (m, e, s) = Rig();
            Run(m, e, s, Frame((70, 0.5)), (int)(0.5 / dt), dt);
            Run(m, e, s, null, frames, dt);
            return e.GroupLevel(EdgeGroup.Bass);
        }

        float at30 = After(1 / 30.0, 6), at60 = After(1 / 60.0, 12); // 0.2 s of silence either way
        Assert.InRange(Math.Abs(at30 - at60), 0, 0.15);
    }

    // ---------- silence ----------

    [Fact]
    public void WithNoSound_NothingMoves_AndEverythingIsExactlyZero()
    {
        var (m, e, s) = Rig();
        Run(m, e, s, null, 240);
        Assert.False(e.HasMotion);
        Assert.True(e.IsResting);
        Assert.Equal(0, e.Energy);
        Assert.Equal(0, e.ParticleCount);
        foreach (EdgeSide side in Enum.GetValues<EdgeSide>())
        {
            Assert.All(e.Heights(side), v => Assert.Equal(0, v));
            Assert.All(e.Peaks(side), v => Assert.Equal(0, v));
        }

        Assert.All(e.Wave, v => Assert.Equal(0, v));
    }

    [Fact]
    public void AfterTheMusicStops_EverythingSettlesToRest_ParticlesAndPeaksIncluded()
    {
        var (m, e, s) = Rig(new VisualizerSettings { Style = "particles" });
        Run(m, e, s, Music(), 120);
        Assert.True(e.HasMotion);
        Run(m, e, s, null, 60 * 4);
        Assert.True(e.IsResting, "after four seconds of silence the edge must be completely at rest");
    }

    [Fact]
    public void AVeryQuietNoiseFloor_IsNotBlownUpIntoAPicture()
    {
        var (m, e, s) = Rig(new VisualizerSettings { Sensitivity = 1 });
        Run(m, e, s, Frame((300, 0.0004)), 90);
        Assert.True(e.Energy < 0.1, "near-silence must not be stretched to fill the screen: " + e.Energy);
    }

    [Fact]
    public void NothingIsRandom_TheSameSoundGivesTheSamePicture()
    {
        float[] Heights()
        {
            var (m, e, s) = Rig();
            Run(m, e, s, Music(), 100);
            return e.Heights(EdgeSide.Bottom).Concat(e.Heights(EdgeSide.Left)).ToArray();
        }

        Assert.Equal(Heights(), Heights());
    }

    [Fact]
    public void EveryValueStaysInRange_EvenForExtremeSettingsAndLoudSound()
    {
        var (m, e, s) = Rig(new VisualizerSettings { Sensitivity = 6, Smoothing = 0.95, Speed = 4 });
        Run(m, e, s, Frame((70, 1.0), (900, 1.0), (7000, 1.0)), 200);
        foreach (EdgeSide side in Enum.GetValues<EdgeSide>())
        {
            Assert.All(e.Heights(side), v => Assert.InRange(v, 0f, 1f));
            Assert.All(e.Peaks(side), v => Assert.InRange(v, 0f, 1f));
        }

        Assert.All(e.Wave, v => Assert.InRange(v, -1f, 1f));
        var bad = new VisualizerSettings { Sensitivity = double.NaN, Smoothing = double.PositiveInfinity, Speed = double.NaN };
        e.Update(m, bad, 0.016);
        Assert.False(float.IsNaN(e.Heights(EdgeSide.Top)[0]));
    }

    [Fact]
    public void Sensitivity_RaisesTheEdge()
    {
        float Level(double sens)
        {
            var (m, e, s) = Rig(new VisualizerSettings { Sensitivity = sens });
            Run(m, e, s, Frame((70, 0.05), (900, 0.05)), 90);
            return e.Heights(EdgeSide.Bottom).Sum() + e.Heights(EdgeSide.Left).Sum();
        }

        Assert.True(Level(3) > Level(0.5) * 1.2, "a higher sensitivity should make a quiet sound show more");
    }

    [Fact]
    public void Particles_AreBornWhereTheSoundJumped_NeverFromSilence_AndStayInsideTheReach()
    {
        var (m, e, s) = Rig(new VisualizerSettings { Style = "particles" });
        Run(m, e, s, null, 60);
        Assert.Equal(0, e.ParticleCount);
        Run(m, e, s, Frame((70, 0.5), (900, 0.3), (6000, 0.2)), 30);
        Assert.True(e.ParticleCount > 0, "a sudden loud sound throws sparks");
        foreach (EdgeParticle p in e.Particles.ToArray())
        {
            Assert.InRange(p.A, -0.1f, 1.1f);
            Assert.InRange(p.Dist, 0f, 1f);
        }
    }

    // ---------- geometry ----------

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(3440, 1440)]
    [InlineData(1080, 1920)]
    [InlineData(800, 600)]
    [InlineData(3840, 2160)]
    public void Strips_AlwaysStayInsideThePicture_AtAnyResolutionAndAspectRatio(double w, double h)
    {
        var sz = new Size(w, h);
        foreach (EdgeSide side in Enum.GetValues<EdgeSide>())
            foreach (double d in new[] { -50, 0, 1, 40, 700, 1e9 })
                foreach ((double a0, double a1) in new[] { (0.0, 1.0), (-1.0, 2.0), (0.4, 0.2), (0.9, 5.0) })
                {
                    Rect r = EdgeRenderer.Strip(sz, side, a0, a1, d);
                    Assert.True(r.Left >= 0 && r.Top >= 0 && r.Right <= w + 1e-6 && r.Bottom <= h + 1e-6, $"{side} d={d} a=({a0},{a1}) -> {r}");
                    Assert.True(r.Width >= 0 && r.Height >= 0);
                    Assert.True(side is EdgeSide.Top or EdgeSide.Bottom ? r.Height <= Math.Min(w, h) + 1e-6 : r.Width <= Math.Min(w, h) + 1e-6);
                }
    }

    [Fact]
    public void Strips_StartAtTheirOwnScreenEdge()
    {
        var sz = new Size(1000, 600);
        Assert.Equal(0, EdgeRenderer.Strip(sz, EdgeSide.Top, 0, 1, 50).Top);
        Assert.Equal(600, EdgeRenderer.Strip(sz, EdgeSide.Bottom, 0, 1, 50).Bottom);
        Assert.Equal(0, EdgeRenderer.Strip(sz, EdgeSide.Left, 0, 1, 50).Left);
        Assert.Equal(1000, EdgeRenderer.Strip(sz, EdgeSide.Right, 0, 1, 50).Right);
        Assert.Equal(new Point(500, 50), EdgeRenderer.At(sz, EdgeSide.Top, 0.5, 50));
        Assert.Equal(new Point(950, 300), EdgeRenderer.At(sz, EdgeSide.Right, 0.5, 50));
        Assert.Equal(new Point(500, 550), EdgeRenderer.At(sz, EdgeSide.Bottom, 0.5, 50));
        Assert.Equal(new Point(50, 300), EdgeRenderer.At(sz, EdgeSide.Left, 0.5, 50));
    }

    [Fact]
    public void ColumnCount_FollowsTheEdgeLength_AndStaysBounded()
    {
        Assert.True(EdgeRenderer.Columns(3840, false) > EdgeRenderer.Columns(800, false));
        Assert.InRange(EdgeRenderer.Columns(10, false), 24, 360);
        Assert.InRange(EdgeRenderer.Columns(100000, false), 24, 360);
        Assert.True(EdgeRenderer.Columns(1920, true) < EdgeRenderer.Columns(1920, false)); // power saver draws fewer
    }

    [Fact]
    public void AMovedWindow_IsPutBackWhenWindowsRescaledIt()
    {
        var wanted = new Rect(1920, 0, 2560, 1440);
        Assert.False(ModeWin32.NeedsReplace(wanted, wanted));
        Assert.False(ModeWin32.NeedsReplace(new Rect(1920.4, 0.3, 2560.6, 1439.5), wanted));
        Assert.True(ModeWin32.NeedsReplace(new Rect(1920, 0, 1706, 960), wanted)); // shrunk by a DPI change
        Assert.True(ModeWin32.NeedsReplace(new Rect(1900, 0, 2560, 1440), wanted));
    }

    // ---------- the picture itself ----------

    private static readonly (byte B, byte G, byte R) Bg = (0x14, 0x0D, 0x0B);

    private static byte[] Render(VisualizerSettings s, int w, int h, double coverage, AudioFrame? frame, int ticks = 120)
    {
        byte[] px = Array.Empty<byte>();
        DynamicFixtures.Sta(() =>
        {
            var v = new VisualizerControl { Settings = s, StyleOverride = "edge", AutoCapture = false, EdgeCoverage = () => coverage };
            v.FrameSource = () => frame is null ? null : new AudioFrame(frame.Spectrum, frame.Waveform, frame.SampleRate, frame.Rms, Environment.TickCount64);
            for (int i = 0; i < ticks; i++) v.Tick(1 / 60.0);
            BitmapSource bmp = v.Snapshot(w, h);
            px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        });
        return px;
    }

    private static bool IsLit(byte[] px, int i) => Math.Abs(px[i] - Bg.B) > 3 || Math.Abs(px[i + 1] - Bg.G) > 3 || Math.Abs(px[i + 2] - Bg.R) > 3;

    private static int LitIn(byte[] px, int w, int x0, int y0, int x1, int y1)
    {
        int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (IsLit(px, (y * w + x) * 4)) n++;
        return n;
    }

    public static IEnumerable<object[]> Styles() => new[] { "bars", "waveform", "aurora", "fluid", "particles", "edge", "circular", "tunnel" }.Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(Styles))]
    public void EveryStyle_DrawsAllFourEdges_LeavesTheMiddleClear_AndMakesNoDarkArtefacts(string style)
    {
        const int w = 640, h = 400;
        double coverage = 0.12;
        byte[] px = Render(new VisualizerSettings { Style = style }, w, h, coverage, Music());
        int reach = (int)(coverage * h);
        Assert.True(LitIn(px, w, 0, 0, w, reach + 4) > 200, style + ": top edge is empty");
        Assert.True(LitIn(px, w, 0, h - reach - 4, w, h) > 200, style + ": bottom edge is empty");
        Assert.True(LitIn(px, w, 0, 0, reach + 4, h) > 200, style + ": left edge is empty");
        Assert.True(LitIn(px, w, w - reach - 4, 0, w, h) > 200, style + ": right edge is empty");
        int margin = reach + 12; // soft round line caps and spark heads may stick out a few pixels
        Assert.Equal(0, LitIn(px, w, margin, margin, w - margin, h - margin));

        // no black: nothing may be darker than the background it was drawn over (the colours are all brighter than it)
        int sumBg = Bg.B + Bg.G + Bg.R, dark = 0;
        for (int i = 0; i < px.Length; i += 4) if (px[i] + px[i + 1] + px[i + 2] < sumBg - 6) dark++;
        Assert.Equal(0, dark);
    }

    [Fact]
    public void TheStyles_LookClearlyDifferentFromEachOther()
    {
        const int w = 480, h = 300;
        var shots = new Dictionary<string, byte[]>();
        foreach (string style in new[] { "bars", "waveform", "aurora", "fluid", "particles", "edge" })
            shots[style] = Render(new VisualizerSettings { Style = style }, w, h, 0.2, Music());
        string[] keys = shots.Keys.ToArray();
        for (int i = 0; i < keys.Length; i++)
            for (int j = i + 1; j < keys.Length; j++)
            {
                byte[] a = shots[keys[i]], b = shots[keys[j]];
                int diff = 0;
                for (int p = 0; p < a.Length; p += 4) if (Math.Abs(a[p] - b[p]) + Math.Abs(a[p + 1] - b[p + 1]) + Math.Abs(a[p + 2] - b[p + 2]) > 24) diff++;
                Assert.True(diff > 400, $"{keys[i]} and {keys[j]} look almost the same ({diff} different pixels)");
            }
    }

    [Fact]
    public void Silence_DrawsNothing_AndSoundThenSilence_ClearsTheScreen()
    {
        Assert.Equal(0, LitIn(Render(new VisualizerSettings(), 320, 200, 0.3, null, 90), 320, 0, 0, 320, 200));
        byte[] px = Array.Empty<byte>();
        DynamicFixtures.Sta(() =>
        {
            var v = new VisualizerControl { Settings = new VisualizerSettings(), StyleOverride = "edge", AutoCapture = false, EdgeCoverage = () => 0.3 };
            AudioFrame? frame = Music();
            v.FrameSource = () => frame is null ? null : new AudioFrame(frame.Spectrum, frame.Waveform, frame.SampleRate, frame.Rms, Environment.TickCount64);
            for (int i = 0; i < 90; i++) v.Tick(1 / 60.0);
            BitmapSource loud = v.Snapshot(320, 200);
            var l = new byte[320 * 200 * 4];
            loud.CopyPixels(l, 320 * 4, 0);
            Assert.True(LitIn(l, 320, 0, 0, 320, 200) > 1000);
            frame = null;
            for (int i = 0; i < 60 * 4; i++) v.Tick(1 / 60.0);
            BitmapSource quiet = v.Snapshot(320, 200);
            px = new byte[320 * 200 * 4];
            quiet.CopyPixels(px, 320 * 4, 0);
        });
        Assert.Equal(0, LitIn(px, 320, 0, 0, 320, 200));
    }

    [Fact]
    public void Coverage_Sensitivity_AndColour_ReallyChangeThePicture()
    {
        const int w = 480, h = 300;
        int Total(VisualizerSettings s, double cov) => LitIn(Render(s, w, h, cov, Music()), w, 0, 0, w, h);
        Assert.True(Total(new VisualizerSettings(), 0.30) > Total(new VisualizerSettings(), 0.08) * 1.5, "a larger reach lights more of the screen");
        AudioFrame quiet = Frame((70, 0.06), (900, 0.04), (6000, 0.03));
        int Quiet(double sens) => LitIn(Render(new VisualizerSettings { Sensitivity = sens }, w, h, 0.2, quiet), w, 0, 0, w, h);
        Assert.True(Quiet(4) > Quiet(0.4), "a higher sensitivity shows a quiet sound more");

        double RedShare(string hex)
        {
            byte[] px = Render(new VisualizerSettings { ColorMode = "single", SingleColor = hex }, w, h, 0.2, Music());
            double r = 0, b = 0;
            for (int i = 0; i < px.Length; i += 4) if (IsLit(px, i)) { r += px[i + 2]; b += px[i]; }
            return r / Math.Max(1, r + b);
        }

        Assert.True(RedShare("#FF2020") > 0.58, "a red setting must draw red");
        Assert.True(RedShare("#2020FF") < 0.42, "a blue setting must draw blue");
    }

    [Fact]
    public void EveryBuiltInPreset_DrawsOnTheEdge_InItsOwnColours_AndMapsToARealEdgeStyle()
    {
        const int w = 400, h = 260;
        var used = new HashSet<EdgeStyle>();
        foreach (VisualizerPreset p in VisualizerPresets.BuiltIn)
        {
            VisualizerSettings s = p.ToSettings();
            used.Add(EdgeStyles.For(p.Style));
            byte[] px = Render(s, w, h, 0.18, Music(), 90);
            Assert.True(LitIn(px, w, 0, 0, w, h) > 300, p.Name + " draws nothing on the edge");
            int margin = (int)(0.18 * h) + 14;
            Assert.Equal(0, LitIn(px, w, margin, margin, w - margin, h - margin));

            if (p.ColorMode == "single")
            {
                (int r, int g, int b) = (Convert.ToInt32(p.SingleColor.Substring(1, 2), 16), Convert.ToInt32(p.SingleColor.Substring(3, 2), 16), Convert.ToInt32(p.SingleColor.Substring(5, 2), 16));
                int[] want = { r, g, b };
                int top = Array.IndexOf(want, want.Max());
                if (want.Max() - want.OrderByDescending(x => x).ElementAt(1) >= 25)
                {
                    double[] sum = new double[3];
                    for (int i = 0; i < px.Length; i += 4) if (IsLit(px, i)) { sum[0] += px[i + 2]; sum[1] += px[i + 1]; sum[2] += px[i]; }
                    Assert.True(Array.IndexOf(sum, sum.Max()) == top, p.Name + " is not drawn in its own colour");
                }
            }
        }

        Assert.True(used.Count >= 5, "the presets should use at least five different edge looks, used: " + string.Join(",", used));
        Assert.Equal(VisualizerPresets.BuiltIn.Count, 39);
    }

    [Fact]
    public void PresetsKeepTheirOwnLookOnTheFloatingAndIslandSurfaces()
    {
        // only the edge overlay maps a preset's style to an edge look; the other surfaces still draw the preset's own style
        foreach (VisualizerPreset p in VisualizerPresets.BuiltIn)
        {
            Assert.Equal("edge", VisualizerPresetCatalog.RenderedStyle(p, VisualizerSurface.Edge));
            Assert.Equal(p.Style, VisualizerPresetCatalog.RenderedStyle(p, VisualizerSurface.Floating));
            Assert.Equal(p.Style, VisualizerPresetCatalog.RenderedStyle(p, VisualizerSurface.Island));
        }

        Assert.Equal(EdgeStyle.Glow, EdgeStyles.For("edge"));
        Assert.Equal(EdgeStyle.Bars, EdgeStyles.For("bars"));
        Assert.Equal(EdgeStyle.Wave, EdgeStyles.For("waveform"));
        Assert.Equal(EdgeStyle.Aurora, EdgeStyles.For("aurora"));
        Assert.Equal(EdgeStyle.Fluid, EdgeStyles.For("fluid"));
        Assert.Equal(EdgeStyle.Particles, EdgeStyles.For("particles"));
        Assert.Equal(EdgeStyle.Glow, EdgeStyles.For("not a style"));
    }

    /// <summary>Writes pictures of the edge visualizer (every style, and bass-only / treble-only sound) to island-previews so the look can be reviewed.</summary>
    [Fact]
    public void WritePreviewPictures()
    {
        string dir = System.IO.Path.Combine(AppContext.BaseDirectory, "island-previews");
        System.IO.Directory.CreateDirectory(dir);
        void Save(string name, VisualizerSettings s, AudioFrame f, double cov = 0.16)
        {
            BitmapSource bmp = null!;
            DynamicFixtures.Sta(() =>
            {
                var v = new VisualizerControl { Settings = s, StyleOverride = "edge", AutoCapture = false, EdgeCoverage = () => cov };
                v.FrameSource = () => new AudioFrame(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, Environment.TickCount64);
                for (int i = 0; i < 100; i++) v.Tick(1 / 60.0);
                bmp = v.Snapshot(960, 540);
            });
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = System.IO.File.Create(System.IO.Path.Combine(dir, name + ".png"));
            enc.Save(fs);
        }

        foreach (string style in new[] { "edge", "bars", "waveform", "aurora", "fluid", "particles" })
            Save("edge-" + style, new VisualizerSettings { Style = style, ColorMode = "drift", ArtworkColors = false }, RichMusic());
        Save("edge-neon-bars", new VisualizerSettings { Style = "bars", ColorMode = "custom", CustomColor1 = "#FF00C8", CustomColor2 = "#00F0FF", CustomColor3 = "#FCEE0A" }, RichMusic());
        Save("edge-rainbow-aurora", new VisualizerSettings { Style = "aurora", ColorMode = "spectrum" }, RichMusic());
        Save("edge-quiet-fluid", new VisualizerSettings { Style = "fluid", ColorMode = "custom", CustomColor1 = "#00B4D8", CustomColor2 = "#0077B6", CustomColor3 = "#90E0EF" }, RichMusic(0.25));
        Save("edge-bass-only", new VisualizerSettings { Style = "bars", ColorMode = "drift", ArtworkColors = false }, Frame((60, 0.5), (90, 0.4)));
        Save("edge-treble-only", new VisualizerSettings { Style = "bars", ColorMode = "drift", ArtworkColors = false }, Frame((5000, 0.3), (9000, 0.3)));
        Assert.True(System.IO.Directory.GetFiles(dir, "edge-*.png").Length >= 11);
    }
}
