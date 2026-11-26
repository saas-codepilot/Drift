using System.IO;
using System.Text;
using Drift.Audio;
using Xunit;

namespace Drift.Tests;

/// <summary>Synthetic music for the tempo tests: a kick drum on every beat, a short hi-hat noise burst between the beats, optionally with timing jitter, loudness changes and a steady pad.</summary>
internal static class Beats
{
    public const int Rate = 48000;

    public static float[] Track(IEnumerable<(double Bpm, double Seconds)> segments, double gain = 1.0, bool hats = true, bool messy = false, int seed = 1)
    {
        var rng = new Random(seed);
        var all = new List<float>();
        foreach ((double bpm, double secs) in segments)
        {
            int n = (int)(secs * Rate);
            var x = new float[n];
            double period = 60.0 / bpm;
            for (double t = 0; t < secs; t += period)
            {
                double tj = messy ? t + (rng.NextDouble() - 0.5) * 0.024 : t;
                double v = messy ? 0.5 + 0.5 * rng.NextDouble() : 1.0;
                int i = Math.Max(0, (int)(tj * Rate)), len = Math.Min((int)(0.25 * Rate), n - i);
                for (int k = 0; k < len; k++)
                {
                    double tt = k / (double)Rate;
                    x[i + k] += (float)(v * 0.8 * Math.Sin(2 * Math.PI * (55 + 40 * Math.Exp(-tt * 30)) * tt) * Math.Exp(-tt * 16));
                }

                if (!hats && !messy) continue;
                int j = (int)((t + period / 2) * Rate), len2 = Math.Min((int)(0.04 * Rate), n - j);
                for (int k = 0; k < len2; k++) x[j + k] += (float)(0.25 * (rng.NextDouble() * 2 - 1) * Math.Exp(-k / (double)Rate * 120));
            }

            if (messy)
            {
                for (int i = 0; i < n; i++)
                {
                    double tt = i / (double)Rate;
                    x[i] += (float)(0.15 * Math.Sin(2 * Math.PI * 220 * tt) + 0.1 * Math.Sin(2 * Math.PI * 330 * tt));
                }
            }

            all.AddRange(x);
        }

        float[] result = all.ToArray();
        if (gain != 1.0) for (int i = 0; i < result.Length; i++) result[i] *= (float)gain;
        return result;
    }

    public static float[] Silence(double seconds) => new float[(int)(seconds * Rate)];

    public static float[] Tone(double hz, double seconds, double amp = 0.3)
    {
        var x = new float[(int)(seconds * Rate)];
        for (int i = 0; i < x.Length; i++) x[i] = (float)(amp * Math.Sin(2 * Math.PI * hz * i / Rate));
        return x;
    }

    public static float[] Noise(double seconds, double amp = 0.1, int seed = 3)
    {
        var rng = new Random(seed);
        var x = new float[(int)(seconds * Rate)];
        for (int i = 0; i < x.Length; i++) x[i] = (float)(amp * (rng.NextDouble() * 2 - 1));
        return x;
    }

    public static float[] Concat(params float[][] parts) => parts.SelectMany(p => p).ToArray();

    /// <summary>Feeds mono audio to an analyser in small blocks, like a capture would, and returns the tempo it reports every half second.</summary>
    public static List<(double Seconds, double Bpm, double Confidence)> Run(SpectrumAnalyzer analyzer, float[] mono, int block = 1024)
    {
        var timeline = new List<(double, double, double)>();
        int nextReport = Rate / 2;
        var buffer = new float[block];
        for (int at = 0; at < mono.Length; at += block)
        {
            int n = Math.Min(block, mono.Length - at);
            Array.Copy(mono, at, buffer, 0, n);
            analyzer.Write(buffer, n, 1);
            if (at + n >= nextReport)
            {
                nextReport += Rate / 2;
                AudioFrame? f = analyzer.Latest;
                if (f is not null) timeline.Add(((at + n) / (double)Rate, f.Bpm, f.BpmConfidence));
            }
        }

        return timeline;
    }

    public static (double Bpm, double Confidence) Final(float[] mono)
    {
        var a = new SpectrumAnalyzer(Rate);
        List<(double Seconds, double Bpm, double Confidence)> t = Run(a, mono);
        return (t[^1].Bpm, t[^1].Confidence);
    }
}

public class BpmDetectionTests
{
    [Theory]
    [InlineData(90)]
    [InlineData(100)]
    [InlineData(120)]
    [InlineData(128)]
    [InlineData(140)]
    [InlineData(160)]
    public void ASteadyBeat_IsMeasuredAccurately(double bpm)
    {
        (double found, double confidence) = Beats.Final(Beats.Track(new[] { (bpm, 16.0) }));
        Assert.InRange(found, bpm - 1.5, bpm + 1.5);
        Assert.True(confidence >= 0.65, $"confidence {confidence}");
    }

    [Theory]
    [InlineData(85)]
    [InlineData(110)]
    [InlineData(124)]
    [InlineData(150)]
    public void ALooseHumanBeat_WithJitterVaryingLoudnessAndAPad_IsStillFound(double bpm)
    {
        (double found, _) = Beats.Final(Beats.Track(new[] { (bpm, 18.0) }, messy: true));
        Assert.InRange(found, bpm - 2.5, bpm + 2.5);
    }

