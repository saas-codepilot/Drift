using System.Windows;
using System.Windows.Media.Imaging;
using MacAerialScreenSaver.Audio;
using NAudio.Wave;
using Xunit;

namespace MacAerialScreenSaver.Tests;

internal static class AudioFixtures
{
    public static float[] Sine(double hz, int sampleRate, int frames, int channels = 2, double amp = 0.5)
    {
        var b = new float[frames * channels];
        for (int i = 0; i < frames; i++)
        {
            float v = (float)(amp * Math.Sin(2 * Math.PI * hz * i / sampleRate));
            for (int c = 0; c < channels; c++) b[i * channels + c] = v;
        }

        return b;
    }

    public static double Rms(float[] b, int from)
    {
        double sum = 0;
        int n = 0;
        for (int i = from; i < b.Length; i++, n++) sum += b[i] * (double)b[i];
        return Math.Sqrt(sum / Math.Max(1, n));
    }

    public static EqSettings Eq(Action<EqSettings>? edit = null)
    {
        var s = new EqSettings { PreventClipping = false };
        edit?.Invoke(s);
        return s;
    }

    public static string Temp() => Path.Combine(Path.GetTempPath(), "drift-audio-" + Guid.NewGuid().ToString("N"));

    public static AudioFrame At(AudioFrame f, long tickMs) => new(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, tickMs);

    public static AudioFrame FrameOf(double hz, double amp = 0.5, int rate = 48000)
    {
        var a = new SpectrumAnalyzer(rate);
        a.Write(Sine(hz, rate, 4096, 1, amp), 4096, 1);
        return a.Latest!;
    }
}

public class FftTests
{
    [Fact]
    public void AnImpulse_HasAFlatSpectrum()
    {
        var re = new float[64];
        var im = new float[64];
        re[0] = 1;
        Fft.Transform(re, im);
        for (int i = 0; i < 64; i++) Assert.Equal(1.0, Math.Sqrt(re[i] * re[i] + im[i] * im[i]), 4);
    }

    [Fact]
    public void ASine_PeaksInItsOwnBin_WithTheRightAmplitude()
    {
        const int n = 1024;
        var re = new float[n];
        var im = new float[n];
        for (int i = 0; i < n; i++) re[i] = (float)Math.Sin(2 * Math.PI * 16 * i / n); // exactly 16 cycles
        Fft.Transform(re, im);
        int peak = Enumerable.Range(0, n / 2).OrderByDescending(i => re[i] * re[i] + im[i] * im[i]).First();
        Assert.Equal(16, peak);
        Assert.Equal(n / 2.0, Math.Sqrt(re[16] * re[16] + im[16] * im[16]), 1);
    }

    [Fact]
    public void ALengthThatIsNotAPowerOfTwo_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => Fft.Transform(new float[100], new float[100]));
        Assert.Throws<ArgumentException>(() => Fft.Transform(new float[64], new float[32]));
        Assert.True(Fft.IsPowerOfTwo(2048));
        Assert.False(Fft.IsPowerOfTwo(1000));
    }
}

public class SpectrumAnalyzerTests
{
    [Theory]
    [InlineData(440, 48000)]
    [InlineData(1000, 48000)]
    [InlineData(5000, 44100)]
    [InlineData(12000, 48000)]
    public void ASine_ShowsUpAtItsFrequency_WithItsAmplitude(double hz, int rate)
    {
        AudioFrame f = AudioFixtures.FrameOf(hz, 0.5, rate);
        int peak = Enumerable.Range(0, f.Spectrum.Length).OrderByDescending(i => f.Spectrum[i]).First();
        double found = peak * rate / (double)SpectrumAnalyzer.FftSize;
        Assert.InRange(found, hz - rate / 2048.0, hz + rate / 2048.0);
        Assert.InRange(f.Spectrum[peak], 0.4, 0.55); // a 0.5 sine reads about 0.5 (Hann window leakage between bins keeps it close)
        Assert.Equal(1024, f.Spectrum.Length);
        Assert.Equal(SpectrumAnalyzer.WaveformPoints, f.Waveform.Length);
        Assert.InRange(f.Rms, 0.3, 0.4); // 0.5 / sqrt(2)
    }

    [Fact]
    public void Silence_GivesAnEmptySpectrum()
    {
        var a = new SpectrumAnalyzer(48000);
        a.Write(new float[4096], 4096, 1);
        Assert.All(a.Latest!.Spectrum, v => Assert.True(v < 1e-6));
    }

