using System.IO;
using System.Text.Json;
using Drift.Library;

namespace Drift.Playback;

// Everything in this file is plain logic with no window, no browser and no disk access unless a folder is passed in,
// so it is unit tested. The player page and the windows only apply what these classes decide.

// ---------------------------------------------------------------- transitions

/// <summary>One way of changing from one video to the next.</summary>
internal sealed record TransitionStyle(string Id, string Name, string Description);

/// <summary>
/// What the page does for one transition. <see cref="Overlap"/> true means the next video fades in over the old one
/// (no black at all); false means the old one fades out, there is a short moment of black, then the next fades in.
/// </summary>
internal sealed record TransitionPlan(string Style, bool Overlap, double OutSeconds, double HoldSeconds, double InSeconds, double OverlayPeak, string Ease)
{
    public bool IsCut => TotalSeconds <= 0;

    /// <summary>How long the whole change takes.</summary>
    public double TotalSeconds => Overlap ? InSeconds : OutSeconds + HoldSeconds + InSeconds;

    /// <summary>How long before the end of a clip the transition has to begin.</summary>
    public double LeadSeconds => Overlap ? (InSeconds > 0 ? InSeconds : 0.1) : OutSeconds + HoldSeconds;
}

internal static class TransitionStyles
{
    public const string Crossfade = "crossfade";
    public const string Dissolve = "dissolve";
    public const string DimOverlay = "dim";
    public const string FadeBlack = "fadeblack";
    public const string DipBlack = "dip";
    public const string Cut = "cut";

    public static readonly IReadOnlyList<TransitionStyle> All = new[]
    {
        new TransitionStyle(Crossfade, "Smooth crossfade", "The next video fades in over the end of the current one. No black at all."),
        new TransitionStyle(Dissolve, "Slow cinematic dissolve", "Like the crossfade, but longer and softer at both ends."),
        new TransitionStyle(DimOverlay, "Crossfade with a dark veil", "A crossfade where the picture dims a little halfway through, which hides the swap."),
        new TransitionStyle(FadeBlack, "Fade through black", "The video fades to black, then the next one fades up from black."),
        new TransitionStyle(DipBlack, "Dip to black", "Like fade through black, with a short pause on black in between."),
        new TransitionStyle(Cut, "Instant cut", "No transition. The next video simply starts."),
    };

    public static string Normalize(string? id) =>
        All.FirstOrDefault(s => string.Equals(s.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase))?.Id ?? Crossfade;

    public static string NameOf(string? id) => All.First(s => s.Id == Normalize(id)).Name;

    /// <summary>The timings for a style and a duration in seconds (0 to 8). A duration of 0 is always a cut.</summary>
    public static TransitionPlan Plan(string? style, double seconds)
    {
        string id = Normalize(style);
        double d = double.IsNaN(seconds) ? 0 : Math.Clamp(seconds, 0, 8);
        if (d < 0.05 || id == Cut)
        {
            return new TransitionPlan(Cut, true, 0, 0, 0, 0, "linear");
        }

        return id switch
        {
            Dissolve => new TransitionPlan(id, true, 0, 0, Math.Clamp(Math.Max(d, 2) * 1.5, 3, 12), 0, "cubic-bezier(.4,0,.2,1)"),
            DimOverlay => new TransitionPlan(id, true, 0, 0, d, 0.5, "ease-in-out"),
            FadeBlack => new TransitionPlan(id, false, d / 2, 0, d / 2, 0, "ease-in-out"),
            DipBlack => new TransitionPlan(id, false, d * 0.4, Math.Min(0.5, d * 0.2), d * 0.4, 0, "ease-in-out"),
            _ => new TransitionPlan(Crossfade, true, 0, 0, d, 0, "linear"),
        };
    }
}

// ---------------------------------------------------------------- order of playback

internal static class PlayOrders
{
    public const string Smart = "smart";
    public const string Random = "random";
    public const string Sequential = "sequential";

    public static string Normalize(string? order, bool legacyShuffle)
    {
        string o = (order ?? "").Trim().ToLowerInvariant();
        return o is Smart or Random or Sequential ? o : (legacyShuffle ? Smart : Sequential);
    }
}

