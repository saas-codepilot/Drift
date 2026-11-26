using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Drift.Audio;
using Drift.Troubleshooting;
using Xunit;

namespace Drift.Tests;

internal sealed class DiagCapture : ILoopbackCapture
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

internal static class Diag
{
    /// <summary>A snapshot of a healthy PC with music playing through the visualizer.</summary>
    public static DiagnosticsSnapshot Healthy() => new()
    {
        AppVersion = "0.6.0",
        OsVersion = "Microsoft Windows NT 10.0.22631.0",
        OsBuild = 22631,
        LoopbackSupported = true,
        OutputQueried = true,
        OutputName = "Speakers (Test Audio)",
        OutputState = "Active",
        ActiveOutputCount = 2,
        OutputMuted = false,
        OutputVolume = 0.4,
        SourceKind = "system",
        SourceLabel = "System audio",
        CaptureRunning = true,
        Leases = 1,
        HasFrame = true,
        FrameAgeMs = 40,
        SpectrumHasEnergy = true,
        FrameRms = 0.1,
        Bpm = 128,
        BpmConfidence = 0.9,
        AudioAppCount = 2,
        PlayingAppCount = 1,
        EqEnabled = true,
        EqPreset = "Flat",
        EqPresetBuiltIn = true,
        Monitors = { new MonitorFact { Name = "DISPLAY1", Width = 1920, Height = 1080, ScalePercent = 125, RefreshHz = 60, Primary = true } },
    };

    public static DiagResult Get(DiagnosticsSnapshot s, string id) => DiagnosticsEvaluator.Tests(s).Single(r => r.Id == id);

    public static void Pump(Task t)
    {
        var frame = new DispatcherFrame();
        t.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        t.GetAwaiter().GetResult();
    }

    public static IEnumerable<string> TextsIn(DependencyObject root)
    {
        if (root is TextBlock tb) yield return string.Concat(tb.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)) is { Length: > 0 } runs ? runs : tb.Text;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject d)
                foreach (string t in TextsIn(d)) yield return t;
    }
}

public class DiagnosticsCheckTests
{
    [Fact]
    public void AHealthyPc_PassesEveryCheckThatApplies()
    {
        List<DiagResult> r = DiagnosticsEvaluator.Tests(Diag.Healthy());
        Assert.DoesNotContain(r, x => x.Status is DiagStatus.Warning or DiagStatus.Failed);
        Assert.Equal(DiagStatus.Pass, DiagnosticsEvaluator.Worst(r));
        Assert.Contains("passed", DiagnosticsEvaluator.Summary(r));
        Assert.Equal(DiagStatus.Pass, Diag.Get(Diag.Healthy(), "output-device").Status);
        Assert.Equal(DiagStatus.Pass, Diag.Get(Diag.Healthy(), "fft").Status);
        Assert.Equal(DiagStatus.Pass, Diag.Get(Diag.Healthy(), "bpm").Status);
    }

    [Fact]
    public void EveryCheck_HasAnIdATitleAndAUniqueId()
    {
        List<DiagResult> r = DiagnosticsEvaluator.Tests(Diag.Healthy());
        Assert.True(r.Count >= 12);
        Assert.All(r, x => { Assert.NotEmpty(x.Id); Assert.NotEmpty(x.Title); Assert.NotEmpty(x.Detail); });
        Assert.Equal(r.Count, r.Select(x => x.Id).Distinct().Count());
    }