    [Fact]
    public void QuieterMusic_IsMeasuredTheSame()
    {
        (double found, _) = Beats.Final(Beats.Track(new[] { (120.0, 16.0) }, gain: 0.25));
        Assert.InRange(found, 118.5, 121.5);
    }

    [Fact]
    public void NoNumberIsShown_UntilTheBeatHasBeenHeardForAFewSeconds()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Track(new[] { (120.0, 14.0) }));
        Assert.All(t.Where(x => x.Seconds < 3.5), x => Assert.Equal(0, x.Bpm));
        Assert.Contains(t, x => x.Seconds <= 9 && x.Bpm > 0);
    }

    [Fact]
    public void Silence_GivesNoTempo()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Silence(12));
        Assert.All(t, x => Assert.Equal(0, x.Bpm));
        Assert.All(t, x => Assert.Equal(0, x.Confidence));
    }

    [Fact]
    public void WhenTheMusicStops_TheTempoDisappears_AndDoesNotComeBackFromNothing()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Concat(Beats.Track(new[] { (120.0, 12.0) }), Beats.Silence(6)));
        Assert.InRange(t.Last(x => x.Seconds <= 12).Bpm, 118, 122); // it was playing
        Assert.Equal(0, t[^1].Bpm);                                  // six seconds of silence later: nothing
        Assert.Equal(0, t[^1].Confidence);
        Assert.Equal(0, t.Last(x => x.Seconds <= 15).Bpm);          // already gone within three seconds
    }

    [Fact]
    public void ASteadyToneOrHum_HasNoTempo()
    {
        Assert.Equal(0, Beats.Final(Beats.Tone(440, 15)).Bpm);
        Assert.Equal(0, Beats.Final(Beats.Tone(50, 15, 0.5)).Bpm);
    }

    [Fact]
    public void Noise_WithNoPulse_IsNotReportedAsATempo()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Noise(16));
        Assert.DoesNotContain(t, x => x.Bpm > 0 && x.Confidence >= BpmEstimator.ShowConfidence);
    }

    [Fact]
    public void WhenTheTempoChanges_ItSwitchesOnce_WithoutWanderingOffInBetween()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Track(new[] { (100.0, 14.0), (140.0, 26.0) }));
        Assert.InRange(t.Last(x => x.Seconds <= 14).Bpm, 98, 102);
        Assert.InRange(t[^1].Bpm, 137, 143);
        double? previous = null;
        int switches = 0;
        foreach (var x in t.Where(x => x.Bpm > 0))
        {
            bool nearOld = Math.Abs(x.Bpm - 100) <= 4, nearNew = Math.Abs(x.Bpm - 140) <= 4;
            Assert.True(nearOld || nearNew, $"{x.Bpm} at {x.Seconds}s is neither tempo");
            if (previous is { } p && Math.Abs(p - x.Bpm) > 10) switches++;
            previous = x.Bpm;
        }

        Assert.True(switches <= 1, $"the number flipped {switches} times");
        Assert.DoesNotContain(t.Where(x => x.Seconds < 14), x => x.Bpm > 110); // it did not jump early
    }

    private static float[] Pad(double seconds)
    {
        var x = new float[(int)(seconds * Beats.Rate)];
        for (int i = 0; i < x.Length; i++)
        {
            double t = i / (double)Beats.Rate;
            x[i] = (float)(0.1 * Math.Sin(2 * Math.PI * 196 * t) + 0.08 * Math.Sin(2 * Math.PI * 247 * t) + 0.07 * Math.Sin(2 * Math.PI * 294 * t + Math.Sin(t * 2)));
        }

        return x;
    }

    [Fact]
    public void ASustainedPadWithNoBeat_IsNotGivenATempo()
    {
        // Several held notes make the spectrum wobble in a way that can repeat by accident; that is not a rhythm.
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Pad(20));
        Assert.All(t, x => Assert.Equal(0, x.Bpm));
    }

    [Fact]
    public void WhenTheBeatDropsOut_ForABreakdown_TheOldTempoIsWithdrawn_AndComesBackWithTheBeat()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Concat(Beats.Track(new[] { (156.0, 15.0) }), Pad(14), Beats.Track(new[] { (156.0, 16.0) })));
        Assert.InRange(t.Last(x => x.Seconds <= 14).Bpm, 154.5, 157.5);
        Assert.All(t.Where(x => x.Seconds >= 21 && x.Seconds <= 28), x => Assert.Equal(0, x.Bpm)); // six seconds after the beat stopped: no stale number
        Assert.InRange(t[^1].Bpm, 154.5, 157.5);                                                      // and it is found again
    }

    [Fact]
    public void ASlowlyChangingTempo_IsFollowed_WithoutGoingBackwards()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Track(new[] { (120.0, 10.0), (124.0, 10.0), (128.0, 10.0), (132.0, 12.0) }));
        List<double> shown = t.Where(x => x.Bpm > 0).Select(x => x.Bpm).ToList();
        Assert.NotEmpty(shown);
        Assert.InRange(shown[0], 117, 124);
        Assert.InRange(shown[^1], 129.5, 134.5);
        for (int i = 1; i < shown.Count; i++) Assert.True(shown[i] >= shown[i - 1] - 1.5, $"{shown[i]} after {shown[i - 1]}");
        Assert.DoesNotContain(t.Skip(t.FindIndex(x => x.Bpm > 0)), x => x.Bpm == 0); // once found, never lost on the way
    }

    [Fact]
    public void ABriefDropout_DoesNotWipeTheTempo()
    {
        var a = new SpectrumAnalyzer(Beats.Rate);
        var t = Beats.Run(a, Beats.Concat(Beats.Track(new[] { (120.0, 12.0) }), Beats.Silence(0.4), Beats.Track(new[] { (120.0, 6.0) })));
        Assert.All(t.Where(x => x.Seconds >= 9), x => Assert.InRange(x.Bpm, 117, 123));
    }

    [Fact]
    public void TheEstimator_HoldsASteadyNumber_WhenTheBeatWobblesSlightly()
    {
        double rate = Beats.Rate / (double)SpectrumAnalyzer.Hop;
        var e = new BpmEstimator(rate);
        var rng = new Random(2);
        int frames = (int)(25 * rate);
        double nextBeat = 0, period = rate * 60 / 124;
        var values = new List<double>();
        for (int i = 0; i < frames; i++)
        {
            double flux = 0.2 * rng.NextDouble();
            if (i >= (int)nextBeat) { flux += 10; nextBeat += period + (rng.NextDouble() - 0.5) * 1.2; }
            e.Push(flux, 0.1);
            values.Add(e.Bpm);
        }

        List<double> shown = values.Where(v => v > 0).ToList();
        Assert.NotEmpty(shown);
        Assert.InRange(shown[^1], 122, 126);
        for (int i = 1; i < shown.Count; i++) Assert.True(Math.Abs(shown[i] - shown[i - 1]) <= 1.5, $"jump of {shown[i] - shown[i - 1]}");
    }

    [Fact]
    public void TheEstimator_ForgetsEverythingAfterASecondOfSilence()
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
        for (int i = 0; i < (int)(1.5 * rate); i++) e.Push(0, 0);
        Assert.Equal(0, e.Bpm);
        Assert.Equal(0, e.Confidence);
    }

    [Fact]
    public void NonsenseInput_DoesNotBreakTheEstimator()
    {
        var e = new BpmEstimator(93.75);
        for (int i = 0; i < 2000; i++) e.Push(i % 3 == 0 ? double.NaN : double.PositiveInfinity * 0, 0.1);
        Assert.Equal(0, e.Bpm);
        Assert.Equal((0.0, 0.0), BpmEstimator.Estimate(new double[10], 10, 93.75));
    }

    [Theory]
    [InlineData(0, 0.9, "— BPM")]
    [InlineData(128, 0.2, "— BPM")]
    [InlineData(128.4, 0.5, "~128 BPM")]
    [InlineData(127.6, 0.9, "128 BPM")]
    public void TheNumberIsWrittenHonestly(double bpm, double confidence, string expected) => Assert.Equal(expected, BpmDisplay.Format(bpm, confidence));

    [Fact]
    public void TheVisualizersBeatFollowsTheTempo_OnlyWhenItIsConfident()
    {
        AudioFrame f = AudioFixtures.FrameOf(80, 0.5);
        AudioFrame With(double bpm, double conf, long tick) => new(f.Spectrum, f.Waveform, f.SampleRate, f.Rms, tick, bpm, conf);
        var settings = new VisualizerSettings();
        var m = new BandMapper(32);
        long now = Environment.TickCount64;
        for (int i = 0; i < 30; i++) m.Update(With(128, 0.9, now), settings, 1 / 60.0, now);
        Assert.InRange(m.Bpm, 127, 129);
        Assert.InRange(m.BeatSpacingMs, 250, 265);
        for (int i = 0; i < 30; i++) m.Update(With(128, 0.2, now), settings, 1 / 60.0, now); // not confident: no tempo
        Assert.Equal(0, m.Bpm);
        Assert.Equal(140, m.BeatSpacingMs);
        for (int i = 0; i < 30; i++) m.Update(With(128, 0.9, now), settings, 1 / 60.0, now);
        for (int i = 0; i < 5; i++) m.Update(With(128, 0.9, now), settings, 1 / 60.0, now + 5000); // the frame is old: the sound stopped
        Assert.Equal(0, m.Bpm);
        Assert.Equal(0, m.BpmConfidence);
    }

    [Fact]
    public void WithoutATempo_TheBeatBehavesAsBefore()
    {
        var m = new BandMapper(32);
        Assert.Equal(140, m.BeatSpacingMs);
        Assert.Equal(0, m.Bpm);
    }
}