    [Fact]
    public void NothingIsPublished_UntilEnoughSoundHasArrived()
    {
        var a = new SpectrumAnalyzer(48000);
        a.Write(new float[1000], 1000, 1);
        Assert.Null(a.Latest);
        a.Write(new float[1200], 1200, 1);
        Assert.NotNull(a.Latest);
    }

    [Fact]
    public void Channels_AreMixedToMono()
    {
        var a = new SpectrumAnalyzer(48000);
        float[] stereo = AudioFixtures.Sine(1000, 48000, 4096, 2, 0.5);
        for (int i = 1; i < stereo.Length; i += 2) stereo[i] = -stereo[i]; // opposite phase: the mix cancels
        a.Write(stereo, stereo.Length, 2);
        Assert.True(a.Latest!.Spectrum.Max() < 0.01);
    }
}

public class BandMapperTests
{
    private static VisualizerSettings S() => new() { Smoothing = 0.3 };

    private static BandMapper Settle(AudioFrame? frame, VisualizerSettings s, int bands = 64, int frames = 60)
    {
        var m = new BandMapper(bands);
        long now = Environment.TickCount64;
        for (int i = 0; i < frames; i++) m.Update(frame is null ? null : AudioFixtures.At(frame, now + i * 16), s, 1 / 60.0, now + i * 16);
        return m;
    }

    [Fact]
    public void TheBandEdges_AreLogSpacedBetweenTheChosenRange()
    {
        VisualizerSettings s = S();
        s.MinHz = 40;
        s.MaxHz = 12000;
        BandMapper m = Settle(AudioFixtures.FrameOf(1000), s);
        Assert.Equal(40, m.EdgeHz(0), 3);
        Assert.Equal(12000, m.EdgeHz(m.Count), 0);
        for (int i = 1; i <= m.Count; i++) Assert.True(m.EdgeHz(i) > m.EdgeHz(i - 1));
    }

    [Fact]
    public void ASine_LightsTheBandThatHoldsIt()
    {
        BandMapper m = Settle(AudioFixtures.FrameOf(1000), S());
        int top = Enumerable.Range(0, m.Count).OrderByDescending(i => m.Bands[i]).First();
        Assert.True(m.EdgeHz(top) <= 1050 && m.EdgeHz(top + 1) >= 950, $"band {top}: {m.EdgeHz(top):0}-{m.EdgeHz(top + 1):0} Hz");
        Assert.True(m.Bands[top] > 0.6);
        Assert.True(m.Bands[0] < m.Bands[top] * 0.5);
    }

    [Fact]
    public void Sensitivity_RaisesTheBars()
    {
        AudioFrame f = AudioFixtures.FrameOf(1000, 0.05);
        VisualizerSettings low = S(), high = S();
        low.Sensitivity = 0.5;
        high.Sensitivity = 3;
        Assert.True(Settle(f, high).Level > Settle(f, low).Level);
    }

    [Fact]
    public void TheFrequencyRange_LimitsWhatIsShown()
    {
        VisualizerSettings s = S();
        s.MinHz = 2000;
        s.MaxHz = 16000;
        BandMapper m = Settle(AudioFixtures.FrameOf(100), s);
        Assert.True(m.Bands.Max() < 0.35); // a 100 Hz tone is outside 2-16 kHz
    }

    [Fact]
    public void HighSmoothing_LetsTheBarsFallMoreSlowly()
    {
        AudioFrame loud = AudioFixtures.FrameOf(1000), quiet = new SpectrumAnalyzer(48000).Latest ?? AudioFixtures.FrameOf(1000, 0.0001);
        float Fall(double smoothing)
        {
            var s = S();
            s.Smoothing = smoothing;
            BandMapper m = Settle(loud, s);
            long now = Environment.TickCount64;
            for (int i = 0; i < 6; i++) m.Update(quiet, s, 1 / 60.0, now + 2000 + i * 16);
            return m.Bands.Max();
        }

        Assert.True(Fall(0.9) > Fall(0.1));
    }

    [Fact]
    public void WithoutFreshAudio_ThePictureSettlesToZero()
    {
        var m = Settle(AudioFixtures.FrameOf(1000), S());
        Assert.True(m.Level > 0.01);
        long later = Environment.TickCount64 + 5000;
        for (int i = 0; i < 300; i++) m.Update(null, S(), 1 / 60.0, later + i * 16);
        Assert.True(m.Level < 0.01);
        Assert.True(m.Beat < 0.01);
    }