/// <summary>
/// Smart shuffle: a random order for one pass through the playlist in which the videos played most recently (also in
/// earlier sessions) come last, oldest first, and the video that just played never comes first.
/// </summary>
internal static class SmartShuffle
{
    public static int[] Order(IReadOnlyList<string> ids, IReadOnlyList<string> recentOldestFirst, string? lastId, Random random)
    {
        int n = ids.Count;
        if (n == 0)
        {
            return Array.Empty<int>();
        }

        // Only the most recent half counts as "recent", otherwise a short playlist would turn into a fixed rotation.
        int window = n / 2;
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> tail = recentOldestFirst.Reverse().Distinct(StringComparer.OrdinalIgnoreCase).Take(window).Reverse();
        foreach (string id in tail)
        {
            rank[id] = rank.Count;
        }

        List<int> fresh = Enumerable.Range(0, n).Where(i => !rank.ContainsKey(ids[i])).ToList();
        List<int> recent = Enumerable.Range(0, n).Where(i => rank.ContainsKey(ids[i])).OrderBy(i => rank[ids[i]]).ToList();
        Shuffle(fresh, random);

        var order = fresh.Concat(recent).ToArray();
        if (n > 1 && lastId is not null && string.Equals(ids[order[0]], lastId, StringComparison.OrdinalIgnoreCase))
        {
            int swapWith = fresh.Count > 1 ? random.Next(1, fresh.Count) : random.Next(1, n);
            (order[0], order[swapWith]) = (order[swapWith], order[0]);
        }

        return order;
    }

    public static void Shuffle<T>(IList<T> list, Random random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}

/// <summary>
/// Hands out playlist positions: in order, shuffled, or smart-shuffled. Every video plays once per pass. Positions the
/// caller cannot use (missing file, failed too often) are skipped; when none is usable it answers -1 instead of looping.
/// </summary>
internal sealed class PlaybackSequencer
{
    private readonly IReadOnlyList<string> _ids;
    private readonly string _order;
    private readonly Random _random;
    private readonly Func<IReadOnlyList<string>> _recent;
    private int[] _pass = Array.Empty<int>();
    private int _position;
    private string? _lastId;

    public PlaybackSequencer(IReadOnlyList<string> ids, string order, Random? random = null, Func<IReadOnlyList<string>>? recent = null)
    {
        _ids = ids;
        _order = PlayOrders.Normalize(order, false);
        _random = random ?? new Random();
        _recent = recent ?? (() => Array.Empty<string>());
        _position = int.MaxValue;
    }

    public int Count => _ids.Count;

    public int Next(Func<int, bool>? usable = null)
    {
        for (int tries = 0; tries < _ids.Count; tries++)
        {
            if (_position >= _pass.Length)
            {
                NewPass();
                if (_pass.Length == 0)
                {
                    return -1;
                }
            }

            int index = _pass[_position++];
            if (usable is null || usable(index))
            {
                _lastId = _ids[index];
                return index;
            }
        }

        return -1;
    }

    private void NewPass()
    {
        int n = _ids.Count;
        switch (_order)
        {
            case PlayOrders.Sequential:
                _pass = Enumerable.Range(0, n).ToArray();
                break;
            case PlayOrders.Random:
                var all = Enumerable.Range(0, n).ToList();
                SmartShuffle.Shuffle(all, _random);
                if (n > 1 && _lastId is not null && string.Equals(_ids[all[0]], _lastId, StringComparison.OrdinalIgnoreCase))
                {
                    int swap = _random.Next(1, n);
                    (all[0], all[swap]) = (all[swap], all[0]);
                }

                _pass = all.ToArray();
                break;
            default:
                _pass = SmartShuffle.Order(_ids, _recent(), _lastId, _random);
                break;
        }

        _position = 0;
    }
}

/// <summary>
/// What was played lately (so the next session starts with something else) and what has really played on this PC.
/// Lives in its own small file; a damaged or missing file simply means an empty history.
/// </summary>
internal sealed class PlayHistory
{
    public const int MaxRecent = 200;
    private readonly object _gate = new();
    private readonly string? _path;
    private List<string> _recent = new();
    private Dictionary<string, string> _verified = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Data
    {
        public List<string> Recent { get; set; } = new();
        public Dictionary<string, string> Verified { get; set; } = new();
    }

    public PlayHistory(string? path = null) => _path = path;

    public static string DefaultPath => Path.Combine(SettingsStore.FolderPath, "playback-history.json");

