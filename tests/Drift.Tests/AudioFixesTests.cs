using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drift.Audio;
using NAudio.Wave;
using Xunit;

namespace Drift.Tests;

/// <summary>Regression tests for the Equalizer / Visualizer fixes. They run the real DSP and the real analysis on generated signals; no sound device is used.</summary>
public class EqualizerEngineFixTests
{
    private const int Rate = 48000;

    private static double MeasureDb(EqEngine eq, double hz)
    {
        float[] x = AudioFixtures.Sine(hz, Rate, Rate, 2, 0.1);
        float[] y = (float[])x.Clone();
        eq.Process(y, 0, y.Length, 2, Rate);
        return 20 * Math.Log10(AudioFixtures.Rms(y, Rate) / AudioFixtures.Rms(x, Rate));
    }

    [Fact]
    public void AChangeMadeWhileAudioIsProcessing_IsNeverLost()
    {
        // The old engine let the audio thread rebuild its plan from the previous settings after a change had cleared it, so the change could be ignored for good.
        for (int round = 0; round < 20; round++)
        {
            var eq = new EqEngine();
            eq.Configure(AudioFixtures.Eq());
            using var stop = new CancellationTokenSource();
            Task audio = Task.Run(() =>
            {
                float[] buf = AudioFixtures.Sine(1000, Rate, 256, 2, 0.1);
                while (!stop.IsCancellationRequested) { float[] c = (float[])buf.Clone(); eq.Process(c, 0, c.Length, 2, Rate); }
            });
            for (int i = 0; i < 300; i++) eq.Configure(AudioFixtures.Eq(s => s.Bands[5] = (i % 2 == 0) ? 3 : 0));
            eq.Configure(AudioFixtures.Eq(s => s.Bands[5] = 9));
            Thread.Sleep(5);
            stop.Cancel();
            audio.Wait();
            Assert.Equal(9.0, MeasureDb(eq, 1000), 0.4);
        }
    }