    [Fact]
    public void ABassBurst_IsABeat_ThatFadesAway()
    {
        var m = new BandMapper(64);
        long now = Environment.TickCount64;
        for (int i = 0; i < 30; i++) m.Update(AudioFixtures.At(AudioFixtures.FrameOf(2000, 0.001), now + i * 16), S(), 1 / 60.0, now + i * 16);
        Assert.True(m.Beat < 0.1);
        AudioFrame kick = AudioFixtures.FrameOf(80, 0.8);
        m.Update(AudioFixtures.At(kick, now + 600), S(), 1 / 60.0, now + 600);
        Assert.True(m.Beat > 0.9);
        for (int i = 1; i <= 30; i++) m.Update(AudioFixtures.At(kick, now + 600 + i * 16), S(), 1 / 60.0, now + 600 + i * 16);
        Assert.True(m.Beat < 0.5);
    }
}

public class EqualizerProcessingTests
{
    private const int Rate = 48000;

    private static double GainDbAt(EqSettings s, double hz)
    {
        var eq = new EqEngine();
        eq.Configure(s);
        float[] x = AudioFixtures.Sine(hz, Rate, Rate, 2, 0.1);
        float[] y = (float[])x.Clone();
        eq.Process(y, 0, y.Length, 2, Rate);
        return 20 * Math.Log10(AudioFixtures.Rms(y, Rate) / AudioFixtures.Rms(x, Rate)); // the second half: the filters have settled
    }

    [Theory]
    [InlineData(0, 6.0)]
    [InlineData(3, -6.0)]
    [InlineData(5, 9.0)]
    [InlineData(7, -4.0)]
    [InlineData(9, 6.0)]
    public void ABand_ChangesTheLevelAtItsCentreFrequency_ByItsGain(int band, double gain)
    {
        EqSettings s = AudioFixtures.Eq(x => x.Bands[band] = gain);
        Assert.Equal(gain, GainDbAt(s, EqBands.Frequencies[band]), 0.3);
    }

    [Fact]
    public void ABand_LeavesFarAwayFrequenciesAlone()
    {
        EqSettings s = AudioFixtures.Eq(x => x.Bands[5] = 12); // +12 dB at 1 kHz
        Assert.InRange(GainDbAt(s, 60), -0.8, 0.8);
        Assert.InRange(GainDbAt(s, 15000), -0.8, 0.8);
    }

    [Fact]
    public void TheEqualizer_IsTransparent_WhenOffOrFlat()
    {
        float[] x = AudioFixtures.Sine(500, Rate, 4000);
        var off = new EqEngine();
        off.Configure(AudioFixtures.Eq(s => { s.Enabled = false; s.Bands[3] = 12; s.PreampDb = 6; }));
        float[] a = (float[])x.Clone();
        off.Process(a, 0, a.Length, 2, Rate);
        Assert.Equal(x, a); // exactly the same samples

        var flat = new EqEngine();
        flat.Configure(AudioFixtures.Eq());
        float[] b = (float[])x.Clone();
        flat.Process(b, 0, b.Length, 2, Rate);
        Assert.Equal(x, b);
    }

    [Fact]
    public void ThePreamp_ScalesTheLevel()
    {
        Assert.Equal(-6.0, GainDbAt(AudioFixtures.Eq(s => s.PreampDb = -6), 1000), 0.05);
        Assert.Equal(6.0, GainDbAt(AudioFixtures.Eq(s => s.PreampDb = 6), 1000), 0.05);
    }

    [Fact]
    public void PreventClipping_LowersTheVolumeByTheBiggestBoost()
    {
        EqSettings s = AudioFixtures.Eq(x => { x.PreventClipping = true; x.Bands[5] = 9; });
        Assert.Equal(-9.0, EqEngine.EffectivePreampDb(s), 0.001);
        Assert.Equal(0.0, GainDbAt(s, 1000), 0.3); // +9 dB band and -9 dB headroom: net unchanged at the peak
        s.Bands[5] = -6;
        Assert.Equal(0.0, EqEngine.EffectivePreampDb(s), 0.001); // cuts need no headroom
    }