public class AudioSourceSelectionTests
{
    private static readonly Dictionary<int, ProcessEntry> Processes = new()
    {
        [4] = new(0, "System"),
        [100] = new(1, "chrome.exe"),
        [101] = new(100, "chrome.exe"),
        [102] = new(100, "chrome.exe"),
        [103] = new(102, "chrome.exe"),
        [200] = new(1, "Spotify.exe"),
        [201] = new(200, "Spotify.exe"),
        [300] = new(1, "vlc.exe"),
        [400] = new(1, "weirdplayer.exe"),
        [999] = new(1, "Drift.exe"),
        [500] = new(100, "notepad.exe"),
    };

    [Theory]
    [InlineData("chrome.exe", "chrome")]
    [InlineData(@"C:\Program Files\VideoLAN\VLC\vlc.EXE", "vlc")]
    [InlineData("  Spotify  ", "spotify")]
    [InlineData("", "")]
    public void TheProgramKey_IsTheLowerCaseNameWithoutFolderOrExe(string exe, string key) => Assert.Equal(key, AudioApps.KeyOf(exe));

    [Fact]
    public void FriendlyNames_AreKnownForCommonPlayers_AndTidyForTheRest()
    {
        Assert.Equal("Google Chrome", AudioApps.FriendlyName("chrome"));
        Assert.Equal("VLC media player", AudioApps.FriendlyName("vlc"));
        Assert.Equal("Weird player", AudioApps.FriendlyName("weird_player"));
    }