    [Fact]
    public void NoPlaybackDevice_IsAFailure_WithAPracticalFix()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.OutputName = "";
        s.ActiveOutputCount = 0;
        DiagResult r = Diag.Get(s, "output-device");
        Assert.Equal(DiagStatus.Failed, r.Status);
        Assert.Contains("Plug in", r.Fix);
        Assert.Equal(DiagStatus.Failed, Diag.Get(s, "source").Status); // system audio has nothing to listen to
    }

    [Fact]
    public void ADeviceWindowsCouldNotRead_IsAWarning_NotAFailure()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.OutputError = "COMException: boom";
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "output-device").Status);
        s.OutputError = "";
        s.OutputQueried = false;
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "output-device").Status);
    }

    [Fact]
    public void ADeviceThatIsNotActive_IsAWarning()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.OutputState = "Unplugged";
        DiagResult r = Diag.Get(s, "output-device");
        Assert.Equal(DiagStatus.Warning, r.Status);
        Assert.Contains("Unplugged", r.Detail);
    }

    [Fact]
    public void AMutedOrSilentOutput_IsAWarning_AndAnUnknownVolumeIsOnlyInfo()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.OutputMuted = true;
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "output-volume").Status);
        Assert.Contains("Unmute", Diag.Get(s, "output-volume").Fix);
        s.OutputMuted = false;
        s.OutputVolume = 0;
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "output-volume").Status);
        s.OutputMuted = null;
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "output-volume").Status);
    }

    [Fact]
    public void TheSelectedSource_IsJudgedByItsKind()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.SourceKind = "player";
        s.SourceLabel = "Drift Player";
        Assert.Equal(DiagStatus.Pass, Diag.Get(s, "source").Status);

        s.SourceKind = "app";
        s.SourceLabel = "Spotify";
        s.SelectedAppRunning = true;
        Assert.Equal(DiagStatus.Pass, Diag.Get(s, "source").Status);
        s.SelectedAppRunning = false;
        DiagResult notRunning = Diag.Get(s, "source");
        Assert.Equal(DiagStatus.Warning, notRunning.Status);
        Assert.Contains("Spotify", notRunning.Detail);
        Assert.Contains("Open Spotify", notRunning.Fix);

        s.LoopbackSupported = false;
        s.OsBuild = 18363;
        DiagResult old = Diag.Get(s, "source");
        Assert.Equal(DiagStatus.Failed, old.Status);
        Assert.Contains("System audio", old.Fix);
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "per-app-support").Status);
        Assert.Contains("19041", Diag.Get(s, "per-app-support").Fix);
    }

    [Fact]
    public void Capture_IsIdleWhenNothingListens_RunningWhenItDoes_AndFailedWithItsOwnMessage()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.Leases = 0;
        s.CaptureRunning = false;
        s.HasFrame = false;
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "capture").Status);
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "fft").Status);
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "bpm").Status);

        s.Leases = 1;
        s.CaptureProblem = "Spotify is not running. Drift will pick it up as soon as it starts.";
        DiagResult failed = Diag.Get(s, "capture");
        Assert.Equal(DiagStatus.Failed, failed.Status);
        Assert.Contains("Spotify is not running", failed.Detail);
        Assert.NotEmpty(failed.Fix);
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "fft").Status);

        s.CaptureProblem = "";
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "capture").Status); // still starting
    }

    [Fact]
    public void AStalledAnalysis_IsAWarning_WithAFixThatNamesTheSource()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.FrameAgeMs = 5000;
        DiagResult sys = Diag.Get(s, "fft");
        Assert.Equal(DiagStatus.Warning, sys.Status);
        Assert.Contains("Windows default", sys.Fix);
        s.SourceKind = "app";
        s.SourceLabel = "VLC media player";
        Assert.Contains("VLC media player", Diag.Get(s, "fft").Fix);
        s.SourceKind = "player";
        Assert.Contains("Drift Player", Diag.Get(s, "fft").Fix);
        Assert.False(s.Hearing);
    }

    [Fact]
    public void ASilentButLiveAnalysis_IsInfoNotAFailure()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.SpectrumHasEnergy = false;
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "fft").Status);
    }

    [Fact]
    public void Bpm_IsReportedOnlyWhenItIsConfident()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        DiagResult ok = Diag.Get(s, "bpm");
        Assert.Contains("128 BPM", ok.Detail);
        Assert.Contains("90%", ok.Detail);
        s.BpmConfidence = 0.2;
        DiagResult weak = Diag.Get(s, "bpm");
        Assert.Equal(DiagStatus.Info, weak.Status);
        Assert.DoesNotContain("128", weak.Detail);
        s.Bpm = 0;
        s.BpmConfidence = 0;
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "bpm").Status);
        Assert.Contains("steady beat", Diag.Get(s, "bpm").Detail);
    }

    [Fact]
    public void TheEqualizer_ReportsItsStateAndPreset_AndWarnsAboutAnUnknownPreset()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.EqPreset = "Rock";
        Assert.Contains("Rock", Diag.Get(s, "equalizer").Detail);
        s.EqEnabled = false;
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "equalizer").Status);
        s.EqEnabled = true;
        s.EqPresetKnown = false;
        DiagResult r = Diag.Get(s, "equalizer");
        Assert.Equal(DiagStatus.Warning, r.Status);
        Assert.Contains("Choose a preset", r.Fix);
    }

    [Fact]
    public void AUsersOwnPresetName_IsNeverShown()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.EqPreset = "Dad's secret mix";
        s.EqPresetBuiltIn = false;
        Assert.DoesNotContain("Dad", Diag.Get(s, "equalizer").Detail);
        Assert.DoesNotContain("Dad", string.Join("|", DiagnosticsEvaluator.LiveStatus(s).Select(l => l.Value)));
        Assert.DoesNotContain("Dad", DiagnosticsReport.Build(s, DiagnosticsEvaluator.Tests(s), Array.Empty<string>()));
    }

    [Fact]
    public void TheOverlays_AreCheckedAgainstTheirWindows()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "floating").Status);
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "edge").Status);

        s.FloatingEnabled = true;
        s.EdgeEnabled = true;
        s.EdgeExpected = 2;
        s.EdgeWindows = 1;
        s.ModesProblem = "The floating visualizer could not open: boom";
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "floating").Status);
        Assert.Contains("boom", Diag.Get(s, "floating").Detail);
        DiagResult edge = Diag.Get(s, "edge");
        Assert.Equal(DiagStatus.Warning, edge.Status);
        Assert.Contains("1 of 2", edge.Detail);
        Assert.NotEmpty(edge.Fix);

        s.FloatingOpen = true;
        s.EdgeWindows = 2;
        Assert.Equal(DiagStatus.Pass, Diag.Get(s, "floating").Status);
        Assert.Equal(DiagStatus.Pass, Diag.Get(s, "edge").Status);
    }

    [Fact]
    public void WhenTheTrayPartIsNotRunning_AnOverlayThatIsOnIsNotAnError()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.ModesStarted = false;
        s.FloatingEnabled = true;
        s.EdgeEnabled = true;
        s.EdgeExpected = 2;
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "floating").Status);
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "edge").Status);
        Assert.All(DiagnosticsEvaluator.LiveStatus(s).Where(l => l.Label is "Floating visualizer" or "Edge overlay"), l => Assert.Equal(DiagStatus.Info, l.Status));
    }

    [Fact]
    public void Monitors_AreListedWithResolutionAndScaling()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.Monitors.Add(new MonitorFact { Name = "DISPLAY2", Width = 2560, Height = 1440, ScalePercent = 125, RefreshHz = 144 });
        DiagResult same = Diag.Get(s, "monitors");
        Assert.Equal(DiagStatus.Pass, same.Status);
        Assert.Contains("1920x1080 @ 125%", same.Detail);
        Assert.Contains("2560x1440", same.Detail);
        s.Monitors[1] = new MonitorFact { Name = "DISPLAY2", Width = 2560, Height = 1440, ScalePercent = 175 };
        Assert.Equal(DiagStatus.Info, Diag.Get(s, "monitors").Status);
        Assert.Contains("different scaling", Diag.Get(s, "monitors").Detail);
        s.Monitors.Clear();
        Assert.Equal(DiagStatus.Warning, Diag.Get(s, "monitors").Status);
        Assert.Contains("None reported", DiagnosticsEvaluator.LiveStatus(s).Single(l => l.Label == "Monitors").Value);
        Assert.Contains("125%", DiagnosticsEvaluator.LiveStatus(Diag.Healthy()).Single(l => l.Label == "Monitors").Value);
    }

    [Fact]
    public void FilesAndRuntime_FailWhenTheyAreMissing()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.SettingsFolderWritable = false;
        s.SettingsFolderError = "UnauthorizedAccessException";
        s.WebView2Found = false;
        s.RecentErrorCount = 3;
        s.LastErrorLine = "Something broke";
        Assert.Equal(DiagStatus.Failed, Diag.Get(s, "settings-folder").Status);
        Assert.Contains("%AppData%", Diag.Get(s, "settings-folder").Fix);
        Assert.Equal(DiagStatus.Failed, Diag.Get(s, "webview2").Status);
        Assert.Contains("WebView2", Diag.Get(s, "webview2").Fix);
        DiagResult errs = Diag.Get(s, "log-errors");
        Assert.Equal(DiagStatus.Warning, errs.Status);
        Assert.Contains("3 errors", errs.Detail);
        Assert.Contains("Export report", errs.Fix);
    }

    [Fact]
    public void EveryWarningAndFailure_ExplainsTheProblemAndSuggestsAFix_AcrossManyBrokenPcs()
    {
        var broken = new List<DiagnosticsSnapshot>();
        DiagnosticsSnapshot A(Action<DiagnosticsSnapshot> change) { DiagnosticsSnapshot s = Diag.Healthy(); change(s); broken.Add(s); return s; }
        A(s => { s.OutputName = ""; s.ActiveOutputCount = 0; });
        A(s => s.OutputError = "x");
        A(s => s.OutputState = "NotPresent");
        A(s => s.OutputMuted = true);
        A(s => { s.SourceKind = "app"; s.SourceLabel = "VLC"; s.SelectedAppRunning = false; });
        A(s => { s.SourceKind = "app"; s.SourceLabel = "VLC"; s.LoopbackSupported = false; });
        A(s => { s.CaptureRunning = false; s.CaptureProblem = "No device"; });
        A(s => { s.CaptureRunning = false; });
        A(s => s.FrameAgeMs = 9000);
        A(s => { s.HasFrame = false; });
        A(s => s.AppListError = "boom");
        A(s => { s.EqPresetKnown = false; });
        A(s => { s.FloatingEnabled = true; s.FloatingOpen = false; });
        A(s => { s.EdgeEnabled = true; s.EdgeExpected = 2; s.EdgeWindows = 0; });
        A(s => s.Monitors.Clear());
        A(s => s.SettingsFolderWritable = false);
        A(s => { s.RecentErrorCount = 1; s.LastErrorLine = "e"; });
        A(s => s.WebView2Found = false);
        foreach (DiagnosticsSnapshot s in broken)
            foreach (DiagResult r in DiagnosticsEvaluator.Tests(s).Where(r => r.Status is DiagStatus.Warning or DiagStatus.Failed))
            {
                Assert.True(r.Detail.Length > 15, $"{r.Id} should explain the problem");
                Assert.True(r.Fix.Length > 15, $"{r.Id} should suggest a fix");
            }

        Assert.All(broken, s => Assert.NotEqual(DiagStatus.Pass, DiagnosticsEvaluator.Worst(DiagnosticsEvaluator.Tests(s))));
    }

    [Fact]
    public void TheSummary_NamesTheWorstOutcome()
    {
        var pass = new List<DiagResult> { new("a", "A", DiagStatus.Pass, "x"), new("b", "B", DiagStatus.Info, "x") };
        Assert.Equal("All 1 checks passed.", DiagnosticsEvaluator.Summary(pass));
        var warn = new List<DiagResult>(pass) { new("c", "C", DiagStatus.Warning, "x", "y") };
        Assert.Contains("1 warning", DiagnosticsEvaluator.Summary(warn));
        Assert.Equal(DiagStatus.Warning, DiagnosticsEvaluator.Worst(warn));
        var fail = new List<DiagResult>(warn) { new("d", "D", DiagStatus.Failed, "x", "y") };
        Assert.Contains("1 failed", DiagnosticsEvaluator.Summary(fail));
        Assert.Equal(DiagStatus.Failed, DiagnosticsEvaluator.Worst(fail));
        Assert.Equal(new[] { "Pass", "Info", "Warning", "Failed" }, new[] { DiagStatus.Pass, DiagStatus.Info, DiagStatus.Warning, DiagStatus.Failed }.Select(DiagnosticsEvaluator.Word));
    }

    [Fact]
    public void TheLiveStatus_CoversEveryAreaTheMilestoneAsksFor()
    {
        List<DiagLine> lines = DiagnosticsEvaluator.LiveStatus(Diag.Healthy());
        string[] labels = { "Audio output", "Audio source", "Capture", "Per-app capture", "Tempo (BPM)", "Equalizer", "Visualizer analysis (FFT)", "Floating visualizer", "Edge overlay", "Monitors" };
        Assert.Equal(labels, lines.Select(l => l.Label));
        Assert.Contains("Speakers (Test Audio)", lines[0].Value);
        Assert.Contains("128 BPM", lines.Single(l => l.Label == "Tempo (BPM)").Value);
        Assert.Contains("Flat", lines.Single(l => l.Label == "Equalizer").Value);
        Assert.Equal(DiagStatus.Pass, lines.Single(l => l.Label == "Capture").Status);
    }
}