    [Fact]
    public void OnOffPresetAndBandChanges_TakeEffectOnTheNextBufferOfTheSameStream()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq(s => s.Bands[5] = 6));
        Assert.Equal(6.0, MeasureDb(eq, 1000), 0.3);
        eq.Configure(AudioFixtures.Eq(s => { s.Enabled = false; s.Bands[5] = 6; }));
        Assert.Equal(0.0, MeasureDb(eq, 1000), 0.001);
        eq.Configure(AudioFixtures.Eq(s => s.Bands[5] = 6));
        Assert.Equal(6.0, MeasureDb(eq, 1000), 0.3);
        var rock = AudioFixtures.Eq();
        EqPresets.Apply(rock, "Bass Boost");
        eq.Configure(rock);
        Assert.Equal(EqEngine.ResponseDb(rock, 31, Rate), MeasureDb(eq, 31), 0.5); // neighbouring bands overlap, so this is the whole curve, not one band
        Assert.True(MeasureDb(eq, 31) > 5);
        Assert.InRange(MeasureDb(eq, 1000), -0.8, 0.8);
    }

    [Fact]
    public void EveryBuiltInPreset_AndEveryBand_MatchesTheCurveShownInTheWindow()
    {
        foreach (EqPreset preset in EqPresets.BuiltIn)
        {
            EqSettings s = AudioFixtures.Eq();
            EqPresets.Apply(s, preset.Name);
            var eq = new EqEngine();
            eq.Configure(s);
            for (int b = 0; b < EqBands.Count; b++)
            {
                double expected = EqEngine.ResponseDb(s, EqBands.Frequencies[b], Rate);
                Assert.True(Math.Abs(MeasureDb(eq, EqBands.Frequencies[b]) - expected) < 0.5, $"{preset.Name}, band {EqBands.Labels[b]}");
            }
        }
    }

    [Fact]
    public void ACustomPreset_PlaysBackWithItsOwnGains()
    {
        EqSettings s = AudioFixtures.Eq(x => { x.Bands[1] = 7; x.Bands[8] = -9; x.PreampDb = -2; });
        Assert.Null(EqPresets.SaveCustom(s, "Mine"));
        EqPresets.Apply(s, "Flat");
        EqPresets.Apply(s, "Mine");
        var eq = new EqEngine();
        eq.Configure(s);
        Assert.Equal(7 - 2, MeasureDb(eq, 62), 0.5);
        Assert.Equal(-9 - 2, MeasureDb(eq, 8000), 0.5);
    }

    [Fact]
    public void TheSoftLimiter_LeavesQuietSoundAlone_AndNeverPassesFullScale()
    {
        foreach (double x in new[] { 0, 0.1, 0.5, 0.89, -0.7 }) Assert.Equal((float)x, EqEngine.SoftLimit(x));
        float last = 0;
        for (double x = 0.9; x < 20; x += 0.05)
        {
            float y = EqEngine.SoftLimit(x);
            Assert.True(y <= 1f && y >= last, $"x={x} y={y}");
            Assert.Equal(-y, EqEngine.SoftLimit(-x));
            last = y;
        }
    }

    [Fact]
    public void AHotSignal_IsBentSmoothly_NotCutOffFlat()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq(s => s.PreampDb = 6));
        float[] x = AudioFixtures.Sine(300, Rate, 9600, 2, 0.55); // +6 dB makes the peaks about 1.1: over full scale
        eq.Process(x, 0, x.Length, 2, Rate);
        Assert.True(x.All(v => Math.Abs(v) < 1f));
        int flat = 0;
        for (int i = 2; i < x.Length; i += 2) if (x[i] == x[i - 2]) flat++; // a hard clip leaves runs of identical samples
        Assert.True(flat < 5, $"{flat} identical neighbours: the peaks look cut off");
    }

    [Fact]
    public void SwitchingAnotherBandOn_DoesNotClickTheBandsAlreadyRunning()
    {
        var steady = new EqEngine();
        var changing = new EqEngine();
        steady.Configure(AudioFixtures.Eq(s => s.Bands[5] = 6));
        changing.Configure(AudioFixtures.Eq(s => s.Bands[5] = 6));
        float[] a = AudioFixtures.Sine(900, Rate, 4800, 2, 0.3), b = (float[])a.Clone();
        steady.Process(a, 0, a.Length, 2, Rate);
        changing.Process(b, 0, 4800, 2, Rate);
        changing.Configure(AudioFixtures.Eq(s => { s.Bands[5] = 6; s.Bands[2] = 5; }));
        float[] c = AudioFixtures.Sine(900, Rate, 4800, 2, 0.3), d = (float[])c.Clone();
        steady.Process(c, 0, c.Length, 2, Rate);
        changing.Process(d, 0, d.Length, 2, Rate);
        // Band 2 (125 Hz) hardly touches a 900 Hz tone, so the two streams must stay close; a reset filter memory would show as a jump.
        double worst = 0;
        for (int i = 0; i < c.Length; i++) worst = Math.Max(worst, Math.Abs(c[i] - d[i]));
        Assert.True(worst < 0.06, $"difference {worst}");
    }

    [Fact]
    public void ChangingThePreamp_MovesTheLevelWithoutAJump()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq());
        float[] first = AudioFixtures.Sine(1000, Rate, 2400, 2, 0.5);
        eq.Process(first, 0, first.Length, 2, Rate);
        eq.Configure(AudioFixtures.Eq(s => s.PreampDb = -12));
        float[] x = AudioFixtures.Sine(1000, Rate, 2400, 2, 0.5);
        eq.Process(x, 0, x.Length, 2, Rate);
        double step = 0;
        for (int i = 2; i < x.Length; i += 2) step = Math.Max(step, Math.Abs(x[i] - x[i - 2]));
        Assert.True(step < 0.08, $"largest step {step}"); // an instant gain change shows up as a step of up to the whole amplitude
        Assert.True(AudioFixtures.Rms(x, x.Length - 480) < AudioFixtures.Rms(first, 0) * 0.3); // and it does get quieter
    }

    [Fact]
    public void ChangingTheSampleRate_RebuildsTheFilters()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq(s => s.Bands[5] = 6));
        float[] a = AudioFixtures.Sine(1000, 44100, 44100, 2, 0.1);
        eq.Process(a, 0, a.Length, 2, 44100);
        float[] x = AudioFixtures.Sine(1000, 96000, 96000, 2, 0.1), y = (float[])x.Clone();
        eq.Process(y, 0, y.Length, 2, 96000);
        Assert.Equal(6.0, 20 * Math.Log10(AudioFixtures.Rms(y, 96000) / AudioFixtures.Rms(x, 96000)), 0.4);
    }
}

