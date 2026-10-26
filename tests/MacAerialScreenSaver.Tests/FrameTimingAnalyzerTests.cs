using MacAerialScreenSaver.Trial;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class FrameTimingAnalyzerTests
{
    private const double FrameMs = 1000.0 / 30.0;

    /// <summary>Feeds a perfectly steady 30 fps clip: frame i is at media time i/30 and shown 33.3 ms after the last.</summary>
    private static double FeedSteady(FrameTimingAnalyzer analyzer, int startFrame, int count, double startPresentMs)
    {
        double present = startPresentMs;
        for (int i = 0; i < count; i++)
        {
            analyzer.Add(new FrameSample((startFrame + i) / 30.0, present));
            present += FrameMs;
        }

        return present;
    }

    [Fact]
    public void SteadyPlayback_ReportsNoProblems()
    {
        var analyzer = new FrameTimingAnalyzer();
        FeedSteady(analyzer, 0, 90, 1000);

        Assert.Equal(90, analyzer.FrameCount);
        Assert.Equal(0, analyzer.LoopCount);
        Assert.Equal(0, analyzer.SkippedFrames);
        Assert.Equal(0, analyzer.LateFrames);
        Assert.Null(analyzer.LastLoopGapMs);
    }

    [Fact]
    public void FrameRate_IsLearnedFromTheFrames()
    {
        var analyzer = new FrameTimingAnalyzer();
        FeedSteady(analyzer, 0, 30, 0);

        Assert.NotNull(analyzer.EstimatedFps);
        Assert.Equal(30.0, analyzer.EstimatedFps!.Value, 1);
    }

    [Fact]
    public void FrameRate_IsUnknownBeforeTwoFrames()
    {
        var analyzer = new FrameTimingAnalyzer();
        analyzer.Add(new FrameSample(0, 0));

        Assert.Null(analyzer.EstimatedFps);
    }

    [Fact]
    public void LoopWithAStall_ReportsTheExtraGap()
    {
        var analyzer = new FrameTimingAnalyzer();
        double next = FeedSteady(analyzer, 0, 90, 1000);

        // The clip restarts, but the picture stays frozen for an extra 250 ms first.
        FeedSteady(analyzer, 0, 30, next + 250);

        Assert.Equal(1, analyzer.LoopCount);
        Assert.NotNull(analyzer.LastLoopGapMs);
        Assert.Equal(250.0, analyzer.LastLoopGapMs!.Value, 0);
        Assert.Equal(250.0, analyzer.WorstLoopGapMs!.Value, 0);
    }

    [Fact]
    public void SeamlessLoop_ReportsAlmostNoGap()
    {
        var analyzer = new FrameTimingAnalyzer();
        double next = FeedSteady(analyzer, 0, 90, 1000);
        FeedSteady(analyzer, 0, 30, next);

        Assert.Equal(1, analyzer.LoopCount);
        Assert.True(analyzer.LastLoopGapMs < 1.0, $"gap was {analyzer.LastLoopGapMs}");
    }

    [Fact]
    public void TwoLoops_KeepTheWorstGap()
    {
        var analyzer = new FrameTimingAnalyzer();
        double next = FeedSteady(analyzer, 0, 90, 0);
        next = FeedSteady(analyzer, 0, 90, next + 400);   // first loop: 400 ms stall
        FeedSteady(analyzer, 0, 90, next + 100);          // second loop: 100 ms stall

        Assert.Equal(2, analyzer.LoopCount);
        Assert.Equal(100.0, analyzer.LastLoopGapMs!.Value, 0);
        Assert.Equal(400.0, analyzer.WorstLoopGapMs!.Value, 0);
    }

    [Fact]
    public void MissingFrames_AreCountedAsSkipped()
    {
        var analyzer = new FrameTimingAnalyzer();
        double present = 0;
        for (int i = 0; i < 60; i++)
        {
            // Frames 20 and 21 never get shown, but time keeps moving on schedule.
            if (i != 20 && i != 21)
            {
                analyzer.Add(new FrameSample(i / 30.0, present));
            }

            present += FrameMs;
        }

        Assert.Equal(2, analyzer.SkippedFrames);
        Assert.Equal(0, analyzer.LateFrames);
    }

    [Fact]
    public void ADelayedFrame_IsCountedAsLate()
    {
        var analyzer = new FrameTimingAnalyzer();
        double present = 0;
        for (int i = 0; i < 60; i++)
        {
            if (i == 30)
            {
                present += 80; // this frame shows up 80 ms late, and later frames follow on their normal spacing
            }

            analyzer.Add(new FrameSample(i / 30.0, present));
            present += FrameMs;
        }

        Assert.Equal(1, analyzer.LateFrames);
        Assert.Equal(80.0, analyzer.WorstLateMs!.Value, 0);
        Assert.Equal(0, analyzer.SkippedFrames);
    }

    [Fact]
    public void SeekMarker_PreventsAFalseSkipCount()
    {
        var analyzer = new FrameTimingAnalyzer();
        FeedSteady(analyzer, 0, 30, 0);

        analyzer.Add(FrameTimingAnalyzer.SeekMarker);   // the user jumped ahead by hand
        FeedSteady(analyzer, 300, 30, 5000);

        Assert.Equal(60, analyzer.FrameCount);
        Assert.Equal(0, analyzer.SkippedFrames);
        Assert.Equal(0, analyzer.LoopCount);
    }

    [Fact]
    public void SeekMarker_IsNotCountedAsAFrame()
    {
        var analyzer = new FrameTimingAnalyzer();
        analyzer.Add(FrameTimingAnalyzer.SeekMarker);

        Assert.Equal(0, analyzer.FrameCount);
    }

    [Fact]
    public void LoopAfterAJump_IsStillDetected()
    {
        var analyzer = new FrameTimingAnalyzer();
        FeedSteady(analyzer, 0, 30, 0);
        analyzer.Add(FrameTimingAnalyzer.SeekMarker);
        double next = FeedSteady(analyzer, 270, 30, 5000);   // plays to the end of a 10 s clip
        FeedSteady(analyzer, 0, 30, next + 120);             // loops with a 120 ms stall

        Assert.Equal(1, analyzer.LoopCount);
        Assert.Equal(120.0, analyzer.LastLoopGapMs!.Value, 0);
    }

    [Fact]
    public void Reset_ClearsEverything()
    {
        var analyzer = new FrameTimingAnalyzer();
        double next = FeedSteady(analyzer, 0, 60, 0);
        FeedSteady(analyzer, 0, 10, next + 300);

        analyzer.Reset();

        Assert.Equal(0, analyzer.FrameCount);
        Assert.Equal(0, analyzer.LoopCount);
        Assert.Null(analyzer.LastLoopGapMs);
        Assert.Null(analyzer.EstimatedFps);
    }
}

