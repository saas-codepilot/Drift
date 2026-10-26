namespace MacAerialScreenSaver.Trial;

/// <summary>
/// One presented video frame as reported by the browser's requestVideoFrameCallback:
/// where the frame is in the video, and when it was handed to the compositor.
/// </summary>
internal readonly record struct FrameSample(double MediaTimeSeconds, double PresentTimeMs);

/// <summary>
/// Turns a stream of <see cref="FrameSample"/>s into the numbers the trial reports:
/// loops and the gap each loop causes, skipped frames, and late frames.
/// Everything here is measured from real frame timestamps; nothing is estimated from the video file.
/// </summary>
internal sealed class FrameTimingAnalyzer
{
    // Media time jumping back by more than this means the clip restarted from the beginning.
    private const double LoopJumpSeconds = -0.5;

    // Ignore media-time steps smaller than this (4 ms = faster than 250 fps) when learning the frame interval.
    private const double MinFrameStepSeconds = 0.004;

    private FrameSample? _previous;
    private double _nominalMs = double.PositiveInfinity;

    public int FrameCount { get; private set; }

    public int LoopCount { get; private set; }

    /// <summary>Extra time the picture was frozen at the most recent loop, beyond one normal frame.</summary>
    public double? LastLoopGapMs { get; private set; }

    public double? WorstLoopGapMs { get; private set; }

    /// <summary>Frames the video should have shown but never did (media time skipped ahead).</summary>
    public int SkippedFrames { get; private set; }

    /// <summary>Frames that were shown noticeably later than their place in the video.</summary>
    public int LateFrames { get; private set; }

    public double? WorstLateMs { get; private set; }

    /// <summary>Frame rate worked out from the smallest media-time step seen, or null if unknown yet.</summary>
    public double? EstimatedFps => double.IsInfinity(_nominalMs) ? null : 1000.0 / _nominalMs;

    public void Reset()
    {
        _previous = null;
        _nominalMs = double.PositiveInfinity;
        FrameCount = 0;
        LoopCount = 0;
        LastLoopGapMs = null;
        WorstLoopGapMs = null;
        SkippedFrames = 0;
        LateFrames = 0;
        WorstLateMs = null;
    }

    /// <summary>
    /// Pass a sample whose media time is NaN to say "the video was moved by hand here"
    /// (for example the "jump near the end" button). Frames are not compared across it.
    /// </summary>
    public static FrameSample SeekMarker => new(double.NaN, double.NaN);

    public void Add(FrameSample sample)
    {
        if (double.IsNaN(sample.MediaTimeSeconds))
        {
            _previous = null;
            return;
        }

        FrameCount++;

        if (_previous is { } previous)
        {
            double mediaDeltaSeconds = sample.MediaTimeSeconds - previous.MediaTimeSeconds;
            double presentDeltaMs = sample.PresentTimeMs - previous.PresentTimeMs;

            if (mediaDeltaSeconds < LoopJumpSeconds)
            {
                RecordLoop(presentDeltaMs);
            }
            else if (mediaDeltaSeconds > MinFrameStepSeconds)
            {
                RecordStep(mediaDeltaSeconds * 1000.0, presentDeltaMs);
            }
        }

        _previous = sample;
    }

    private void RecordLoop(double presentDeltaMs)
    {
        LoopCount++;

        double oneFrameMs = double.IsInfinity(_nominalMs) ? 0 : _nominalMs;
        double gap = Math.Max(0, presentDeltaMs - oneFrameMs);

        LastLoopGapMs = gap;
        WorstLoopGapMs = Math.Max(WorstLoopGapMs ?? 0, gap);
    }

    private void RecordStep(double mediaDeltaMs, double presentDeltaMs)
    {
        if (mediaDeltaMs < _nominalMs)
        {
            _nominalMs = mediaDeltaMs;
        }

        if (mediaDeltaMs > _nominalMs * 1.5)
        {
            SkippedFrames += (int)Math.Round(mediaDeltaMs / _nominalMs) - 1;
        }

        double lateByMs = presentDeltaMs - mediaDeltaMs;
        if (lateByMs > Math.Max(8.0, _nominalMs * 0.5))
        {
            LateFrames++;
            WorstLateMs = Math.Max(WorstLateMs ?? 0, lateByMs);
        }
    }
}

/// <summary>
/// WPF's MediaElement says nothing about individual frames, so the loop gap can only be estimated:
/// time how long it takes, after the restart, for the playback position to move forward.
/// If the picture were running normally, position would equal elapsed time; the difference is the stall.
/// This is approximate (it depends on how often the position is polled).
/// Right after a restart the position can still read the old end-of-clip value for a moment, so readings
/// near the end of the clip are ignored; a clip shorter than about 0.5 s can therefore not be measured.
/// </summary>
internal sealed class RestartGapEstimator
{
    /// <summary>Wait until playback has moved this far before judging the gap.</summary>
    public const double MinProgressMs = 100;

    private double? _startedAtMs;
    private double _endPositionMs;

    public bool IsWaiting => _startedAtMs.HasValue;

    /// <param name="nowMs">Current time, in milliseconds on any steady clock.</param>
    /// <param name="endPositionMs">Where the clip ended (its length), used to recognise stale position readings.</param>
    public void Begin(double nowMs, double endPositionMs)
    {
        _startedAtMs = nowMs;
        _endPositionMs = endPositionMs;
    }

    public void Cancel() => _startedAtMs = null;

    public bool TryComplete(double nowMs, double positionMs, out double gapMs)
    {
        gapMs = 0;

        if (_startedAtMs is not { } start)
        {
            return false;
        }

        // Too close to the start: not enough progress to judge. Too close to the end: a stale reading.
        if (positionMs < MinProgressMs || positionMs > _endPositionMs - (2 * MinProgressMs))
        {
            return false;
        }

        gapMs = Math.Max(0, (nowMs - start) - positionMs);
        _startedAtMs = null;
        return true;
    }
}
