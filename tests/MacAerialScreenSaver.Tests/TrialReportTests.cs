using MacAerialScreenSaver.Trial;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class ScaleInfoTests
{
    [Fact]
    public void HdVideoOnHdScreen_IsPixelExact()
    {
        ScaleInfo scale = ScaleInfo.Fit(1920, 1080, 1920, 1080);

        Assert.Equal(1.0, scale.Scale, 3);
        Assert.Contains("pixel-exact", scale.Describe());
    }

    [Fact]
    public void SmallVideoOnBigScreen_IsUpscaledAndWarns()
    {
        ScaleInfo scale = ScaleInfo.Fit(1280, 720, 1920, 1080);

        Assert.Equal(1.5, scale.Scale, 3);
        Assert.Equal(1920, scale.ShownWidth);
        Assert.Equal(1080, scale.ShownHeight);
        Assert.Contains("UPSCALED", scale.Describe());
    }

    [Fact]
    public void BigVideoOnSmallScreen_IsDownscaled()
    {
        ScaleInfo scale = ScaleInfo.Fit(3840, 2160, 1920, 1080);

        Assert.Equal(0.5, scale.Scale, 3);
        Assert.Contains("downscaled", scale.Describe());
    }

    [Fact]
    public void Fit_KeepsTheAspectRatio()
    {
        // A wide 2.39:1 clip on a 16:9 screen is limited by width, leaving black bars top and bottom.
        ScaleInfo scale = ScaleInfo.Fit(2390, 1000, 1920, 1080);

        Assert.Equal(1920, scale.ShownWidth);
        Assert.True(scale.ShownHeight < 1080);
    }

    [Fact]
    public void OneToOne_AlwaysHasScaleOne()
    {
        ScaleInfo scale = ScaleInfo.OneToOne(3840, 2160);

        Assert.Equal(1.0, scale.Scale);
        Assert.Equal(3840, scale.ShownWidth);
    }

    [Theory]
    [InlineData(0, 1080, 1920.0, 1080.0)]
    [InlineData(1920, 0, 1920.0, 1080.0)]
    [InlineData(1920, 1080, 0.0, 1080.0)]
    public void MissingSizes_AreInvalid(int vw, int vh, double aw, double ah)
    {
        ScaleInfo scale = ScaleInfo.Fit(vw, vh, aw, ah);

        Assert.False(scale.IsValid);
        Assert.Contains("unknown", scale.Describe());
    }
}

public class TrialReportTests
{
    /// <summary>A WebView2 snapshot with only the video details filled in. Tests add fields with "with".</summary>
    private static TrialSnapshot Web() => new()
    {
        Engine = TrialEngine.WebView2,
        VideoName = "clip.mp4",
        VideoWidth = 1920,
        VideoHeight = 1080,
        Scale = ScaleInfo.Fit(1920, 1080, 1920, 1080),
    };

    [Fact]
    public void UnmeasuredValues_SayNotMeasured_NotZero()
    {
        string text = TrialReport.Build(Web());

        Assert.Contains("STARTUP  : not measured", text);
        Assert.Contains("no loop seen yet", text);
        Assert.Contains("not measured yet", text);   // stutter line: no frames received
    }

    [Fact]
    public void MediaElement_NeverClaimsToMeasureStutter()
    {
        var snapshot = new TrialSnapshot { Engine = TrialEngine.MediaElement, VideoName = "clip.mp4" };

        string text = TrialReport.Build(snapshot);

        Assert.Contains("not measurable", text);
        Assert.Contains("Judge by eye", text);
    }

    [Fact]
    public void MediaElementLoopGap_IsLabelledApproximate()
    {
        var snapshot = new TrialSnapshot
        {
            Engine = TrialEngine.MediaElement,
            VideoName = "clip.mp4",
            Loops = 2,
            LastLoopGapMs = 310,
            WorstLoopGapMs = 450,
        };

        string text = TrialReport.Build(snapshot);

        Assert.Contains("310 ms", text);
        Assert.Contains("450 ms", text);
        Assert.Contains("approximate", text);
    }

    [Fact]
    public void WebViewNumbers_AppearWhenMeasured()
    {
        TrialSnapshot snapshot = Web() with
        {
            StartupMs = 412,
            Frames = 1800,
            SkippedFrames = 3,
            LateFrames = 2,
            WorstLateMs = 41,
            BrowserTotalFrames = 1810,
            BrowserDroppedFrames = 4,
            Loops = 1,
            LastLoopGapMs = 187,
            WorstLoopGapMs = 187,
            Fps = 29.97,
            DurationSeconds = 30,
        };

        string text = TrialReport.Build(snapshot);

        Assert.Contains("412 ms", text);
        Assert.Contains("1800 frames seen; 3 skipped, 2 late", text);
        Assert.Contains("4 dropped of 1810", text);
        Assert.Contains("187 ms", text);
        Assert.Contains("30.0 fps", text);
    }

    [Fact]
    public void AverageBitrate_IsWorkedOutFromFileSizeAndDuration()
    {
        TrialSnapshot snapshot = Web() with { FileBytes = 30_000_000, DurationSeconds = 30, CodecGuess = "HEVC (H.265)" };

        string text = TrialReport.Build(snapshot);

        Assert.Contains("8.0 Mbps average", text);
        Assert.Contains("codec guess from file header: HEVC (H.265)", text);
        Assert.Contains("file 28.6 MB", text);
    }

    [Fact]
    public void Bitrate_IsLeftOut_WhenDurationIsUnknown()
    {
        string text = TrialReport.Build(Web() with { FileBytes = 30_000_000 });

        Assert.DoesNotContain("Mbps", text);
    }

    [Fact]
    public void Capabilities_AreListedWithTheirCaveat()
    {
        TrialSnapshot snapshot = Web() with
        {
            Capabilities = new[]
            {
                new CodecCapability("H.264", true, true, true, null),
                new CodecCapability("HEVC", false, false, false, null),
                new CodecCapability("AV1", false, false, false, "boom"),
            },
        };

        string text = TrialReport.Build(snapshot);

        Assert.Contains("H.264 : supported=yes smooth=yes power-efficient=yes", text);
        Assert.Contains("HEVC  : supported=no", text);
        Assert.Contains("could not check (boom)", text);
        Assert.Contains("browser's estimate", text);
    }

    [Fact]
    public void Errors_AreShown()
    {
        string text = TrialReport.Build(Web() with { Error = "format not supported" });
        Assert.Contains("ERROR    : format not supported", text);
    }

    [Fact]
    public void FullReport_ContainsEnvironmentAndBothEngines()
    {
        string text = TrialReport.BuildFull("Windows 11\nDisplay scaling: 150%", null, Web());

        Assert.Contains("Display scaling: 150%", text);
        Assert.Contains("--- MediaElement ---", text);
        Assert.Contains("not tried in this session", text);
        Assert.Contains("--- WebView2 ---", text);
        Assert.Contains("clip.mp4", text);
    }
}