public class DiagnosticsReportTests
{
    private const string Folder = @"C:\Users\bob\AppData\Roaming\Drift";

    [Theory]
    [InlineData(@"Playing C:\Users\Bob Smith\Videos\my holiday.mp4 failed", "Playing <path> failed")]
    [InlineData(@"opened D:\Private\x.mkv now", "opened <path> now")]
    [InlineData(@"share \\NAS01\media\clip.mp4 ok", "share <network path> ok")]
    [InlineData("mail bob@example.com please", "mail <email> please")]
    [InlineData("GET https://example.org/api?key=SECRET&u=1 done", "GET https://example.org/api?<removed> done")]
    [InlineData(@"in D:\a\Drift\Drift\src\Drift\Audio\AudioSources.cs:line 242", "in AudioSources.cs:line 242")]
    [InlineData(@"loaded C:\Windows\System32\audiosrv.dll", @"loaded C:\Windows\System32\audiosrv.dll")]
    [InlineData(@"C:\Users\bob\AppData\Roaming\Drift\app.log", @"%AppData%\Drift\app.log")]
    public void PersonalDetails_AreRemoved_AndTheRestOfTheLineIsKept(string input, string expected) =>
        Assert.Equal(expected, ReportRedactor.Clean(input, Folder, "bob", "DESKTOP-BOB"));

