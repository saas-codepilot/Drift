using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drift.Audio;
using Xunit;

namespace Drift.Tests;

public class EdgeCoverageTests
{
    /// <summary>Music-like sound: bass, mids and treble together (a single tone only moves one region of the edge, by design).</summary>
    private static AudioFrame Broad()
    {
        var a = new SpectrumAnalyzer(48000);
        var s = new float[4096];
        foreach ((double hz, double amp) in new[] { (70.0, 0.45), (110.0, 0.25), (900.0, 0.22), (2500.0, 0.16), (6000.0, 0.12), (11000.0, 0.08) })
            for (int i = 0; i < s.Length; i++) s[i] += (float)(amp * Math.Sin(2 * Math.PI * hz * i / 48000.0));
        a.Write(s, s.Length, 1);
        return a.Latest!;
    }

    private static AudioFrame Fresh(AudioFrame f) => new(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, Environment.TickCount64);

    private static byte[] Draw(double coverage, int w = 400, int h = 300)
    {
        byte[] px = Array.Empty<byte>();
        DynamicFixtures.Sta(() =>
        {
            var v = new VisualizerControl { Settings = new VisualizerSettings { Style = "edge" }, StyleOverride = "edge", AutoCapture = false, EdgeCoverage = () => coverage };
            v.FrameSource = () => Fresh(Broad());
            for (int i = 0; i < 120; i++) v.Tick(1 / 60.0);
            BitmapSource bmp = v.Snapshot(w, h);
            px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        });
        return px;
    }

    /// <summary>How many pixels in the box differ from the plain background (0B0D14).</summary>
    private static int Lit(byte[] px, int w, int x0, int y0, int x1, int y1)
    {
        int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y * w + x) * 4;
                if (Math.Abs(px[i] - 0x14) > 3 || Math.Abs(px[i + 1] - 0x0D) > 3 || Math.Abs(px[i + 2] - 0x0B) > 3) n++;
            }

        return n;
    }

    [Fact]
    public void ASmallCoverage_KeepsTheMiddleOfTheScreenClear_AndStillGlowsAtTheEdges()
    {
        byte[] px = Draw(0.10);
        Assert.Equal(0, Lit(px, 400, 60, 60, 340, 240)); // 10 % of 300 px = 30 px: nothing reaches this far in
        Assert.True(Lit(px, 400, 0, 0, 400, 20) > 0, "the top edge should glow");
        Assert.True(Lit(px, 400, 0, 280, 400, 300) > 0, "the bottom edge should glow");
        Assert.True(Lit(px, 400, 0, 0, 20, 300) > 0, "the left edge should glow");
    }

    /// <summary>How far in from the left edge, along the middle row, the glow reaches (in pixels).</summary>
    private static int ReachFromLeft(byte[] px, int w, int h)
    {
        int reach = 0;
        int y = h / 2;
        for (int x = 0; x < w / 2; x++)
        {
            int i = (y * w + x) * 4;
            if (Math.Abs(px[i] - 0x14) > 3 || Math.Abs(px[i + 1] - 0x0D) > 3 || Math.Abs(px[i + 2] - 0x0B) > 3) reach = x + 1;
        }

        return reach;
    }

    [Fact]
    public void ALargerCoverage_ReachesFurtherIn_ButNeverPastTheChosenShare()
    {
        // The glow's reach follows the sound but is capped by the setting: 300 px is the shorter side of the 400 x 300 test picture.
        int small = ReachFromLeft(Draw(0.08), 400, 300), medium = ReachFromLeft(Draw(0.25), 400, 300), large = ReachFromLeft(Draw(0.5), 400, 300);
        Assert.True(small > 0, "the small glow should still be visible");
        Assert.True(small < medium && medium < large, $"{small} < {medium} < {large}");
        Assert.InRange(small, 1, (int)(0.08 * 300) + 2);
        Assert.InRange(medium, 1, (int)(0.25 * 300) + 2);
        Assert.InRange(large, 1, (int)(0.5 * 300) + 2);
    }

    [Fact]
    public void TheGlow_NeverGoesPastTheChosenReach_EvenWhenTheSoundIsLoud()
    {
        byte[] px = Draw(0.05); // 15 px of a 300 px screen
        // Only the middle is checked: the 25 pixels at each edge are where the glow is allowed to be.
        Assert.Equal(0, Lit(px, 400, 25, 25, 375, 275));
    }

    [Fact]
    public void WithNoSound_NothingIsDrawnAtAll()
    {
        byte[] px = Array.Empty<byte>();
        DynamicFixtures.Sta(() =>
        {
            var v = new VisualizerControl { Settings = new VisualizerSettings { Style = "edge" }, StyleOverride = "edge", AutoCapture = false, EdgeCoverage = () => 0.5 };
            v.FrameSource = () => null;
            for (int i = 0; i < 30; i++) v.Tick(1 / 60.0);
            BitmapSource bmp = v.Snapshot(200, 150);
            px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        });
        Assert.Equal(0, Lit(px, 200, 0, 0, 200, 150));
    }

    [Fact]
    public void TheCoverageSetting_IsKeptInRange_Saved_AndLoadedBack()
    {
        var e = new EdgeModeSettings { Coverage = 7 };
        e.Normalize();
        Assert.Equal(EdgeModeSettings.MaxCoverage, e.Coverage);
        e.Coverage = -1;
        e.Normalize();
        Assert.Equal(EdgeModeSettings.MinCoverage, e.Coverage);
        e.Coverage = double.NaN;
        e.Normalize();
        Assert.Equal(EdgeModeSettings.DefaultCoverage, e.Coverage);
        Assert.InRange(new EdgeModeSettings().Coverage, 0.05, 0.2); // the default is a glow along the edges, not a wash over the screen

        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        studio.Settings.Edge.Coverage = 0.3;
        studio.SaveNow();
        var again = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        Assert.Equal(0.3, again.Settings.Edge.Coverage, 3);
    }

    [Fact]
    public void TheSlider_ChangesTheSetting_AndStartsFromTheSavedValue()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "a.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            studio.Settings.Edge.Coverage = 0.2;
            var view = new AudioStudioView(studio);
            view.Measure(new Size(1100, 900));
            Assert.Equal(0.2, view.EdgeCoverageSlider.Value, 2);
            view.EdgeCoverageSlider.Value = 0.4;
            Assert.Equal(0.4, studio.Settings.Edge.Coverage, 2);
        });
    }
}