    [Fact]
    public void TheOutput_NeverExceedsFullScale()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq(s => s.PreampDb = 12));
        float[] x = AudioFixtures.Sine(1000, Rate, 4800, 2, 0.95);
        eq.Process(x, 0, x.Length, 2, Rate);
        Assert.True(x.Max() <= 1f && x.Min() >= -1f);
    }

    [Fact]
    public void Chunks_GiveTheSameSoundAsOneBlock()
    {
        EqSettings s = AudioFixtures.Eq(x => { x.Bands[2] = 6; x.Bands[8] = -5; });
        float[] whole = AudioFixtures.Sine(300, Rate, 9600);
        float[] parts = (float[])whole.Clone();
        var a = new EqEngine();
        a.Configure(s);
        a.Process(whole, 0, whole.Length, 2, Rate);
        var b = new EqEngine();
        b.Configure(s);
        for (int at = 0; at < parts.Length; at += 1000) b.Process(parts, at, Math.Min(1000, parts.Length - at), 2, Rate);
        for (int i = 0; i < whole.Length; i++) Assert.Equal(whole[i], parts[i], 5);
    }

    [Fact]
    public void TheChannels_AreFilteredIndependently()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq(s => s.Bands[5] = 10));
        var buf = new float[2 * Rate];
        for (int i = 0; i < Rate; i++) buf[i * 2] = (float)(0.1 * Math.Sin(2 * Math.PI * 1000 * i / Rate)); // left only
        eq.Process(buf, 0, buf.Length, 2, Rate);
        Assert.True(buf.Where((_, i) => i % 2 == 1).All(v => v == 0f));
        Assert.True(buf.Where((_, i) => i % 2 == 0).Max() > 0.2f);
    }

    [Fact]
    public void ItWorksAtOtherSampleRates_AndSkipsBandsAboveNyquist()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq(s => { s.Bands[9] = 12; s.Bands[4] = 6; }));
        float[] x = AudioFixtures.Sine(500, 22050, 22050, 2, 0.1);
        eq.Process(x, 0, x.Length, 2, 22050); // 16 kHz is above 0.45 x 22.05 kHz: skipped, no instability
        Assert.True(x.All(v => !float.IsNaN(v) && Math.Abs(v) <= 1));
        Assert.Equal(6.0, 20 * Math.Log10(AudioFixtures.Rms(x, 22050) / AudioFixtures.Rms(AudioFixtures.Sine(500, 22050, 22050, 2, 0.1), 22050)), 0.4);
    }

    [Fact]
    public void TheDisplayedCurve_MatchesTheRealFilters()
    {
        EqSettings s = AudioFixtures.Eq(x => { x.Bands[4] = 7; x.Bands[6] = -5; });
        foreach (double hz in new[] { 100.0, 500, 1500, 2000, 9000 }) Assert.Equal(GainDbAt(s, hz), EqEngine.ResponseDb(s, hz), 0.3);
    }

    [Fact]
    public void TheSampleProvider_RunsAudioThroughTheEqualizer()
    {
        var eq = new EqEngine();
        eq.Configure(AudioFixtures.Eq(s => s.PreampDb = -6));
        var source = new Source(AudioFixtures.Sine(1000, Rate, 4800, 2, 0.4));
        var provider = new EqSampleProvider(source, eq);
        var buf = new float[4800 * 2];
        int n = provider.Read(buf, 0, buf.Length);
        Assert.Equal(buf.Length, n);
        Assert.Equal(0.2, buf.Max(), 0.02); // 0.4 at -6 dB
        Assert.Equal(Rate, provider.WaveFormat.SampleRate);
    }

    private sealed class Source : ISampleProvider
    {
        private readonly float[] _data;
        private int _at;

        public Source(float[] data) => _data = data;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            int n = Math.Min(count, _data.Length - _at);
            Array.Copy(_data, _at, buffer, offset, n);
            _at += n;
            return n;
        }
    }

    [Fact]
    public void PinkNoise_IsQuiet_AndStereo()
    {
        var p = new PinkNoiseProvider(Rate);
        var buf = new float[9600];
        Assert.Equal(buf.Length, p.Read(buf, 0, buf.Length));
        Assert.True(buf.Max() < 0.9f && buf.Max() > 0.01f);
        Assert.Equal(2, p.WaveFormat.Channels);
    }
}