    [Fact]
    public void TheUserAndComputerNames_AreReplaced_InAnyCase()
    {
        string s = ReportRedactor.Clean("user BOB on desktop-bob and DESKTOP-BOB", "", "bob", "DESKTOP-BOB");
        Assert.DoesNotContain("bob", s, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<user>", s);
        Assert.Contains("<computer>", s);
        Assert.Equal("", ReportRedactor.Clean("", Folder, "bob", "PC"));
    }

    private static DiagnosticsSnapshot Snap()
    {
        DiagnosticsSnapshot s = Diag.Healthy();
        s.OsVersion = @"Microsoft Windows NT 10.0.22631.0";
        s.LastErrorLine = @"failed C:\Users\bob\Music\song.mp3";
        s.RecentErrorCount = 1;
        return s;
    }

    [Fact]
    public void TheReport_HasEverySection_AndWhatToDoOnlyForProblems()
    {
        DiagnosticsSnapshot s = Snap();
        s.OutputName = "";
        string report = DiagnosticsReport.Build(s, DiagnosticsEvaluator.Tests(s), new[] { "2026-11-26 10:00:00 INFO hello" }, Folder, "bob", "PC-BOB");
        foreach (string part in new[] { "Drift diagnostic report", "Drift:     0.6.0", "Windows:", "Summary:", "Live status", "Checks", "Recent log", "[FAILED ] Audio output device", "[PASS   ]", "What to do: Plug in", "hello" })
            Assert.Contains(part, report);
        Assert.Contains("does NOT contain", report);
        int passAt = report.IndexOf("[PASS   ] Audio capture", StringComparison.Ordinal);
        Assert.True(passAt > 0);
        Assert.DoesNotContain("What to do", report[passAt..report.IndexOf('[', passAt + 5)]);
    }

    [Fact]
    public void TheReport_ContainsNoUserNamePathsOrAddresses_EvenWhenTheLogDoes()
    {
        DiagnosticsSnapshot s = Snap();
        var log = new[]
        {
            @"2026-11-26 10:00:00 ERROR Could not open C:\Users\bob\Videos\private clip.mp4",
            @"2026-11-26 10:00:01 ERROR LRCLIB https://lrclib.net/api/get?track_name=Secret&artist_name=X failed for bob@example.com",
            @"2026-11-26 10:00:02 INFO share \\HOMENAS\bob\family.mkv on PC-BOB",
        };
        string report = DiagnosticsReport.Build(s, DiagnosticsEvaluator.Tests(s), log, Folder, "bob", "PC-BOB");
        Assert.DoesNotContain("bob", report, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private clip", report);
        Assert.DoesNotContain("family.mkv", report);
        Assert.DoesNotContain("Secret", report);
        Assert.DoesNotContain("example.com", report);
        Assert.DoesNotContain("song.mp3", report);
        Assert.DoesNotContain(@"C:\Users", report);
        Assert.Contains("<path>", report);
        Assert.Contains("<email>", report);
    }

    [Fact]
    public void TheLog_IsLimitedToTheLastLines_AndLongLinesAreCut()
    {
        DiagnosticsSnapshot s = Snap();
        var log = Enumerable.Range(0, 400).Select(i => $"2026-11-26 10:00:00 INFO line-{i:000}").Append("2026-11-26 10:00:00 INFO " + new string('x', 3000)).ToList();
        string report = DiagnosticsReport.Build(s, DiagnosticsEvaluator.Tests(s), log, Folder, "bob", "PC");
        Assert.DoesNotContain("line-100", report);
        Assert.Contains("line-399", report);
        Assert.DoesNotContain(new string('x', DiagnosticsReport.MaxLineLength + 20), report);
        Assert.Contains("...", report);
        Assert.Equal(DiagnosticsReport.MaxLogLines, report.Split('\n').Count(l => l.StartsWith("2026-11-26", StringComparison.Ordinal)));
        Assert.Contains("(the log is empty)", DiagnosticsReport.Build(s, DiagnosticsEvaluator.Tests(s), Array.Empty<string>()));
    }

    [Fact]
    public void ThingsThatCouldNotBeRead_AreListedSoGapsAreExplained()
    {
        DiagnosticsSnapshot s = Snap();
        s.CollectionNotes.Add("The monitors could not be read: Boom");
        string report = DiagnosticsReport.Build(s, DiagnosticsEvaluator.Tests(s), Array.Empty<string>());
        Assert.Contains("Things that could not be read", report);
        Assert.Contains("The monitors could not be read", report);
    }
}

public class DiagnosticsCollectorTests
{
    private sealed class CountingFactory
    {
        public int Calls;
        public ILoopbackCapture Make(AudioSourceSelection _)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("diagnostics must never open a capture");
        }
    }

    private sealed class FakeSurface : IModeSurface
    {
        public void Place(Rect pixels) { }
        public void Show() { }
        public void Refresh() { }
        public void Dispose() { }
    }

    private static (AudioStudio Studio, VisualizerModes Modes, CountingFactory Factory, string Path) Rig()
    {
        string path = System.IO.Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var factory = new CountingFactory();
        var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(factory.Make));
        var monitors = new List<Widgets.MonitorInfo> { new(new Rect(0, 0, 1920, 1080), @"\\.\DISPLAY1", true, 0, 60), new(new Rect(1920, 0, 2560, 1440), @"\\.\DISPLAY2", false, 1, 144) };
        var modes = new VisualizerModes(studio, () => monitors, (_, _) => new FakeSurface(), () => new FakeSurface());
        return (studio, modes, factory, path);
    }