public class RestartGapEstimatorTests
{
    // A 10 second clip: it ends at 10000 ms.
    private const double EndMs = 10_000;

    [Fact]
    public void NotWaiting_UntilStarted()
    {
        var estimator = new RestartGapEstimator();
        Assert.False(estimator.IsWaiting);
        Assert.False(estimator.TryComplete(1000, 500, out _));
    }

    [Fact]
    public void WaitsUntilPlaybackHasMovedForward()
    {
        var estimator = new RestartGapEstimator();
        estimator.Begin(1000, EndMs);

        Assert.False(estimator.TryComplete(1050, 0, out _));
        Assert.False(estimator.TryComplete(1100, 40, out _));
        Assert.True(estimator.IsWaiting);
    }

    [Fact]
    public void Gap_IsElapsedTimeMinusPlaybackProgress()
    {
        var estimator = new RestartGapEstimator();
        estimator.Begin(1000, EndMs);

        // 450 ms have passed but the video has only advanced 120 ms: it stalled for about 330 ms.
        Assert.True(estimator.TryComplete(1450, 120, out double gap));

        Assert.Equal(330.0, gap, 0);
        Assert.False(estimator.IsWaiting);
    }

    [Fact]
    public void NoStall_GivesAGapOfZero()
    {
        var estimator = new RestartGapEstimator();
        estimator.Begin(0, EndMs);

        Assert.True(estimator.TryComplete(150, 150, out double gap));
        Assert.Equal(0.0, gap);
    }

    [Fact]
    public void StalePositionNearTheEnd_IsIgnored_NotReportedAsAZeroGap()
    {
        var estimator = new RestartGapEstimator();
        estimator.Begin(1000, EndMs);

        // MediaElement can keep reporting the old end-of-clip position for a moment after the restart.
        Assert.False(estimator.TryComplete(1020, 10_000, out _));
        Assert.False(estimator.TryComplete(1040, 9_900, out _));
        Assert.True(estimator.IsWaiting);

        // Then the position really resets and playback is measured normally.
        Assert.True(estimator.TryComplete(1500, 150, out double gap));
        Assert.Equal(350.0, gap, 0);
    }

    [Fact]
    public void Cancel_StopsWaiting()
    {
        var estimator = new RestartGapEstimator();
        estimator.Begin(0, EndMs);
        estimator.Cancel();

        Assert.False(estimator.IsWaiting);
    }
}