public class CustomSpectrumColourTests
{
    [Fact]
    public void TheCustomSpectrum_GoesFromTheFirstColour_ThroughTheSecond_ToTheThird()
    {
        var s = new VisualizerSettings { ColorMode = "custom", CustomColor1 = "#FF0000", CustomColor2 = "#00FF00", CustomColor3 = "#0000FF", ArtworkColors = true };
        VisualizerPalette p = VisualizerPalette.Create(s, Colors.Orange, Colors.Gold); // the artwork does not override a colour the user chose
        Assert.Equal(Color.FromRgb(255, 0, 0), p.At(0));
        Assert.Equal(Color.FromRgb(0, 255, 0), p.At(0.5));
        Assert.Equal(Color.FromRgb(0, 0, 255), p.At(1));
        Color quarter = p.At(0.25);
        Assert.InRange(quarter.R, 120, 135);
        Assert.InRange(quarter.G, 120, 135);
    }

    [Fact]
    public void BadColours_FallBackToSafeOnes_AndTheModeIsKnown()
    {
        var s = new VisualizerSettings { ColorMode = "custom", CustomColor1 = "nonsense", CustomColor2 = "", CustomColor3 = "#12" };
        s.Normalize();
        Assert.Equal("custom", s.ColorMode);
        Assert.All(new[] { s.CustomColor1, s.CustomColor2, s.CustomColor3 }, c => Assert.Matches("^#[0-9A-Fa-f]{6}$", c));
        _ = VisualizerPalette.Create(s).At(0.3); // does not throw
    }

    [Fact]
    public void TheCustomColours_AreSavedWithPresets_AndChangingThemMarksThePresetAsChanged()
    {
        var v = new VisualizerSettings { ColorMode = "custom", CustomColor1 = "#112233", CustomColor2 = "#445566", CustomColor3 = "#778899" };
        VisualizerPreset preset = VisualizerPreset.From("Mine", v);
        VisualizerSettings back = preset.ToSettings();
        Assert.Equal(("#112233", "#445566", "#778899"), (back.CustomColor1, back.CustomColor2, back.CustomColor3));
        Assert.True(preset.SameAs(v));
        v.CustomColor2 = "#ABCDEF";
        Assert.False(preset.SameAs(v));
        var target = new VisualizerSettings();
        preset.CopyTo(target);
        Assert.Equal("#445566", target.CustomColor2);
    }