    private static List<Widgets.MonitorInfo> TwoMonitors() => new() { new(new Rect(0, 0, 1920, 1080), @"\\.\DISPLAY1", true, 0, 60), new(new Rect(1920, 0, 2560, 1440), @"\\.\DISPLAY2", false, 1, 144) };

    [Fact]
    public void Collecting_ReadsTheStateOfTheApp_WithoutOpeningAnyAudio()
    {
        DynamicFixtures.Sta(() =>
        {
            var (studio, modes, factory, _) = Rig();
            studio.SelectSource(AudioSourceSelection.ForApp("spotify"));
            studio.Settings.Equalizer.Preset = "Rock";
            DiagnosticsSnapshot s = DiagnosticsCollector.Collect(studio, modes, TwoMonitors);
            Assert.Equal("app", s.SourceKind);
            Assert.Equal("Spotify", s.SourceLabel);
            Assert.Equal(0, s.Leases);
            Assert.False(s.CaptureRunning);
            Assert.Equal(0, factory.Calls); // nothing was started, restarted or opened
            Assert.Equal("Rock", s.EqPreset);
            Assert.True(s.EqPresetBuiltIn);
            Assert.NotEmpty(s.AppVersion);
            Assert.True(s.OsBuild > 0);
            Assert.True(s.OutputQueried);
        });
    }