    public static PlayHistory Load(string? path = null)
    {
        var history = new PlayHistory(path ?? DefaultPath);
        try
        {
            if (File.Exists(history._path))
            {
                Data? data = JsonSerializer.Deserialize<Data>(File.ReadAllText(history._path!));
                if (data is not null)
                {
                    history._recent = (data.Recent ?? new()).Where(s => !string.IsNullOrWhiteSpace(s)).TakeLast(MaxRecent).ToList();
                    history._verified = new Dictionary<string, string>(data.Verified ?? new(), StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Info("The playback history could not be read and was reset: " + ex.Message);
        }

        return history;
    }

    /// <summary>Forgets what played recently (the "verified" notes stay).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _recent.Clear();
            SaveLocked();
        }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<string> Recent
    {
        get
        {
            lock (_gate)
            {
                return _recent.ToList();
            }
        }
    }

    /// <summary>"3840x2160 @ 30 fps" for videos that have played on this PC.</summary>
    public string? VerifiedText(string id)
    {
        lock (_gate)
        {
            return _verified.TryGetValue(id, out string? text) ? text : null;
        }
    }

    public void RecordPlayed(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        lock (_gate)
        {
            _recent.RemoveAll(r => string.Equals(r, id, StringComparison.OrdinalIgnoreCase));
            _recent.Add(id);
            if (_recent.Count > MaxRecent)
            {
                _recent.RemoveRange(0, _recent.Count - MaxRecent);
            }

            SaveLocked();
        }
    }

    public void RecordVerified(string id, int width, int height, double fps)
    {
        if (string.IsNullOrWhiteSpace(id) || width <= 0 || height <= 0)
        {
            return;
        }

        string text = fps > 0 ? $"{width}x{height} @ {fps:0} fps" : $"{width}x{height}";
        lock (_gate)
        {
            if (_verified.TryGetValue(id, out string? old) && old == text)
            {
                return;
            }

            if (fps <= 0 && old is not null && old.StartsWith($"{width}x{height}", StringComparison.Ordinal))
            {
                return; // keep the text that has the frame rate
            }

            _verified[id] = text;
            SaveLocked();
        }
    }

    private void SaveLocked()
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Data { Recent = _recent, Verified = new Dictionary<string, string>(_verified) }));
            File.Move(temp, _path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The history is a convenience; failing to write it must never disturb playback.
            AppLog.Info("The playback history could not be saved: " + ex.Message);
        }
    }
}

// ---------------------------------------------------------------- picture placement

internal static class DisplayModes
{
    public const string Fill = "fill";
    public const string Fit = "fit";
    public const string Original = "original";
    public const string SmartCrop = "smartcrop";

    public static readonly IReadOnlyList<(string Id, string Name, string Description)> All = new[]
    {
        (Fill, "Fill the screen", "Covers every pixel and keeps the shape. The edges are cropped when the shapes differ."),
        (SmartCrop, "Smart crop", "Fills the screen, but a video that would lose more than a quarter of its picture is shown whole instead."),
        (Fit, "Fit the whole picture", "Shows the entire frame, with black bars when the shapes differ."),
        (Original, "Original size", "Never enlarges the video. Small videos stay small, centred on black."),
    };

    public static string Normalize(string? mode, bool legacyFill)
    {
        string m = (mode ?? "").Trim().ToLowerInvariant();
        return All.Any(a => a.Id == m) ? m : (legacyFill ? Fill : Fit);
    }
}

internal readonly record struct VideoRect(double X, double Y, double Width, double Height);

internal static class DisplayMath
{
    /// <summary>Share of the picture that "fill" would cut off (0 when the shapes match).</summary>
    public static double CropFraction(double srcW, double srcH, double boxW, double boxH)
    {
        if (!(srcW > 0 && srcH > 0 && boxW > 0 && boxH > 0))
        {
            return 0;
        }

        double scale = Math.Max(boxW / srcW, boxH / srcH);
        return Math.Clamp(1 - boxW * boxH / (srcW * scale * srcH * scale), 0, 1);
    }

    /// <summary>The mode that is really used: smart crop becomes "fit" when filling would cut away too much.</summary>
    public static string Effective(string mode, double srcW, double srcH, double boxW, double boxH, double smartCropMax = 0.25) =>
        mode == DisplayModes.SmartCrop ? (CropFraction(srcW, srcH, boxW, boxH) > smartCropMax ? DisplayModes.Fit : DisplayModes.Fill) : mode;