public class EqualizerPresetTests
{
    [Fact]
    public void TheNineBuiltInPresets_Exist_AndAreSafe()
    {
        Assert.Equal(new[] { "Flat", "Bass Boost", "Treble Boost", "Vocal", "Rock", "Pop", "Jazz", "Classical", "Electronic" }, EqPresets.BuiltIn.Select(p => p.Name));
        foreach (EqPreset p in EqPresets.BuiltIn)
        {
            Assert.Equal(EqBands.Count, p.Bands.Length);
            Assert.All(p.Bands, g => Assert.InRange(g, EqBands.MinGain, EqBands.MaxGain));
        }

        Assert.All(EqPresets.BuiltIn[0].Bands, g => Assert.Equal(0, g));
        Assert.True(EqPresets.BuiltIn[1].Bands[0] > 0 && EqPresets.BuiltIn[1].Bands[9] == 0); // bass boost lifts the lows only
        Assert.True(EqPresets.BuiltIn[2].Bands[9] > 0 && EqPresets.BuiltIn[2].Bands[0] == 0);
    }

    [Fact]
    public void TheTenBands_RunFrom31HzTo16kHz()
    {
        Assert.Equal(10, EqBands.Frequencies.Length);
        Assert.Equal(31, EqBands.Frequencies[0]);
        Assert.Equal(16000, EqBands.Frequencies[9]);
        Assert.Equal(10, EqBands.Labels.Length);
    }

    [Fact]
    public void CustomPresets_CanBeCreated_Renamed_Reset_AndDeleted()
    {
        var s = new EqSettings();
        Assert.True(EqPresets.Apply(s, "Rock"));
        s.Bands[0] = 1;
        Assert.True(EqPresets.IsModified(s));
        Assert.Null(EqPresets.SaveCustom(s, "  Night mode "));
        Assert.Equal("Night mode", s.Preset);
        Assert.False(EqPresets.IsModified(s));
        Assert.Equal(1, s.Custom.Count);

        s.Bands[1] = -3;
        Assert.True(EqPresets.IsModified(s));
        EqPresets.Reset(s);
        Assert.Equal(1, s.Bands[0]); // back to how "Night mode" was saved
        Assert.NotEqual(-3, s.Bands[1]);
        Assert.False(EqPresets.IsModified(s));

        Assert.Null(EqPresets.Rename(s, "Night mode", "Late night"));
        Assert.Equal("Late night", s.Preset);
        Assert.Null(EqPresets.Find(s, "Night mode"));
        Assert.NotNull(EqPresets.Find(s, "late NIGHT"));

        EqPresets.Apply(s, "Flat");
        Assert.Null(EqPresets.Delete(s, "Late night"));
        Assert.Empty(s.Custom);
    }

    [Fact]
    public void BadNames_AreRefused_AndBuiltInsAreProtected()
    {
        var s = new EqSettings();
        Assert.NotNull(EqPresets.SaveCustom(s, ""));
        Assert.NotNull(EqPresets.SaveCustom(s, "rock"));
        Assert.NotNull(EqPresets.SaveCustom(s, new string('x', 33)));
        Assert.Null(EqPresets.SaveCustom(s, "Mine"));
        Assert.NotNull(EqPresets.Rename(s, "Rock", "Anything"));
        Assert.NotNull(EqPresets.Delete(s, "Rock"));
        Assert.NotNull(EqPresets.Rename(s, "Mine", "Pop"));
        Assert.Null(EqPresets.SaveCustom(s, "mine")); // same custom name: replaces it
        Assert.Single(s.Custom);
    }

    [Fact]
    public void ResettingAFlatPreset_ZeroesEverything()
    {
        var s = new EqSettings();
        s.Bands[4] = 7;
        s.PreampDb = 3;
        EqPresets.Reset(s);
        Assert.All(s.Bands, g => Assert.Equal(0, g));
        Assert.Equal(0, s.PreampDb);
    }

    [Fact]
    public void TheApoExport_ListsTenFilters_InEqualizerApoSyntax()
    {
        var s = new EqSettings { PreventClipping = false, PreampDb = -3 };
        s.Bands[0] = 4.5;
        s.Bands[9] = -2;
        string text = EqualizerApoExport.Build(s);
        Assert.Contains("Preamp: -3.0 dB", text);
        Assert.Contains("Filter 1: ON PK Fc 31 Hz Gain 4.5 dB Q 1.41", text);
        Assert.Contains("Filter 10: ON PK Fc 16000 Hz Gain -2.0 dB Q 1.41", text);
        Assert.Equal(10, text.Split('\n').Count(l => l.StartsWith("Filter ", StringComparison.Ordinal)));
        Assert.Contains("Include: drift-eq.txt", text);
    }
}