    [Fact]
    public void Monitors_AreReadWithSizeAndMainFlag_AndTheEdgeOverlayExpectationFollowsTheSetting()
    {
        DynamicFixtures.Sta(() =>
        {
            var (studio, modes, _, _) = Rig();
            studio.Settings.Edge.Enabled = true;
            studio.Settings.Edge.AllMonitors = true;
            DiagnosticsSnapshot s = DiagnosticsCollector.Collect(studio, modes, TwoMonitors);
            Assert.Equal(2, s.Monitors.Count);
            Assert.Equal((1920, 1080, true), (s.Monitors[0].Width, s.Monitors[0].Height, s.Monitors[0].Primary));
            Assert.Equal((2560, 1440), (s.Monitors[1].Width, s.Monitors[1].Height));
            Assert.Equal(144, s.Monitors[1].RefreshHz);
            Assert.All(s.Monitors, m => Assert.True(m.ScalePercent >= 0));
            Assert.Equal(2, s.EdgeExpected);
            Assert.Equal(0, s.EdgeWindows);
            studio.Settings.Edge.AllMonitors = false;
            Assert.Equal(1, DiagnosticsCollector.Collect(studio, modes, TwoMonitors).EdgeExpected);
            Assert.False(s.ModesStarted); // Start() was not called on this VisualizerModes
        });
    }

    [Fact]
    public void AProbeThatThrows_BecomesANote_AndTheRestOfTheSnapshotIsStillFilled()
    {
        DynamicFixtures.Sta(() =>
        {
            var (studio, modes, _, _) = Rig();
            DiagnosticsSnapshot s = DiagnosticsCollector.Collect(studio, modes, () => throw new InvalidOperationException("no displays"));
            Assert.Contains(s.CollectionNotes, n => n.Contains("monitors") && n.Contains("no displays"));
            Assert.NotEmpty(s.AppVersion);
            Assert.Equal("system", s.SourceKind);
            Assert.NotEmpty(DiagnosticsEvaluator.Tests(s)); // the checks still run on what was read
        });
    }

    [Fact]
    public void Collecting_AndTheLiveUpdate_ChangeNoSetting_AndNeverTouchTheSettingsFile()
    {
        DynamicFixtures.Sta(() =>
        {
            var (studio, modes, factory, path) = Rig();
            studio.SelectSource(AudioSourceSelection.Player);
            studio.SaveNow();
            byte[] fileBefore = File.ReadAllBytes(path);
            string settingsBefore = System.Text.Json.JsonSerializer.Serialize(studio.Settings);
            DiagnosticsSnapshot s = DiagnosticsCollector.Collect(studio, modes, TwoMonitors);
            for (int i = 0; i < 5; i++) DiagnosticsCollector.UpdateLive(s, studio, modes);
            Thread.Sleep(900); // a pending save (there should be none) would have happened by now
            Assert.Equal(settingsBefore, System.Text.Json.JsonSerializer.Serialize(studio.Settings));
            Assert.Equal(fileBefore, File.ReadAllBytes(path));
            Assert.Equal(AudioSourceSelection.Player, studio.Analysis.Source);
            Assert.Equal(0, factory.Calls);
            Assert.Equal(0, studio.Analysis.Leases);
        });
    }