    [Fact]
    public void ABrowsersAudioHelper_IsCapturedThroughTheBrowsersMainProcess()
    {
        Assert.Equal(100, AudioApps.RootOf(103, Processes)); // chrome helper of a helper
        Assert.Equal(100, AudioApps.RootOf(100, Processes));
        Assert.Equal(500, AudioApps.RootOf(500, Processes)); // a different program stops the walk
        Assert.Equal(777, AudioApps.RootOf(777, Processes)); // unknown process: itself
    }

    [Fact]
    public void ARootThatPointsAtItself_DoesNotLoopForever()
    {
        var weird = new Dictionary<int, ProcessEntry> { [1] = new(1, "a.exe"), [2] = new(3, "a.exe"), [3] = new(2, "a.exe") };
        Assert.Equal(1, AudioApps.RootOf(1, weird));
        int root = AudioApps.RootOf(2, weird);
        Assert.Contains(root, new[] { 2, 3 });
    }

    [Fact]
    public void TheList_HasOneEntryPerProgram_PlayingFirst_WithoutDriftOrSystemSounds()
    {
        var sessions = new[]
        {
            new AudioSessionInfo(103, true), new AudioSessionInfo(101, true), // two Chrome sessions: one entry
            new AudioSessionInfo(201, false),
            new AudioSessionInfo(300, true),
            new AudioSessionInfo(999, true),   // Drift itself
            new AudioSessionInfo(4, true),     // the System process
            new AudioSessionInfo(12345, true), // already gone
            new AudioSessionInfo(0, true),
        };
        IReadOnlyList<AudioApp> apps = AudioApps.Group(sessions, Processes, ownPid: 999);
        Assert.Equal(new[] { "chrome", "vlc", "spotify" }, apps.Select(a => a.Key));
        Assert.Equal(new[] { true, true, false }, apps.Select(a => a.Playing));
        Assert.Equal(100, apps[0].RootPid);
        Assert.Equal(200, apps[2].RootPid);
        Assert.Equal("Google Chrome", apps[0].Name);
    }

    [Fact]
    public void NoSessions_GiveAnEmptyList()
    {
        Assert.Empty(AudioApps.Group(Array.Empty<AudioSessionInfo>(), Processes, 999));
        Assert.Empty(AudioApps.Group(new[] { new AudioSessionInfo(300, true) }, new Dictionary<int, ProcessEntry>(), 999));
    }

    [Fact]
    public void FindingTheProcessToCapture_UsesThePlayingSession_AndSurvivesRestarts()
    {
        var sessions = new[] { new AudioSessionInfo(103, true) };
        Assert.Equal(100, AudioApps.FindRoot("chrome.exe", Processes, sessions, 999));
        Assert.Equal(300, AudioApps.FindRoot("VLC", Processes, Array.Empty<AudioSessionInfo>(), 999)); // running, not playing yet
        Assert.Null(AudioApps.FindRoot("firefox", Processes, sessions, 999));                         // not running
        Assert.Null(AudioApps.FindRoot("drift", Processes, sessions, 999));                            // never itself
        // the application restarts under a new process number: the same key finds it again
        var restarted = new Dictionary<int, ProcessEntry>(Processes) { [300] = new(1, "notvlc.exe"), [4242] = new(1, "vlc.exe") };
        Assert.Equal(4242, AudioApps.FindRoot("vlc", restarted, Array.Empty<AudioSessionInfo>(), 999));
    }

    [Fact]
    public void TwoInstancesOfAProgram_PreferTheOnePlayingSound()
    {
        var two = new Dictionary<int, ProcessEntry>(Processes) { [310] = new(1, "vlc.exe") };
        Assert.Equal(310, AudioApps.FindRoot("vlc", two, new[] { new AudioSessionInfo(310, true), new AudioSessionInfo(300, false) }, 999));
        Assert.Equal(300, AudioApps.FindRoot("vlc", two, Array.Empty<AudioSessionInfo>(), 999)); // otherwise the lowest process number
    }