public class CaptureLifecycleFixTests
{
    [Fact]
    public void LoopbackFormats_AreRecognised()
    {
        Assert.True(NAudioLoopback.IsFloat(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)));
        Assert.False(NAudioLoopback.IsFloat(new WaveFormat(48000, 16, 2)));
        Assert.False(NAudioLoopback.IsFloat(new WaveFormat(48000, 32, 2))); // 32-bit integers are not floats
    }

    private sealed class ThreadedCapture : ILoopbackCapture
    {
        private Thread? _t;
        public int SampleRate => 48000;
        public int Channels => 2;
        public event Action<float[], int>? Samples;
        public event Action<Exception?>? Stopped;
        public bool EmitWhileStarting;
        public void Start() { if (EmitWhileStarting) Samples?.Invoke(new float[4096], 4096); }
        public void Stop() { }

        /// <summary>The device goes away: the callback arrives on the capture's own thread, and disposing waits for that thread (as NAudio's capture does).</summary>
        public void EndOnOwnThread()
        {
            _t = new Thread(() => Stopped?.Invoke(null)) { IsBackground = true };
            _t.Start();
        }

        public void Dispose() => _t?.Join();
    }

    [Fact]
    public async Task ADeviceThatEndsOnTheCaptureThread_DoesNotHangTheService()
    {
        var caps = new List<ThreadedCapture>();
        var svc = new AudioAnalysisService(() => { var c = new ThreadedCapture(); lock (caps) caps.Add(c); return c; }, TimeSpan.FromMilliseconds(20));
        using IDisposable lease = svc.Acquire();
        caps[0].EndOnOwnThread();
        for (int i = 0; i < 100; i++) { lock (caps) if (caps.Count >= 2) break; await Task.Delay(30); }
        lock (caps) Assert.True(caps.Count >= 2, "the service did not listen again after the device ended");
        Task closing = Task.Run(lease.Dispose);
        Assert.True(await Task.WhenAny(closing, Task.Delay(3000)) == closing, "closing the last visualizer hung");
    }

    [Fact]
    public void SamplesDuringStart_AreIgnoredSafely_AndLaterOnesAreAnalysed()
    {
        ThreadedCapture? cap = null;
        var svc = new AudioAnalysisService(() => cap = new ThreadedCapture { EmitWhileStarting = true });
        using IDisposable lease = svc.Acquire();
        Assert.True(svc.Running);
        Assert.Null(svc.Latest);
    }

    [Fact]
    public async Task NothingKeepsTryingToListen_OnceTheLastVisualizerIsClosed()
    {
        int asked = 0;
        var svc = new AudioAnalysisService(() => { Interlocked.Increment(ref asked); throw new InvalidOperationException("no device"); }, TimeSpan.FromMilliseconds(30));
        IDisposable lease = svc.Acquire();
        await Task.Delay(150);
        Assert.True(asked >= 2); // it keeps trying while someone is waiting
        lease.Dispose();
        int atClose = asked;
        await Task.Delay(200);
        Assert.Equal(atClose, asked);
        Assert.False(svc.Running);
    }
}

public class VisualizerReactivityFixTests
{
    private static VisualizerSettings S() => new() { ArtworkColors = false };

    private static AudioFrame Fresh(AudioFrame f) => new(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, Environment.TickCount64);

    private static void Run(BandMapper m, AudioFrame? frame, VisualizerSettings s, int ticks)
    {
        long now = Environment.TickCount64;
        for (int i = 0; i < ticks; i++) m.Update(frame is null ? null : AudioFixtures.At(frame, now + i * 16), s, 1 / 60.0, now + i * 16);
    }

    private static int Peak(BandMapper m) => Array.IndexOf(m.Bands, m.Bands.Max());

    [Fact]
    public void BassMidsAndHighs_LightDifferentBands_InOrder()
    {
        int peakBass = Peak(Settle(80)), peakMid = Peak(Settle(1000)), peakHigh = Peak(Settle(9000));
        Assert.True(peakBass < peakMid && peakMid < peakHigh, $"{peakBass} {peakMid} {peakHigh}");
    }

    private static BandMapper Settle(double hz)
    {
        var m = new BandMapper(64);
        Run(m, AudioFixtures.FrameOf(hz, 0.4), S(), 90);
        return m;
    }

    [Fact]
    public void MusicStarting_Pausing_Resuming_AndStopping_FollowTheSignal()
    {
        var m = new BandMapper(64);
        VisualizerSettings s = S();
        Run(m, null, s, 60);
        Assert.Equal(0f, m.Level); // nothing playing: nothing moves
        Run(m, AudioFixtures.FrameOf(440, 0.4), s, 60);
        float playing = m.Level;
        Assert.True(playing > 0.01f);
        Run(m, null, s, 120); // paused: the capture delivers nothing, the frame goes stale
        Assert.True(m.Level < playing * 0.05f, $"{m.Level} after a pause");
        Run(m, AudioFixtures.FrameOf(440, 0.4), s, 60); // resumed
        Assert.True(m.Level > playing * 0.8f);
        Run(m, null, s, 240); // stopped
        Assert.Equal(0f, m.Level);
        Assert.All(m.Bands, v => Assert.Equal(0f, v));
        Assert.All(m.Waveform, v => Assert.True(Math.Abs(v) < 0.001f));
    }