    [Fact]
    public void TheLiveUpdate_SeesNewFrames_FromACaptureThatIsAlreadyRunning()
    {
        DynamicFixtures.Sta(() =>
        {
            string path = System.IO.Path.Combine(AudioFixtures.Temp(), "a.json");
            DiagCapture? cap = null;
            var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => cap = new DiagCapture()));
            var modes = new VisualizerModes(studio, () => TwoMonitors(), (_, _) => new FakeSurface(), () => new FakeSurface());
            using IDisposable lease = studio.Analysis.Acquire();
            DiagnosticsSnapshot s = DiagnosticsCollector.Collect(studio, modes, TwoMonitors);
            Assert.True(s.CaptureRunning);
            Assert.Equal(1, s.Leases);
            Assert.False(s.HasFrame);
            cap!.Emit(Beats.Tone(440, 0.4));
            DiagnosticsCollector.UpdateLive(s, studio, modes);
            Assert.True(s.HasFrame);
            Assert.True(s.Hearing);
            Assert.True(s.SpectrumHasEnergy);
            Assert.Equal(DiagStatus.Pass, Diag.Get(s, "fft").Status);
        });
    }

    [Fact]
    public void TheLog_IsReadEvenWhileItIsOpenForWriting_AndOnlyRecentErrorsCount()
    {
        string path = System.IO.Path.Combine(AudioFixtures.Temp(), "app.log");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        DateTime now = new(2026, 11, 26, 12, 0, 0);
        string Line(DateTime t, string level, string msg) => $"{t:yyyy-MM-dd HH:mm:ss} {level} {msg}";
        using (var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)))
        {
            writer.WriteLine(Line(now.AddDays(-30), "ERROR", "ancient failure"));
            writer.WriteLine("   at Some.Stack.Frame()");
            writer.WriteLine(Line(now.AddDays(-1), "INFO ", "fine"));
            writer.WriteLine(Line(now.AddHours(-3), "ERROR", @"first recent failure C:\Users\bob\x.mp4"));
            writer.WriteLine(Line(now.AddHours(-1), "ERROR", "second recent failure"));
            writer.Flush();
            List<string> lines = DiagnosticsCollector.ReadLogLines(path);
            Assert.Equal(6 - 1, lines.Count);
            (int count, string last) = DiagnosticsCollector.RecentErrors(lines, now);
            Assert.Equal(2, count);
            Assert.Equal("second recent failure", last);
        }

        Assert.Empty(DiagnosticsCollector.ReadLogLines(System.IO.Path.Combine(AudioFixtures.Temp(), "missing.log")));
        Assert.Equal((0, ""), DiagnosticsCollector.RecentErrors(new[] { "garbage", "", "short" }, now));
        Assert.Equal(3, DiagnosticsCollector.ReadLogLines(path, 3).Count);
    }

    [Fact]
    public void ThePerAppActivationTest_PassesWhenWindowsAccepts_AndFailsWithAFixWhenItRefuses()
    {
        int pid = -1;
        DiagResult ok = DeepChecks.ProcessLoopbackActivation(p => { pid = p; return new DiagCapture(); }, 10);
        if (AudioSources.ProcessLoopbackSupported())
        {
            Assert.Equal(DiagStatus.Pass, ok.Status);
            Assert.Equal(Environment.ProcessId, pid);
            DiagResult refused = DeepChecks.ProcessLoopbackActivation(_ => throw new InvalidOperationException("access denied"), 10);
            Assert.Equal(DiagStatus.Failed, refused.Status);
            Assert.Contains("access denied", refused.Detail);
            Assert.Contains("Windows Audio", refused.Fix);
        }
        else
        {
            Assert.Equal(DiagStatus.Warning, ok.Status);
            Assert.Equal(-1, pid); // skipped without calling anything
        }
    }
}

public class DiagnosticsViewTests
{
    [Fact]
    public void TheView_ShowsTheLiveLines_AndOneRowPerCheck_WithAClearSummary()
    {
        DynamicFixtures.Sta(() =>
        {
            var view = new DiagnosticsView(collect: () => Diag.Healthy());
            view.Render(Diag.Healthy());
            Assert.Equal(10, view.LineRows);
            Assert.Equal(DiagnosticsEvaluator.Tests(Diag.Healthy()).Count, view.CheckRows);
            Assert.Contains("passed", view.SummaryText);
            List<string> texts = Diag.TextsIn(view).ToList();
            Assert.Contains(texts, t => t == "PASS");
            Assert.Contains(texts, t => t.Contains("Speakers (Test Audio)"));
            Assert.Contains(texts, t => t == "Live status");
            Assert.Contains(texts, t => t == "Checks");
        });
    }

    [Fact]
    public void AFailedCheck_ShowsItsProblemAndItsFixOnScreen()
    {
        DynamicFixtures.Sta(() =>
        {
            DiagnosticsSnapshot s = Diag.Healthy();
            s.OutputName = "";
            var view = new DiagnosticsView();
            view.Render(s);
            List<string> texts = Diag.TextsIn(view).ToList();
            Assert.Contains(texts, t => t == "FAILED");
            Assert.Contains(texts, t => t.StartsWith("What to do: Plug in", StringComparison.Ordinal));
            Assert.Contains("failed", view.SummaryText);
            Assert.Contains(view.Results, r => r.Status == DiagStatus.Failed);
        });
    }

    [Fact]
    public void Refresh_ReadsEverythingAgain_AndShowsTheNewState()
    {
        DynamicFixtures.Sta(() =>
        {
            int calls = 0;
            DiagnosticsSnapshot current = Diag.Healthy();
            var view = new DiagnosticsView(collect: () => { Interlocked.Increment(ref calls); return current; });
            Diag.Pump(view.RefreshAsync());
            Assert.Equal(1, calls);
            Assert.Contains("passed", view.SummaryText);
            Assert.True(view.RefreshButton.IsEnabled);
            Assert.StartsWith("Refreshed at", view.MessageText);

            current = Diag.Healthy();
            current.OutputName = "";
            Diag.Pump(view.RefreshAsync());
            Assert.Equal(2, calls);
            Assert.Contains("failed", view.SummaryText);
            Assert.Equal("", view.Snapshot.OutputName);
        });
    }

    [Fact]
    public void ARefreshThatThrows_IsShownAsANote_NotACrash()
    {
        DynamicFixtures.Sta(() =>
        {
            var view = new DiagnosticsView(collect: () => throw new InvalidOperationException("disk gone"));
            Diag.Pump(view.RefreshAsync());
            Assert.Contains(view.Snapshot.CollectionNotes, n => n.Contains("disk gone"));
            Assert.True(view.RefreshButton.IsEnabled);
            Assert.NotEmpty(view.Results);
        });
    }