public class AudioStudioSettingsTests
{
    [Fact]
    public void Settings_AreSaved_AndComeBack()
    {
        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var store = new AudioStudioStore(path);
        store.Settings.Equalizer.Enabled = false;
        store.Settings.Equalizer.Bands[2] = 5;
        EqPresets.SaveCustom(store.Settings.Equalizer, "Mine");
        store.Settings.Visualizer.Style = "tunnel";
        store.Settings.Visualizer.Sensitivity = 2.5;
        store.Settings.Visualizer.ShowInIsland = true;
        store.Save();
        var back = new AudioStudioStore(path).Settings;
        Assert.False(back.Equalizer.Enabled);
        Assert.Equal(5, back.Equalizer.Bands[2]);
        Assert.Equal("Mine", back.Equalizer.Custom.Single().Name);
        Assert.Equal("tunnel", back.Visualizer.Style);
        Assert.Equal(2.5, back.Visualizer.Sensitivity);
        Assert.True(back.Visualizer.ShowInIsland);
    }

    [Fact]
    public void BadValues_AreCorrected_AndADamagedFileIsKept()
    {
        var v = new VisualizerSettings { Style = "nonsense", Sensitivity = 99, Smoothing = -1, MinHz = 5, MaxHz = 10, Speed = double.NaN, Fps = 45, SingleColor = "zzz", ColorMode = "x" };
        v.Normalize();
        Assert.Equal("bars", v.Style);
        Assert.Equal(4, v.Sensitivity);
        Assert.Equal(0, v.Smoothing);
        Assert.True(v.MaxHz >= v.MinHz * 2);
        Assert.Equal(1, v.Speed);
        Assert.Equal(30, v.Fps);
        Assert.Equal("#4F7CFF", v.SingleColor);
        Assert.Equal("drift", v.ColorMode);

        var eq = new EqSettings { PreampDb = 50, Bands = new double[] { 99, -99 } };
        eq.Normalize();
        Assert.Equal(12, eq.PreampDb);
        Assert.Equal(10, eq.Bands.Length);
        Assert.Equal(12, eq.Bands[0]);
        Assert.Equal(-12, eq.Bands[1]);

        string dir = AudioFixtures.Temp();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "audio-studio.json");
        File.WriteAllText(path, "{ not json");
        Assert.True(new AudioStudioStore(path).Settings.Equalizer.Enabled);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void CustomPresets_WithBuiltInOrDuplicateNames_AreDropped()
    {
        var eq = new EqSettings();
        eq.Custom.Add(new EqPreset("Rock", 0, new double[10]));
        eq.Custom.Add(new EqPreset("A", 0, new double[10]));
        eq.Custom.Add(new EqPreset("a", 0, new double[10]));
        eq.Custom.Add(new EqPreset("", 0, new double[10]));
        eq.Normalize();
        Assert.Equal(new[] { "A" }, eq.Custom.Select(p => p.Name));
    }

    [Fact]
    public void TheStudio_AppliesEditsToTheEngine_AndSaves()
    {
        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        studio.Settings.Equalizer.PreampDb = -6;
        studio.Edited();
        Assert.Equal(-6, studio.Eq.Settings.PreampDb);
        studio.SaveNow();
        Assert.Equal(-6, new AudioStudioStore(path).Settings.Equalizer.PreampDb);
    }
}

public class AudioAnalysisServiceTests
{
    private sealed class FakeCapture : ILoopbackCapture
    {
        public int SampleRate => 48000;
        public int Channels => 2;
        public bool Started, Disposed;
        public event Action<float[], int>? Samples;
        public event Action<Exception?>? Stopped;
        public void Start() => Started = true;
        public void Stop() { }
        public void Dispose() => Disposed = true;
        public void Emit(float[] data) => Samples?.Invoke(data, data.Length);
        public void End() => Stopped?.Invoke(null);
    }