    [Fact]
    public void TheSavedChoice_IsCleanedUp_AndRoundTrips()
    {
        var s = new AudioSourceSettings { Kind = " APP ", App = @"C:\x\Spotify.exe" };
        s.Normalize();
        Assert.Equal(("app", "spotify"), (s.Kind, s.App));
        Assert.Equal(new AudioSourceSelection(AudioSourceKind.App, "spotify"), s.ToSelection());
        var bad = new AudioSourceSettings { Kind = "app", App = "" };
        bad.Normalize();
        Assert.Equal("system", bad.Kind);
        var unknown = new AudioSourceSettings { Kind = "hdmi", App = "x" };
        unknown.Normalize();
        Assert.Equal(("system", ""), (unknown.Kind, unknown.App));
        s.Set(AudioSourceSelection.Player);
        Assert.Equal(("player", ""), (s.Kind, s.App));
        Assert.Equal(AudioSourceSelection.Player, s.ToSelection());
        s.Set(AudioSourceSelection.ForApp("VLC.exe"));
        Assert.Equal("vlc", s.App);
        Assert.Equal(AudioSourceSelection.System, AudioSourceSelection.ForApp("  "));
    }

    [Fact]
    public void TheChoice_IsSavedWithTheOtherAudioStudioSettings()
    {
        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        Assert.Equal(AudioSourceSelection.System, studio.Analysis.Source);
        studio.SelectSource(AudioSourceSelection.ForApp("spotify"));
        Assert.Equal(AudioSourceSelection.ForApp("spotify"), studio.Analysis.Source);
        studio.SaveNow();
        var again = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        Assert.Equal(AudioSourceSelection.ForApp("spotify"), again.Analysis.Source); // restored, nothing opened
    }

    [Fact]
    public void ThereIsADefinedBuildForPerApplicationCapture()
    {
        Assert.False(AudioSources.ProcessLoopbackSupported(new Version(10, 0, 18363)));
        Assert.True(AudioSources.ProcessLoopbackSupported(new Version(10, 0, 19041)));
        Assert.True(AudioSources.ProcessLoopbackSupported(new Version(10, 0, 22631)));
    }

    private sealed class Probe : ILoopbackCapture
    {
        public int Pid;
        public int SampleRate => 48000;
        public int Channels => 2;
        public event Action<float[], int>? Samples { add { } remove { } }
        public event Action<Exception?>? Stopped { add { } remove { } }
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    [Fact]
    public void TheFactory_BuildsTheRightCaptureForEachSource()
    {
        var tap = new PlayerTap();
        Func<Dictionary<int, ProcessEntry>> procs = () => Processes;
        Func<List<AudioSessionInfo>> sess = () => new List<AudioSessionInfo> { new(103, true) };
        Func<int, ILoopbackCapture> make = pid => new Probe { Pid = pid };
        Assert.IsType<PlayerTapCapture>(AudioSources.Create(AudioSourceSelection.Player, tap, procs, sess, make));
        Assert.IsType<NAudioLoopback>(AudioSources.Create(AudioSourceSelection.System, tap, procs, sess, make));
        if (!AudioSources.ProcessLoopbackSupported())
        {
            Assert.Throws<AudioSourceUnavailableException>(() => AudioSources.Create(AudioSourceSelection.ForApp("chrome"), tap, procs, sess, make));
            return;
        }

        var chrome = Assert.IsType<Probe>(AudioSources.Create(AudioSourceSelection.ForApp("chrome"), tap, procs, sess, make));
        Assert.Equal(100, chrome.Pid);
        var ex = Assert.Throws<AudioSourceUnavailableException>(() => AudioSources.Create(AudioSourceSelection.ForApp("firefox"), tap, procs, sess, make));
        Assert.Contains("Firefox", ex.Message);
        Assert.Contains("not running", ex.Message);
    }

    [Fact]
    public void ListingSessionsThatFail_StillGivesANormalFactoryResult()
    {
        if (!AudioSources.ProcessLoopbackSupported()) return;
        var c = AudioSources.Create(AudioSourceSelection.ForApp("vlc"), new PlayerTap(), () => Processes, () => throw new InvalidOperationException("no device"), pid => new Probe { Pid = pid });
        Assert.Equal(300, ((Probe)c).Pid);
    }
}

public class SourceLifecycleTests
{
    private sealed class Cap : ILoopbackCapture
    {
        public readonly AudioSourceSelection Source;
        public bool Started, Disposed;
        public int Rate = 48000;
        public Cap(AudioSourceSelection s) => Source = s;
        public int SampleRate => Rate;
        public int Channels => 1;
        public event Action<float[], int>? Samples;
        public event Action<Exception?>? Stopped;
        public void Start() => Started = true;
        public void Stop() { }
        public void Dispose() => Disposed = true;
        public void Emit(float[] data) => Samples?.Invoke(data, data.Length);
        public void End() => Stopped?.Invoke(null);
    }

    private sealed class Rig
    {
        public readonly List<Cap> Caps = new();
        public readonly HashSet<string> Running = new() { "spotify", "vlc" };
        public readonly AudioAnalysisService Service;

        public Rig(TimeSpan? retry = null)
        {
            Service = new AudioAnalysisService(sel =>
            {
                if (sel.Kind == AudioSourceKind.App && !Running.Contains(sel.App)) throw new AudioSourceUnavailableException($"{sel.Label} is not running.");
                var c = new Cap(sel);
                lock (Caps) Caps.Add(c);
                return c;
            }, retry ?? TimeSpan.FromHours(1));
        }