    [Fact]
    public void TheDeepTest_RunsOnlyOnRequest_AndItsResultJoinsTheList()
    {
        DynamicFixtures.Sta(() =>
        {
            int deep = 0;
            var view = new DiagnosticsView(collect: () => Diag.Healthy(), deepCheck: () => { Interlocked.Increment(ref deep); return new DiagResult(DeepChecks.ProcessLoopbackId, "Per-app capture activation test", DiagStatus.Pass, "Windows accepted a per-application capture request."); });
            Diag.Pump(view.RefreshAsync());
            Assert.Equal(0, deep); // a refresh never runs it
            int before = view.CheckRows;
            view.DeepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 150 && !view.DeepButton.IsEnabled; i++) { view.Dispatcher.Invoke(() => { }, DispatcherPriority.Background); Thread.Sleep(20); }
            for (int i = 0; i < 50 && view.CheckRows == before; i++) { view.Dispatcher.Invoke(() => { }, DispatcherPriority.Background); Thread.Sleep(20); }
            Assert.Equal(1, deep);
            Assert.Equal(before + 1, view.CheckRows);
            Assert.Contains(view.Results, r => r.Id == DeepChecks.ProcessLoopbackId);
        });
    }

    [Fact]
    public void TheLiveTimer_RunsOnlyWhileThePageIsShown_AndChangesNothingWhenNothingChanged()
    {
        DynamicFixtures.Sta(() =>
        {
            var view = new DiagnosticsView(collect: () => Diag.Healthy());
            Assert.False(view.LiveTimer.IsEnabled);
            Assert.True(view.LiveTimer.Interval >= TimeSpan.FromSeconds(1)); // lightweight
            view.Render(Diag.Healthy());
            string summary = view.SummaryText;
            int rows = view.CheckRows;
            view.Render(Diag.Healthy(), onlyIfChanged: true);
            Assert.Equal(summary, view.SummaryText);
            Assert.Equal(rows, view.CheckRows);
        });
    }

    [Fact]
    public void TheExport_WritesAReadableCleanReportFile_AndCreatesTheFolder()
    {
        DynamicFixtures.Sta(() =>
        {
            DiagnosticsSnapshot s = Diag.Healthy();
            s.OutputName = "";
            var view = new DiagnosticsView(collect: () => s, logLines: () => new[] { $@"2026-11-26 10:00:00 ERROR {Environment.UserName} lost C:\Users\{Environment.UserName}\Videos\holiday film.mp4" });
            view.Render(s);
            string path = System.IO.Path.Combine(AudioFixtures.Temp(), "nested", "report.txt");
            string saved = view.ExportTo(path);
            Assert.True(File.Exists(saved));
            string text = File.ReadAllText(saved);
            Assert.StartsWith("Drift diagnostic report", text);
            Assert.Contains("[FAILED ] Audio output device", text);
            Assert.Contains("What to do:", text);
            Assert.DoesNotContain("holiday film", text);
            if (Environment.UserName.Length >= 3) Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
            Assert.True(new FileInfo(saved).Length < 120_000);
            Assert.True(view.ExportButton.IsEnabled);
        });
    }

    [Fact]
    public void TheButtons_AreThereWithTheNamesTheUserLooksFor()
    {
        DynamicFixtures.Sta(() =>
        {
            var view = new DiagnosticsView();
            Assert.Equal("Refresh diagnostics", view.RefreshButton.Content);
            Assert.Equal("Export report...", view.ExportButton.Content);
            Assert.Equal("Copy report", view.CopyButton.Content);
            Assert.Equal("Test per-app capture", view.DeepButton.Content);
        });
    }

    [Fact]
    public void RealCollection_OnThisMachine_NeverThrows_AndGivesAUsableSnapshot()
    {
        DynamicFixtures.Sta(() =>
        {
            string path = System.IO.Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
            var studio = new AudioStudio(new AudioStudioStore(path), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var modes = new VisualizerModes(studio, () => MonitorHelper.GetMonitors(), (_, _) => throw new InvalidOperationException("no overlay"), () => throw new InvalidOperationException("no overlay"));
            DiagnosticsSnapshot s = DiagnosticsCollector.Collect(studio, modes); // real Windows calls: a CI machine may have no sound card, which is a finding and not an exception
            Assert.NotEmpty(s.AppVersion);
            Assert.True(s.OsBuild > 0);
            Assert.NotEmpty(s.Monitors);
            Assert.All(s.Monitors, m => Assert.True(m.Width > 0 && m.Height > 0));
            Assert.True(s.OutputQueried);
            List<DiagResult> results = DiagnosticsEvaluator.Tests(s);
            Assert.NotEmpty(results);
            Assert.All(results.Where(r => r.Status is DiagStatus.Warning or DiagStatus.Failed), r => Assert.NotEmpty(r.Fix));
            string report = DiagnosticsReport.Build(s, results, Array.Empty<string>(), SettingsStore.FolderPath);
            Assert.Contains("Live status", report);
        });
    }
}