    /// <summary>Where the picture is drawn inside the box (a size larger than the box means the rest is cropped). Never stretches.</summary>
    public static VideoRect Place(double srcW, double srcH, double boxW, double boxH, string mode, double cropXPercent = 50, double cropYPercent = 50, double smartCropMax = 0.25)
    {
        if (!(srcW > 0 && srcH > 0 && boxW > 0 && boxH > 0))
        {
            return new VideoRect(0, 0, Math.Max(0, boxW), Math.Max(0, boxH));
        }

        string effective = Effective(mode, srcW, srcH, boxW, boxH, smartCropMax);
        double fillScale = Math.Max(boxW / srcW, boxH / srcH);
        double fitScale = Math.Min(boxW / srcW, boxH / srcH);
        double scale = effective switch
        {
            DisplayModes.Fit => fitScale,
            DisplayModes.Original => Math.Min(1.0, fitScale),
            _ => fillScale,
        };

        double w = srcW * scale, h = srcH * scale;
        double fx = effective == DisplayModes.Fill ? Math.Clamp(cropXPercent, 0, 100) / 100 : 0.5;
        double fy = effective == DisplayModes.Fill ? Math.Clamp(cropYPercent, 0, 100) / 100 : 0.5;
        return new VideoRect((boxW - w) * fx, (boxH - h) * fy, w, h);
    }

    /// <summary>CSS filter text for brightness, contrast, saturation (percent, 100 = unchanged) and warmth (0 to 30). Empty when nothing changes, so the browser does no extra work.</summary>
    public static string FilterCss(double brightness, double contrast, double saturation, double warmth)
    {
        var parts = new List<string>();
        if (Math.Abs(brightness - 100) >= 0.5) parts.Add(F("brightness", brightness / 100));
        if (Math.Abs(contrast - 100) >= 0.5) parts.Add(F("contrast", contrast / 100));
        if (Math.Abs(saturation - 100) >= 0.5) parts.Add(F("saturate", saturation / 100));
        if (warmth >= 0.5) parts.Add(F("sepia", warmth / 100));
        return string.Join(' ', parts);

        static string F(string name, double v) => name + "(" + v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ")";
    }
}

// ---------------------------------------------------------------- quality and compatibility

internal sealed record Compatibility(string Level, string Text);

internal static class VideoQuality
{
    /// <summary>"4K", "1440p", "1080p", "720p" or "SD" by the longer side of the picture ("" when unknown).</summary>
    public static string Tier(int width, int height)
    {
        int side = Math.Max(width, height);
        return side switch
        {
            <= 0 => "",
            >= 3600 => "4K",
            >= 2400 => "1440p",
            >= 1800 => "1080p",
            >= 1200 => "720p",
            _ => "SD",
        };
    }

    /// <summary>"3840x2160 (4K), 30 fps, H.264"; parts that are unknown are left out.</summary>
    public static string Describe(int width, int height, double fps, string? codec)
    {
        var parts = new List<string>();
        if (width > 0 && height > 0)
        {
            parts.Add($"{width}x{height} ({Tier(width, height)})");
        }

        if (fps > 0)
        {
            parts.Add($"{fps:0.#} fps");
        }

        if (!string.IsNullOrWhiteSpace(codec))
        {
            parts.Add(Pretty(codec));
        }

        return parts.Count == 0 ? "No details known yet" : string.Join(", ", parts);
    }

    public static string Pretty(string codec) => codec.Trim().ToLowerInvariant() switch
    {
        "h264" or "avc" or "avc1" => "H.264",
        "hevc" or "h265" => "HEVC (H.265)",
        "vp9" => "VP9",
        "vp8" => "VP8",
        "av1" => "AV1",
        var other => other.ToUpperInvariant(),
    };