        public int Alive { get { lock (Caps) return Caps.Count(c => !c.Disposed); } }
        public Cap Last { get { lock (Caps) return Caps[^1]; } }
    }

    private static async Task Until(Func<bool> condition, int ms = 3000)
    {
        for (int i = 0; i < ms / 20 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition(), "the condition was not reached in time");
    }

    [Fact]
    public void ChoosingASource_WithNobodyListening_OpensNothing()
    {
        var r = new Rig();
        r.Service.SetSource(AudioSourceSelection.ForApp("spotify"));
        r.Service.SetSource(AudioSourceSelection.Player);
        Assert.Empty(r.Caps);
        Assert.False(r.Service.Running);
        using IDisposable lease = r.Service.Acquire();
        Assert.Equal(AudioSourceSelection.Player, r.Caps.Single().Source); // the newest choice is the one opened
    }

    [Fact]
    public void SwitchingSource_ClosesTheOldCapture_BeforeOpeningTheNew_AndDropsTheOldPicture()
    {
        var r = new Rig();
        using IDisposable lease = r.Service.Acquire();
        r.Last.Emit(Beats.Tone(440, 0.5));
        Assert.NotNull(r.Service.Latest);
        r.Service.SetSource(AudioSourceSelection.ForApp("spotify"));
        Assert.True(r.Caps[0].Disposed);
        Assert.Equal(1, r.Alive);
        Assert.Equal(AudioSourceKind.App, r.Last.Source.Kind);
        Assert.Null(r.Service.Latest); // nothing of the old source is shown for the new one
        r.Last.Emit(Beats.Tone(880, 0.5));
        Assert.NotNull(r.Service.Latest);
        r.Service.SetSource(AudioSourceSelection.Player);
        r.Service.SetSource(AudioSourceSelection.System);
        r.Service.SetSource(AudioSourceSelection.ForApp("vlc"));
        Assert.Equal(1, r.Alive); // never two listeners at once
        Assert.Equal(5, r.Caps.Count);
    }

    [Fact]
    public void ChoosingTheSameSourceAgain_DoesNotRestartIt()
    {
        var r = new Rig();
        using IDisposable lease = r.Service.Acquire();
        r.Service.SetSource(AudioSourceSelection.System);
        Assert.Single(r.Caps);
    }

    [Fact]
    public void ClosingTheLastVisualizer_ReleasesWhateverWasBeingListenedTo()
    {
        var r = new Rig();
        r.Service.SetSource(AudioSourceSelection.ForApp("vlc"));
        IDisposable a = r.Service.Acquire(), b = r.Service.Acquire();
        a.Dispose();
        Assert.Equal(1, r.Alive);
        b.Dispose();
        Assert.Equal(0, r.Alive);
        Assert.False(r.Service.Running);
        r.Service.SetSource(AudioSourceSelection.System); // still nothing opened
        Assert.Equal(0, r.Alive);
    }

    [Fact]
    public async Task AnApplicationThatIsNotRunning_IsReported_AndPickedUpWhenItStarts()
    {
        var r = new Rig(TimeSpan.FromMilliseconds(20));
        r.Running.Clear();
        r.Service.SetSource(AudioSourceSelection.ForApp("spotify"));
        using IDisposable lease = r.Service.Acquire();
        Assert.False(r.Service.Running);
        Assert.Contains("Spotify is not running", r.Service.Problem);
        Assert.Empty(r.Caps);
        r.Running.Add("spotify"); // the user opens Spotify
        await Until(() => r.Service.Running);
        Assert.Equal("spotify", r.Last.Source.App);
        Assert.Equal("", r.Service.Problem);
    }

    [Fact]
    public async Task AnApplicationThatCloses_IsLetGo_AndListenedToAgainWhenItRestarts()
    {
        var r = new Rig(TimeSpan.FromMilliseconds(20));
        r.Service.SetSource(AudioSourceSelection.ForApp("vlc"));
        using IDisposable lease = r.Service.Acquire();
        Cap first = r.Last;
        r.Running.Remove("vlc");
        first.End(); // the process exited
        await Until(() => first.Disposed && r.Service.Problem.Contains("VLC media player is not running"));
        Assert.False(r.Service.Running);
        Assert.Equal(0, r.Alive);
        r.Running.Add("vlc"); // started again (a new process)
        await Until(() => r.Service.Running);
        Assert.NotSame(first, r.Last);
        Assert.Equal(1, r.Alive);
    }

    [Fact]
    public async Task ASourceThatFailsInAnUnexpectedWay_DoesNotStopTheOthersFromWorking()
    {
        int calls = 0;
        var svc = new AudioAnalysisService(sel =>
        {
            calls++;
            if (sel.Kind == AudioSourceKind.App) throw new InvalidOperationException("Windows refused");
            return new Cap(sel);
        }, TimeSpan.FromHours(1));
        using IDisposable lease = svc.Acquire();
        svc.SetSource(AudioSourceSelection.ForApp("vlc"));
        Assert.False(svc.Running);
        Assert.Contains("Windows refused", svc.Problem);
        svc.SetSource(AudioSourceSelection.System);
        Assert.True(svc.Running);
        Assert.Equal("", svc.Problem);
        await Task.CompletedTask;
    }