    [Fact]
    public void ItListensOnlyWhileSomeoneIsWatching_AndProducesFrames()
    {
        var caps = new List<FakeCapture>();
        var svc = new AudioAnalysisService(() => { var c = new FakeCapture(); caps.Add(c); return c; });
        Assert.False(svc.Running);
        Assert.Empty(caps);
        IDisposable a = svc.Acquire(), b = svc.Acquire();
        Assert.True(svc.Running);
        Assert.Single(caps);
        caps[0].Emit(AudioFixtures.Sine(1000, 48000, 4096, 2));
        Assert.NotNull(svc.Latest);
        a.Dispose();
        Assert.True(svc.Running);
        a.Dispose(); // a second dispose changes nothing
        Assert.Equal(1, svc.Leases);
        b.Dispose();
        Assert.False(svc.Running);
        Assert.True(caps[0].Disposed);
    }

    [Fact]
    public void ANoDeviceError_IsReported_NotThrown()
    {
        var svc = new AudioAnalysisService(() => throw new InvalidOperationException("no playback device"), TimeSpan.FromHours(1));
        using IDisposable lease = svc.Acquire();
        Assert.False(svc.Running);
        Assert.Contains("no playback device", svc.Problem);
    }

    [Fact]
    public async Task WhenTheDeviceEnds_ItListensAgain()
    {
        var caps = new List<FakeCapture>();
        var svc = new AudioAnalysisService(() => { var c = new FakeCapture(); caps.Add(c); return c; }, TimeSpan.FromMilliseconds(20));
        using IDisposable lease = svc.Acquire();
        caps[0].End();
        for (int i = 0; i < 100 && caps.Count < 2; i++) await Task.Delay(30);
        Assert.Equal(2, caps.Count);
        Assert.True(svc.Running);
    }
}

public class VisualizerRenderingTests
{
    private static int Lit(BitmapSource bmp)
    {
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        int lit = 0;
        for (int i = 0; i < px.Length; i += 4) if (px[i] > 40 || px[i + 1] > 40 || px[i + 2] > 40) lit++;
        return lit;
    }

    [Fact]
    public void EveryStyle_DrawsSomething_ForLoudAndForQuietAudio()
    {
        DynamicFixtures.Sta(() =>
        {
            foreach ((string key, string label) in VisualizerSettings.Styles)
            {
                foreach (bool power in new[] { false, true })
                {
                    var s = new VisualizerSettings { Style = key, PowerSaver = power, ArtworkColors = false, BeatReaction = 1 };
                    var v = new VisualizerControl { Settings = s, AutoCapture = false };
                    v.FrameSource = () => Fresh(AudioFixtures.FrameOf(300, 0.6));
                    for (int i = 0; i < 90; i++) v.Tick(1 / 60.0);
                    BitmapSource bmp = v.Snapshot(480, 270);
                    Assert.True(Lit(bmp) > 200, $"{label} (power saver {power}) drew almost nothing: {Lit(bmp)} lit pixels");
                }
            }
        });
    }

    private static AudioFrame Fresh(AudioFrame f) => new(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, Environment.TickCount64);

    [Fact]
    public void AllStyles_SurviveSilenceAndTinySizes()
    {
        DynamicFixtures.Sta(() =>
        {
            foreach ((string key, string _) in VisualizerSettings.Styles)
            {
                var v = new VisualizerControl { Settings = new VisualizerSettings { Style = key }, AutoCapture = false, FrameSource = () => null };
                for (int i = 0; i < 10; i++) v.Tick(1 / 60.0);
                v.Snapshot(480, 270);
                v.Snapshot(6, 6);
                v.Snapshot(1, 1);
            }
        });
    }

    [Fact]
    public void TheColourModes_GiveDifferentColours_AndArtworkIsMatched()
    {
        var drift = VisualizerPalette.Create(new VisualizerSettings { ColorMode = "drift", ArtworkColors = false });
        var rainbow = VisualizerPalette.Create(new VisualizerSettings { ColorMode = "spectrum", ArtworkColors = false });
        var single = VisualizerPalette.Create(new VisualizerSettings { ColorMode = "single", SingleColor = "#FF0000", ArtworkColors = false });
        Assert.NotEqual(drift.At(0), drift.At(1));
        Assert.NotEqual(rainbow.At(0.1), rainbow.At(0.6));
        Assert.True(single.At(0).R > 200 && single.At(0).G < 30);
        var art = VisualizerPalette.Create(new VisualizerSettings { ArtworkColors = true }, System.Windows.Media.Colors.OrangeRed, System.Windows.Media.Colors.Gold);
        Assert.Equal(System.Windows.Media.Colors.OrangeRed, art.At(0));
        Assert.Equal(System.Windows.Media.Colors.Gold, art.At(1));
        var off = VisualizerPalette.Create(new VisualizerSettings { ArtworkColors = false }, System.Windows.Media.Colors.OrangeRed, System.Windows.Media.Colors.Gold);
        Assert.NotEqual(System.Windows.Media.Colors.OrangeRed, off.At(0));
        var dark = VisualizerPalette.Create(new VisualizerSettings { ArtworkColors = true }, System.Windows.Media.Colors.Black, System.Windows.Media.Colors.Black);
        Assert.True(dark.At(0).R > 40); // near-black artwork is lifted so the picture stays visible
    }