    [Fact]
    public void TheCustomColours_SurviveSavingAndLoading()
    {
        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        studio.Settings.Visualizer.ColorMode = "custom";
        studio.Settings.Visualizer.CustomColor3 = "#A1B2C3";
        studio.SaveNow();
        var again = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        Assert.Equal("custom", again.Settings.Visualizer.ColorMode);
        Assert.Equal("#A1B2C3", again.Settings.Visualizer.CustomColor3, ignoreCase: true);
    }

    [Fact]
    public void ChoosingTheCustomMode_ShowsThreeColourFields_AndTheWheelChangesTheDrawing()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "a.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var view = new AudioStudioView(studio);
            view.Measure(new Size(1100, 900));
            Assert.False(view.CustomColourRowVisible);
            int custom = Array.FindIndex(VisualizerSettings.ColorModes, m => m.Key == "custom");
            Assert.True(custom >= 0);
            view.ColourModeBox.SelectedIndex = custom;
            Assert.Equal("custom", studio.Settings.Visualizer.ColorMode);
            Assert.True(view.CustomColourRowVisible);
            Assert.False(view.SingleColourRowVisible);

            // The wheel (the Drift colour picker) is behind each field: picking a colour there is what changes the setting.
            Appearance.ColorField first = view.CustomColourFields[0];
            first.Panel.SetColor(Color.FromRgb(0x12, 0xAB, 0x34), raise: true);
            Assert.Equal("#12AB34", studio.Settings.Visualizer.CustomColor1, ignoreCase: true);
            view.CustomColourFields[2].HexBox.Text = "#FF8800";
            Assert.Equal("#FF8800", studio.Settings.Visualizer.CustomColor3, ignoreCase: true);

            view.ColourModeBox.SelectedIndex = Array.FindIndex(VisualizerSettings.ColorModes, m => m.Key == "single");
            Assert.False(view.CustomColourRowVisible);
            Assert.True(view.SingleColourRowVisible);
        });
    }
}

public class BpmFollowsTheMusicTests
{
    [Fact]
    public void WhenANewSongStartsAtAnotherTempo_TheNumberFollowsWithinAboutTenSeconds()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Track(new[] { (120.0, 16.0), (150.0, 24.0) }));
        Assert.InRange(t.Last(x => x.Seconds <= 16).Bpm, 118, 122);
        Assert.All(t.Where(x => x.Seconds >= 28), x => Assert.InRange(x.Bpm, 147, 153));
    }

    [Fact]
    public void ARisingTempo_IsNotLeftStuckAtTheOldNumber()
    {
        double rate = Beats.Rate / (double)SpectrumAnalyzer.Hop;
        var e = new BpmEstimator(rate);
        double beatAt = 0, bpm = 120;
        int frames = (int)(40 * rate);
        var shown = new List<double>();
        for (int i = 0; i < frames; i++)
        {
            double flux = 0.1;
            if (i >= (int)beatAt)
            {
                flux += 10;
                bpm = 120 + 60.0 * i / frames; // 120 -> 180 over 40 seconds
                beatAt += rate * 60 / bpm;
            }

            e.Push(flux, 0.1);
            shown.Add(e.Bpm);
        }

        double last = shown[^1];
        Assert.True(last == 0 || last >= 150, $"still showing {last}");
        Assert.DoesNotContain(shown.Skip((int)(30 * rate)), v => v > 0 && Math.Abs(v - 120) < 5); // 120 is long gone by 30 s
    }

    [Fact]
    public void ATempoThatNothingSupportsAnyMore_IsWithdrawn()
    {
        double rate = Beats.Rate / (double)SpectrumAnalyzer.Hop;
        var e = new BpmEstimator(rate);
        double next = 0, period = rate * 60 / 120;
        for (int i = 0; i < (int)(14 * rate); i++)
        {
            double flux = 0.1;
            if (i >= (int)next) { flux += 10; next += period; }
            e.Push(flux, 0.1);
        }

        Assert.InRange(e.Bpm, 118, 122);
        // Loud sound that goes on, but with no pulse at all (a held chord): the old number must not stay on screen.
        var rng = new Random(5);
        for (int i = 0; i < (int)(14 * rate); i++) e.Push(0.1 + 0.02 * rng.NextDouble(), 0.1);
        Assert.Equal(0, e.Bpm);
    }
}