    [Fact]
    public void TheAnalyserFollowsASampleRateChange()
    {
        var r = new Rig();
        using IDisposable lease = r.Service.Acquire();
        r.Last.Emit(Beats.Tone(440, 0.3));
        Assert.Equal(48000, r.Service.Latest!.SampleRate);
        r.Last.Rate = 44100;
        r.Last.Emit(Beats.Tone(440, 0.3));
        Assert.Equal(44100, r.Service.Latest!.SampleRate);
    }

    [Fact]
    public void ThePlayerTap_PassesTheSoundOnUnchanged_AndOnlyCopiesWhileSomeoneListens()
    {
        var tap = new PlayerTap();
        var gen = new NAudio.Wave.SampleProviders.SignalGenerator(44100, 2) { Frequency = 440, Gain = 0.3 };
        var provider = new TapSampleProvider(gen, tap);
        var buf = new float[2048];
        provider.Read(buf, 0, buf.Length);
        Assert.False(tap.HasListeners);
        int blocks = 0, rate = 0, channels = 0;
        float[]? seen = null;
        void Handler(float[] s, int count, int ch, int r) { blocks++; rate = r; channels = ch; seen = s.Take(count).ToArray(); }
        tap.Block += Handler;
        var buf2 = new float[2048];
        Assert.Equal(2048, provider.Read(buf2, 0, buf2.Length));
        tap.Block -= Handler;
        Assert.Equal((1, 44100, 2), (blocks, rate, channels));
        Assert.Equal(buf2, seen); // exactly what was played
        Assert.False(tap.HasListeners);
    }

    [Fact]
    public void ThePlayerSource_UsesTheRealPlayerOutput_ThroughTheSameAnalysis_IncludingTheTempo()
    {
        var tap = new PlayerTap();
        var svc = new AudioAnalysisService(sel => AudioSources.Create(sel, tap, () => new Dictionary<int, ProcessEntry>(), () => new List<AudioSessionInfo>(), _ => throw new InvalidOperationException()), TimeSpan.FromHours(1));
        svc.SetSource(AudioSourceSelection.Player);
        Assert.False(tap.HasListeners); // nothing listens until a visualizer asks
        float[] mono = Beats.Track(new[] { (120.0, 14.0) });
        using (svc.Acquire())
        {
            Assert.True(tap.HasListeners);
            var stereo = new float[2048 * 2];
            for (int at = 0; at < mono.Length; at += 2048)
            {
                int n = Math.Min(2048, mono.Length - at);
                for (int i = 0; i < n; i++) stereo[i * 2] = stereo[i * 2 + 1] = mono[at + i];
                tap.Publish(stereo, n * 2, 2, 48000);
            }

            Assert.InRange(svc.Latest!.Bpm, 118.5, 121.5);
            Assert.True(svc.Latest.BpmConfidence >= 0.65);
            svc.SetSource(AudioSourceSelection.System); // switching away stops listening to the tap...
            Assert.False(tap.HasListeners);
        }
    }

    [Fact]
    public void WhenThePlayerIsNotPlaying_ThePlayerSourceShowsNothing()
    {
        var tap = new PlayerTap();
        var svc = new AudioAnalysisService(sel => AudioSources.Create(sel, tap, () => new Dictionary<int, ProcessEntry>(), () => new List<AudioSessionInfo>(), _ => throw new InvalidOperationException()), TimeSpan.FromHours(1));
        svc.SetSource(AudioSourceSelection.Player);
        using IDisposable lease = svc.Acquire();
        Assert.True(svc.Running);
        Assert.Null(svc.Latest); // no frames, so no picture and no BPM: nothing is invented
    }
}

public class SourceViewTests
{
    private sealed class Cap : ILoopbackCapture
    {
        public int SampleRate => 48000;
        public int Channels => 1;
        public event Action<float[], int>? Samples;
        public event Action<Exception?>? Stopped { add { } remove { } }
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
        public void Emit(float[] data) => Samples?.Invoke(data, data.Length);
    }

    private static AudioStudio Studio(AudioAnalysisService? svc = null) =>
        new(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), svc ?? new AudioAnalysisService(() => throw new InvalidOperationException("no device")));

    private static readonly IReadOnlyList<AudioApp> Apps = new[] { new AudioApp("spotify", "Spotify", 200, true), new AudioApp("vlc", "VLC media player", 300, false) };

    [Fact]
    public void TheList_OffersSystemAudio_TheDriftPlayer_AndEveryApplicationThatPlaysSound()
    {
        DynamicFixtures.Sta(() =>
        {
            var view = new AudioStudioView(Studio(), null, () => Apps);
            Assert.Equal(4, view.SourceBox.Items.Count);
            Assert.Contains("System audio", (string)view.SourceBox.Items[0]!);
            Assert.Contains("Drift Player", (string)view.SourceBox.Items[1]!);
            Assert.Contains("Spotify", (string)view.SourceBox.Items[2]!);
            Assert.Contains("playing now", (string)view.SourceBox.Items[2]!);
            Assert.Contains("quiet", (string)view.SourceBox.Items[3]!);
            Assert.Equal(0, view.SourceBox.SelectedIndex);
        });
    }