    [Fact]
    public void ThePowerSaver_UsesFewerBands_AndTheMiniUsesFewerStill()
    {
        DynamicFixtures.Sta(() =>
        {
            var full = new VisualizerControl { Settings = new VisualizerSettings(), AutoCapture = false, FrameSource = () => null };
            var saver = new VisualizerControl { Settings = new VisualizerSettings { PowerSaver = true }, AutoCapture = false, FrameSource = () => null };
            var mini = new VisualizerControl(true) { Settings = new VisualizerSettings(), AutoCapture = false, FrameSource = () => null };
            full.Tick(0.016);
            saver.Tick(0.016);
            mini.Tick(0.016);
            Assert.True(full.Mapper.Count > saver.Mapper.Count && saver.Mapper.Count > mini.Mapper.Count);
        });
    }

    [Fact]
    public void ADetachedVisualizer_DoesNotListenToAnything()
    {
        DynamicFixtures.Sta(() =>
        {
            var svc = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "a.json")), new AudioAnalysisService(() => throw new InvalidOperationException("must not be asked")));
            var v = new VisualizerControl();
            Assert.False(v.IsActive);
            Assert.Equal(0, svc.Analysis.Leases);
        });
    }
}

public class AudioStudioViewTests
{
    [Fact]
    public void TheView_BuildsAndShowsTheSavedSettings()
    {
        DynamicFixtures.Sta(() =>
        {
            string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
            var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            studio.Settings.Equalizer.Bands[3] = 4;
            EqPresets.Apply(studio.Settings.Equalizer, "Rock");
            studio.Settings.Equalizer.Bands[3] = 4;
            studio.Settings.Visualizer.Style = "aurora";
            var view = new AudioStudioView(studio);
            view.Measure(new Size(1100, 900));
            Assert.Equal(10, view.Bands.Count);
            Assert.Equal(4, view.Bands[3].Value);
            Assert.Equal("Rock", view.PresetBox.SelectedItem);
            Assert.Equal(9, view.PresetBox.Items.Count);
            Assert.Equal(8, view.StyleBox.Items.Count);
            Assert.Equal(5, view.StyleBox.SelectedIndex);
            Assert.True(view.EnabledBox.IsChecked);
        });
    }

    [Fact]
    public void MovingASlider_ChangesTheEngine_AndIsSaved()
    {
        DynamicFixtures.Sta(() =>
        {
            string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
            var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var view = new AudioStudioView(studio);
            view.Bands[5].Value = 6;
            view.PreampSlider.Value = -3;
            Assert.Equal(6, studio.Eq.Settings.Bands[5]);
            Assert.Equal(-3, studio.Eq.Settings.PreampDb);
            view.EnabledBox.IsChecked = false;
            view.EnabledBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.False(studio.Eq.Settings.Enabled);
            studio.SaveNow();
            Assert.Equal(6, new AudioStudioStore(path).Settings.Equalizer.Bands[5]);
        });
    }

    [Fact]
    public void ChoosingAPreset_LoadsItsSliders_AndMyPresetsAppearInTheList()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var view = new AudioStudioView(studio);
            view.PresetBox.SelectedItem = "Bass Boost";
            Assert.Equal(6, view.Bands[0].Value);
            Assert.Equal(6, studio.Eq.Settings.Bands[0]);
            view.SaveAsNewForTest("Deep");
            Assert.Equal(10, view.PresetBox.Items.Count);
            Assert.Equal("Deep", view.PresetBox.SelectedItem);
            view.PresetBox.SelectedItem = "Flat";
            Assert.Equal(0, view.Bands[0].Value);
            view.PresetBox.SelectedItem = "Deep";
            Assert.Equal(6, view.Bands[0].Value);
        });
    }
}