    /// <summary>
    /// An honest guess from the file type and codec. Only a video that has really played here counts as "verified".
    /// Nothing here promises smooth 4K: that depends on the graphics card, which the app cannot measure in advance.
    /// </summary>
    public static Compatibility Check(string? path, string? codec, int width, int height, string? verifiedText)
    {
        if (!string.IsNullOrEmpty(verifiedText))
        {
            return new Compatibility("verified", "Played on this PC at " + verifiedText + ".");
        }

        if (!string.IsNullOrEmpty(path) && !MediaFormats.CanPlayWithMediaElement(path) && !MediaFormats.CanPlayWithWebEngine(path))
        {
            return new Compatibility("unsupported", "This file type is not supported.");
        }

        string c = (codec ?? "").Trim().ToLowerInvariant();
        bool big = Math.Max(width, height) >= 3600;
        string heavy = big ? " At 4K it also needs a capable graphics card." : "";
        return c switch
        {
            "" => new Compatibility("unknown", "Not played on this PC yet." + heavy),
            "h264" or "avc" or "avc1" => new Compatibility("good", "H.264 plays on almost every Windows PC." + heavy),
            "vp9" or "vp8" => new Compatibility("good", "Plays with the web engine (WebView2); the basic player cannot play it." + heavy),
            "av1" => new Compatibility("depends", "AV1 needs a recent graphics card or a software decoder. Older PCs may stutter." + heavy),
            "hevc" or "h265" => new Compatibility("depends", "HEVC may need the free HEVC video extension from Microsoft." + heavy),
            _ => new Compatibility("unknown", "Not played on this PC yet." + heavy),
        };
    }
}

// ---------------------------------------------------------------- audio

internal static class AudioPlan
{
    /// <summary>True when this video must play without sound: audio is off, this monitor is silent, or the video is on the silent list.</summary>
    public static bool IsSilent(SaverSettings s, string videoId, bool monitorPlaysAudio) =>
        s.Muted || !monitorPlaysAudio || s.SilentVideoIds.Contains(videoId, StringComparer.OrdinalIgnoreCase);

    public static double VolumeFor(SaverSettings s, string videoId, bool monitorPlaysAudio) =>
        IsSilent(s, videoId, monitorPlaysAudio) ? 0 : Math.Clamp(s.Volume, 0, 1);

    public static string StateText(SaverSettings s)
    {
        if (s.Muted)
        {
            return "Sound is off. This is the default; nothing plays.";
        }

        string text = $"Sound is on at {Math.Round(s.Volume * 100):0}%, on the main monitor.";
        return s.SilentVideoIds.Count > 0 ? text + $" {s.SilentVideoIds.Count} video(s) are kept silent." : text;
    }

    /// <summary>The volume at one moment of a fade: 0 at the start, 1 at the end, in 0..1.</summary>
    public static double FadeLevel(double elapsedSeconds, double durationSeconds) =>
        durationSeconds <= 0 ? 1 : Math.Clamp(elapsedSeconds / durationSeconds, 0, 1);
}

// ---------------------------------------------------------------- recovery

/// <summary>
/// Decides how far automatic recovery goes. Restarting the player is allowed a few times in a window of time with
/// growing pauses, a video that failed twice is skipped for the rest of the session, and after that the app stops trying.
/// </summary>
internal sealed class PlaybackHealth
{
    private readonly Func<DateTime> _clock;
    private readonly int _maxRestarts;
    private readonly TimeSpan _window;
    private readonly int _maxFailuresPerVideo;
    private readonly List<DateTime> _restarts = new();
    private readonly Dictionary<string, int> _failures = new(StringComparer.OrdinalIgnoreCase);

    public PlaybackHealth(Func<DateTime>? clock = null, int maxRestarts = 3, TimeSpan? window = null, int maxFailuresPerVideo = 2)
    {
        _clock = clock ?? (() => DateTime.UtcNow);
        _maxRestarts = maxRestarts;
        _window = window ?? TimeSpan.FromMinutes(10);
        _maxFailuresPerVideo = maxFailuresPerVideo;
    }

    public int RestartsInWindow
    {
        get
        {
            Prune();
            return _restarts.Count;
        }
    }

    /// <summary>True when the player may be restarted now; <paramref name="delay"/> is how long to wait first (0.5 s, 2 s, 5 s).</summary>
    public bool TryRestart(out TimeSpan delay)
    {
        Prune();
        delay = TimeSpan.Zero;
        if (_restarts.Count >= _maxRestarts)
        {
            return false;
        }

        delay = TimeSpan.FromSeconds(_restarts.Count switch { 0 => 0.5, 1 => 2, _ => 5 });
        _restarts.Add(_clock());
        return true;
    }

    public void VideoFailed(string id)
    {
        _failures[id] = _failures.GetValueOrDefault(id) + 1;
    }

    public void VideoPlayed(string id) => _failures.Remove(id);

    public bool ShouldSkip(string id) => _failures.GetValueOrDefault(id) >= _maxFailuresPerVideo;

    private void Prune()
    {
        DateTime cutoff = _clock() - _window;
        _restarts.RemoveAll(t => t < cutoff);
    }
}