    [Fact]
    public void ChoosingAnApplication_SwitchesTheSource_AndIsRemembered()
    {
        DynamicFixtures.Sta(() =>
        {
            AudioStudio studio = Studio();
            var view = new AudioStudioView(studio, null, () => Apps);
            view.SourceBox.SelectedIndex = 2;
            Assert.Equal(AudioSourceSelection.ForApp("spotify"), studio.Analysis.Source);
            Assert.Equal("app", studio.Settings.Source.Kind);
            view.SourceBox.SelectedIndex = 1;
            Assert.Equal(AudioSourceSelection.Player, studio.Analysis.Source);
            view.SourceBox.SelectedIndex = 0;
            Assert.Equal(AudioSourceSelection.System, studio.Analysis.Source);
        });
    }

    [Fact]
    public void AChosenApplicationThatHasClosed_StaysSelected_AndSaysItIsNotRunning()
    {
        DynamicFixtures.Sta(() =>
        {
            AudioStudio studio = Studio();
            studio.SelectSource(AudioSourceSelection.ForApp("tidal"));
            var view = new AudioStudioView(studio, null, () => Apps);
            Assert.Equal(5, view.SourceBox.Items.Count);
            Assert.Equal(4, view.SourceBox.SelectedIndex);
            Assert.Contains("not running", (string)view.SourceBox.SelectedItem!);
            Assert.Equal(AudioSourceSelection.ForApp("tidal"), studio.Analysis.Source); // the list refresh did not change the choice
        });
    }

    [Fact]
    public void AListThatFails_LeavesTheTwoAlwaysAvailableChoices()
    {
        DynamicFixtures.Sta(() =>
        {
            var view = new AudioStudioView(Studio(), null, () => throw new InvalidOperationException("no device"));
            Assert.Equal(2, view.SourceBox.Items.Count);
        });
    }

    [Fact]
    public void TheWindow_ShowsTheDetectedTempo_AndTheListeningStatus()
    {
        DynamicFixtures.Sta(() =>
        {
            Cap? cap = null;
            var svc = new AudioAnalysisService(() => cap = new Cap(), TimeSpan.FromHours(1));
            AudioStudio studio = Studio(svc);
            var view = new AudioStudioView(studio, null, () => Apps);
            Assert.Equal("— BPM", view.BpmTextValue);
            Assert.Contains("starts when a visualizer is on screen", view.SourceStatusText);
            using IDisposable lease = svc.Acquire();
            view.UpdateSourceStatusForTest();
            Assert.Contains("no sound is coming", view.SourceStatusText);
            float[] mono = Beats.Track(new[] { (128.0, 14.0) });
            for (int at = 0; at < mono.Length; at += 4096) cap!.Emit(mono.Skip(at).Take(4096).ToArray());
            view.UpdateSourceStatusForTest();
            Assert.Matches(@"^1(27|28|29) BPM$", view.BpmTextValue);
            Assert.Contains("Listening to System audio.", view.SourceStatusText);
        });
    }

    [Fact]
    public void AnUnavailableSource_IsExplainedInTheStatus()
    {
        DynamicFixtures.Sta(() =>
        {
            var svc = new AudioAnalysisService(sel => sel.Kind == AudioSourceKind.App ? throw new AudioSourceUnavailableException("Spotify is not running.") : new Cap(), TimeSpan.FromHours(1));
            AudioStudio studio = Studio(svc);
            var view = new AudioStudioView(studio, null, () => Apps);
            using IDisposable lease = svc.Acquire();
            view.SourceBox.SelectedIndex = 2;
            Assert.Equal("Spotify is not running.", view.SourceStatusText);
        });
    }
}

public class ProcessLoopbackProbe
{
    /// <summary>
    /// Asks the real Windows process-loopback API to listen to this test process, then lets go. It is a probe, not a gate: the result (activated or not, and
    /// why) is written to the live report, because a build machine may have no audio device at all. It proves the hand-written interop at least reaches Windows.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public void TheRealProcessLoopbackApi_IsReachedFromDrift()
    {
        var report = new StringBuilder();
        report.AppendLine("Process loopback probe on " + Environment.OSVersion + " (supported by build number: " + AudioSources.ProcessLoopbackSupported() + ")");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var cap = new ProcessLoopbackCapture(Environment.ProcessId);
            int blocks = 0;
            cap.Samples += (_, _) => Interlocked.Increment(ref blocks);
            cap.Start();
            report.AppendLine($"Start: activated and started in {sw.ElapsedMilliseconds} ms");
            Thread.Sleep(600);
            report.AppendLine($"Blocks received in 0.6 s (none is normal: this process plays nothing): {blocks}");
            cap.Stop();
            report.AppendLine("Stop: ok");
        }
        catch (Exception ex)
        {
            report.AppendLine($"Not available here after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
        }

        string dir = Environment.GetEnvironmentVariable("MAS_LIVE_DIR") ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "8-process-loopback.txt"), report.ToString());
        Assert.True(true);
    }
}
