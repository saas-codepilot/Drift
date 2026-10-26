using System.Text;

namespace MacAerialScreenSaver.Trial;

internal enum TrialEngine
{
    MediaElement,
    WebView2,
}

/// <summary>What the browser says it can decode at the video's size. It is the browser's estimate, not a guarantee.</summary>
internal sealed record CodecCapability(string Name, bool Supported, bool Smooth, bool PowerEfficient, string? Error);

/// <summary>Everything the trial knows about one engine's run. Null means "not measured".</summary>
internal sealed record TrialSnapshot
{
    public TrialEngine Engine { get; init; }

    public string EngineDetail { get; init; } = "";

    public string VideoName { get; init; } = "";

    public int VideoWidth { get; init; }

    public int VideoHeight { get; init; }

    public double? DurationSeconds { get; init; }

    public double? Fps { get; init; }

    /// <summary>Best guess of the video codec, read from the file header. Null when it could not be guessed.</summary>
    public string? CodecGuess { get; init; }

    public long FileBytes { get; init; }

    public string ScaleMode { get; init; } = "Fit";

    public ScaleInfo Scale { get; init; }

    public double? StartupMs { get; init; }

    public string LoopMode { get; init; } = "";

    public int Loops { get; init; }

    public double? LastLoopGapMs { get; init; }

    public double? WorstLoopGapMs { get; init; }

    // WebView2 only
    public int? Frames { get; init; }

    public int? SkippedFrames { get; init; }

    public int? LateFrames { get; init; }

    public double? WorstLateMs { get; init; }

    public long? BrowserTotalFrames { get; init; }

    public long? BrowserDroppedFrames { get; init; }

    public string? Error { get; init; }

    public IReadOnlyList<CodecCapability> Capabilities { get; init; } = Array.Empty<CodecCapability>();
}

/// <summary>Formats trial results as plain text. Never prints a number that was not measured.</summary>
internal static class TrialReport
{
    public const string NotMeasured = "not measured";

    public static string EngineName(TrialEngine engine) => engine switch
    {
        TrialEngine.MediaElement => "WPF MediaElement (current screen saver engine)",
        TrialEngine.WebView2 => "WebView2 HTML5 video",
        _ => engine.ToString(),
    };

    public static string Build(TrialSnapshot s)
    {
        var sb = new StringBuilder();

        sb.AppendLine($"ENGINE   : {EngineName(s.Engine)}{(string.IsNullOrEmpty(s.EngineDetail) ? "" : " - " + s.EngineDetail)}");
        sb.AppendLine($"VIDEO    : {VideoLine(s)}");
        sb.AppendLine($"SHOWN AT : {s.ScaleMode}: {s.Scale.Describe()}");

        string startupLabel = s.Engine == TrialEngine.MediaElement
            ? "from setting the source until MediaOpened (the first picture time is not available)"
            : "from setting the source until the first frame was drawn";
        sb.AppendLine($"STARTUP  : {Ms(s.StartupMs)} ({startupLabel})");

        sb.AppendLine($"LOOPING  : {LoopLine(s)}");
        sb.AppendLine($"STUTTER  : {StutterLine(s)}");

        if (!string.IsNullOrWhiteSpace(s.Error))
        {
            sb.AppendLine($"ERROR    : {s.Error}");
        }

        if (s.Capabilities.Count > 0)
        {
            sb.AppendLine("DECODE CHECK (browser's estimate at this video size; power-efficient usually means hardware decoding):");
            foreach (CodecCapability c in s.Capabilities)
            {
                sb.AppendLine(c.Error is not null
                    ? $"  {c.Name,-6}: could not check ({c.Error})"
                    : $"  {c.Name,-6}: supported={YesNo(c.Supported)} smooth={YesNo(c.Smooth)} power-efficient={YesNo(c.PowerEfficient)}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>The text the user pastes back: environment first, then each engine that has been tried.</summary>
    public static string BuildFull(string environmentText, TrialSnapshot? mediaElement, TrialSnapshot? webView2)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== MacAerialScreenSaver playback trial ===");
        sb.AppendLine(environmentText.TrimEnd());
        sb.AppendLine();
        sb.AppendLine("--- MediaElement ---");
        sb.AppendLine(mediaElement is null ? "not tried in this session" : Build(mediaElement));
        sb.AppendLine();
        sb.AppendLine("--- WebView2 ---");
        sb.AppendLine(webView2 is null ? "not tried in this session" : Build(webView2));
        return sb.ToString().TrimEnd();
    }

    private static string VideoLine(TrialSnapshot s)
    {
        if (s.VideoWidth <= 0 || s.VideoHeight <= 0)
        {
            return $"{s.VideoName} - size {NotMeasured} yet";
        }

        string fps = s.Fps is { } f ? FormattableString.Invariant($", about {f:0.0} fps") : "";
        string duration = s.DurationSeconds is { } d ? FormattableString.Invariant($", {d:0.0} s long") : "";
        string size = s.FileBytes > 0 ? $", file {VideoSupport.FormatFileSize(s.FileBytes)}" : "";

        string rate = "";
        if (s.FileBytes > 0 && s.DurationSeconds is { } seconds && seconds > 0)
        {
            double mbps = s.FileBytes * 8.0 / seconds / 1_000_000.0;
            rate = FormattableString.Invariant($", {mbps:0.0} Mbps average (whole file, audio included)");
        }

        string codec = string.IsNullOrWhiteSpace(s.CodecGuess) ? "" : $", codec guess from file header: {s.CodecGuess}";

        return $"{s.VideoName} - {s.VideoWidth}x{s.VideoHeight}{fps}{duration}{size}{rate}{codec}";
    }

    private static string LoopLine(TrialSnapshot s)
    {
        string mode = string.IsNullOrEmpty(s.LoopMode) ? "" : $"[{s.LoopMode}] ";

        if (s.Loops == 0)
        {
            return $"{mode}no loop seen yet (wait for the clip to end)";
        }

        string kind = s.Engine == TrialEngine.MediaElement
            ? "approximate, from the playback position, roughly +/- 20 ms"
            : "measured from frame timestamps: extra time the last frame stayed on screen";

        return $"{mode}{s.Loops} loop(s); last gap {Ms(s.LastLoopGapMs)}, worst gap {Ms(s.WorstLoopGapMs)} ({kind})";
    }

    private static string StutterLine(TrialSnapshot s)
    {
        if (s.Engine == TrialEngine.MediaElement)
        {
            return "not measurable - MediaElement exposes no frame statistics. Judge by eye.";
        }

        if (s.Frames is null)
        {
            return $"{NotMeasured} yet";
        }

        string browser = s.BrowserTotalFrames is { } total && s.BrowserDroppedFrames is { } dropped
            ? $"browser counts {dropped} dropped of {total} frames"
            : "browser frame counts not available";

        string worst = s.WorstLateMs is { } w ? FormattableString.Invariant($" (worst {w:0} ms late)") : "";

        return $"{s.Frames} frames seen; {s.SkippedFrames ?? 0} skipped, {s.LateFrames ?? 0} late{worst}; {browser}";
    }

    private static string Ms(double? value) =>
        value is { } v ? FormattableString.Invariant($"{v:0} ms") : NotMeasured;

    private static string YesNo(bool value) => value ? "yes" : "no";
}