/// <summary>
/// Notices when the screen saver ended without closing normally (crash, killed process). After two such runs in a row
/// the next run starts in the basic player, and a run that ends normally clears the count again.
/// </summary>
internal sealed class CrashGuard
{
    public const int SafeModeAfter = 2;
    private readonly string _file;

    public CrashGuard(string folder) => _file = Path.Combine(folder, "saver-running.txt");

    /// <summary>Marks a run as started. Returns how many runs in a row ended without closing normally before this one.</summary>
    public int Begin()
    {
        int unclean = 0;
        try
        {
            if (File.Exists(_file))
            {
                unclean = int.TryParse(File.ReadAllText(_file).Trim(), out int before) ? Math.Max(0, before) + 1 : 1;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, unclean.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        return unclean;
    }

    /// <summary>Marks a normal close.</summary>
    public void End()
    {
        try
        {
            File.Delete(_file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a left-over marker only counts one unclean run.
        }
    }

    public static bool UseSafeMode(int uncleanRuns) => uncleanRuns >= SafeModeAfter;
}

/// <summary>
/// Which player a safe-mode run starts with. Safe mode prefers the basic player (MediaElement), but that player cannot open WebM, which is what the
/// built-in catalogue is made of. Starting it for such a playlist leaves nothing to play, so the web player is kept whenever the basic player could
/// not play every video in the list. The web player still falls back to the basic player by itself if it fails.
/// </summary>
internal static class SafeModePolicy
{
    public static bool StartWithBasicPlayer(IEnumerable<PlaylistEntry> entries)
    {
        bool any = false;
        foreach (PlaylistEntry e in entries)
        {
            any = true;
            if (!MediaFormats.CanPlayWithMediaElement(e.FilePath)) return false;
        }

        return any;
    }
}

// ---------------------------------------------------------------- what the page is told

internal static class PlaybackConfig
{
    /// <summary>The settings object handed to the player page as JSON.</summary>
    public static object ForPage(SaverSettings s, bool monitorPlaysAudio, double mouseThreshold)
    {
        TransitionPlan plan = TransitionStyles.Plan(s.TransitionStyle, s.FadeSeconds);
        string mode = DisplayModes.Normalize(s.FitMode, s.FillScreen);
        return new
        {
            fade = s.FadeSeconds,
            fill = mode is DisplayModes.Fill or DisplayModes.SmartCrop,
            mode,
            cropX = s.CropX,
            cropY = s.CropY,
            smartCropMax = 0.25,
            muted = s.Muted || !monitorPlaysAudio,
            volume = s.Volume,
            audioFade = s.AudioFade,
            speed = s.PlaybackSpeed,
            filter = DisplayMath.FilterCss(s.Brightness, s.Contrast, s.Saturation, s.Warmth),
            minClip = s.MinClipSeconds,
            maxClip = s.MaxClipSeconds,
            threshold = mouseThreshold,
            plan = new
            {
                style = plan.Style,
                overlap = plan.Overlap,
                @out = plan.OutSeconds,
                hold = plan.HoldSeconds,
                inn = plan.InSeconds,
                overlay = plan.OverlayPeak,
                ease = plan.Ease,
            },
        };
    }
}

// ---------------------------------------------------------------- one line of the video list in the playback settings

/// <summary>What the playback settings show about one video: its quality, whether it is likely to play, and the per-video silent switch.</summary>
internal sealed class PlaybackVideoRow
{
    public string Id { get; init; } = "";

    public string Title { get; init; } = "";

    public string Details { get; init; } = "";

    public string CompatibilityText { get; init; } = "";

    /// <summary>"verified", "good", "depends", "unsupported" or "unknown".</summary>
    public string CompatibilityLevel { get; init; } = "unknown";

    /// <summary>Two-way bound to the "keep silent" check box.</summary>
    public bool Silent { get; set; }

    public static PlaybackVideoRow Create(string id, string title, string? path, int width, int height, double fps, string? codec, PlayHistory history, bool silent)
    {
        string? verified = history.VerifiedText(id);
        Compatibility compat = VideoQuality.Check(path, codec, width, height, verified);
        return new PlaybackVideoRow
        {
            Id = id,
            Title = title,
            Details = VideoQuality.Describe(width, height, fps, codec),
            CompatibilityText = compat.Text,
            CompatibilityLevel = compat.Level,
            Silent = silent,
        };
    }
}