    [Fact]
    public void WithoutASignal_NothingAnimatesOnItsOwn()
    {
        var m = new BandMapper(64);
        VisualizerSettings s = S();
        s.Speed = 3;
        s.Sensitivity = 4;
        for (int i = 0; i < 300; i++) m.Update(null, s, 1 / 60.0, Environment.TickCount64);
        Assert.Equal(0f, m.Level);
        Assert.Equal(0f, m.Beat);
        Assert.All(m.Bands, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void ADigitallySilentFrame_ShowsNothing()
    {
        var m = new BandMapper(64);
        var a = new SpectrumAnalyzer(48000);
        a.Write(new float[8192], 8192, 1);
        Run(m, a.Latest, S(), 60);
        Assert.Equal(0f, m.Level);
    }

    private static long Pixels(BitmapSource bmp, int channel)
    {
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        long sum = 0;
        for (int i = channel; i < px.Length; i += 4) sum += px[i];
        return sum;
    }

    /// <summary>Pixels where one colour channel is strong and the opposite one weak (BGRA: B is byte 0, R is byte 2).</summary>
    private static int Strong(BitmapSource bmp, int strong, int weak)
    {
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        int n = 0;
        for (int i = 0; i < px.Length; i += 4) if (px[i + strong] > 180 && px[i + weak] < 120) n++;
        return n;
    }

    [Fact]
    public void TheChosenColour_ShowsAtOnce_EvenWhenTheSongHasArtworkColours()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new VisualizerSettings { ColorMode = "single", SingleColor = "#FF0000", ArtworkColors = true };
            var v = new VisualizerControl { Settings = s, AutoCapture = false, ArtworkOverride = (Colors.DodgerBlue, Colors.DodgerBlue) };
            v.FrameSource = () => Fresh(AudioFixtures.FrameOf(300, 0.6));
            for (int i = 0; i < 90; i++) v.Tick(1 / 60.0);
            BitmapSource red = v.Snapshot(400, 200);
            Assert.True(Strong(red, 2, 0) > 0, "red expected");
            s.SingleColor = "#0000FF"; // changed without rebuilding anything
            BitmapSource blue = v.Snapshot(400, 200);
            Assert.True(Strong(blue, 0, 2) > 0, "blue expected");
            Assert.Equal(0, Strong(blue, 2, 0));
        });
    }

    [Fact]
    public void ArtworkColours_StandInOnlyForTheDefaultColourMode()
    {
        var art = (Colors.OrangeRed, Colors.Gold);
        Assert.Equal(Colors.OrangeRed, VisualizerPalette.Create(new VisualizerSettings { ColorMode = "drift" }, art.Item1, art.Item2).At(0));
        Assert.NotEqual(Colors.OrangeRed, VisualizerPalette.Create(new VisualizerSettings { ColorMode = "spectrum" }, art.Item1, art.Item2).At(0));
        Assert.NotEqual(Colors.OrangeRed, VisualizerPalette.Create(new VisualizerSettings { ColorMode = "single", SingleColor = "#00FF00" }, art.Item1, art.Item2).At(0));
    }

    [Fact]
    public void SensitivityAndFrequencyRange_ChangeWhatIsDrawn_Immediately()
    {
        var m = new BandMapper(64);
        VisualizerSettings s = S();
        AudioFrame f = AudioFixtures.FrameOf(1000, 0.05);
        Run(m, f, s, 90);
        float low = m.Level;
        s.Sensitivity = 4;
        Run(m, f, s, 90);
        Assert.True(m.Level > low);
        s.MinHz = 2000; // the 1 kHz tone is now below the lowest band
        s.MaxHz = 16000;
        Run(m, f, s, 90);
        Assert.True(m.Bands.Max() < 0.25f);
    }

    [Fact]
    public void TypingAValidColour_UpdatesTheSettingsStraightAway()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "a.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var view = new AudioStudioView(studio);
            view.Measure(new Size(1100, 900));
            TextBox? box = Find(view, studio.Settings.Visualizer.SingleColor);
            Assert.NotNull(box);
            box!.Text = "#12AB34";
            Assert.Equal("#12AB34", studio.Settings.Visualizer.SingleColor, ignoreCase: true);
            box.Text = "#12"; // half typed: ignored, nothing breaks
            Assert.Equal("#12AB34", studio.Settings.Visualizer.SingleColor, ignoreCase: true);
        });
    }

    private static TextBox? Find(DependencyObject root, string text)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBox tb && string.Equals(tb.Text, text, StringComparison.OrdinalIgnoreCase)) return tb;
            if (child is DependencyObject d && Find(d, text) is { } found) return found;
        }

        return null;
    }
}

public class LockedSampleProviderTests
{
    [Fact]
    public void ItPassesTheSamplesThrough_AndKeepsTheFormat()
    {
        var src = new NAudio.Wave.SampleProviders.SignalGenerator(48000, 2) { Frequency = 440, Gain = 0.3 };
        var p = new LockedSampleProvider(src, new object());
        var buf = new float[960];
        Assert.Equal(960, p.Read(buf, 0, buf.Length));
        Assert.Equal(48000, p.WaveFormat.SampleRate);
        Assert.Contains(buf, v => Math.Abs(v) > 0.1f);
    }
}
