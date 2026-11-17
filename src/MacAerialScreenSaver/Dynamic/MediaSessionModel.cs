using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>What one media session lets a controller do, as reported by the session itself. Nothing here is assumed.</summary>
internal sealed record SessionCaps(bool Play, bool Pause, bool Next, bool Previous, bool Seek, bool Toggle = false)
{
    public static readonly SessionCaps None = new(false, false, false, false, false);
    public bool CanTogglePlayPause => Play || Pause || Toggle;
}

/// <summary>Which real command a Play/Pause press becomes, decided from the session's latest playback state (never from a guess).</summary>
internal enum PlayPauseAction { None, Play, Pause, Toggle }

internal static class PlayPauseDecision
{
    /// <summary>Playing: pause. Anything else (paused, stopped, changing): play. When the exact command is not offered, the toggle is used if the app offers it.</summary>
    public static PlayPauseAction Choose(MediaStatus status, SessionCaps caps)
    {
        if (status == MediaStatus.Playing)
        {
            return caps.Pause ? PlayPauseAction.Pause : caps.Toggle ? PlayPauseAction.Toggle : PlayPauseAction.None;
        }

        return caps.Play ? PlayPauseAction.Play : caps.Toggle ? PlayPauseAction.Toggle : PlayPauseAction.None;
    }
}

/// <summary>What to tell the user about a command that did not simply work.</summary>
internal static class CommandNotes
{
    public static string? For(CommandResult result, string source) => result switch
    {
        CommandResult.Sent => null,
        CommandResult.NotSupported => $"{source} does not support that right now",
        CommandResult.Refused => $"{source} did not accept the command",
        CommandResult.SessionGone => "That source is no longer available",
        _ => "Windows could not send the command",
    };
}

/// <summary>One Windows media session (one app that published playback controls).</summary>
internal sealed record MediaSessionInfo(
    string Id, string Source, string Title, string Artist, string Album, MediaStatus Status,
    TimeSpan Position, TimeSpan Duration, DateTime PositionAtUtc, SessionCaps Caps, byte[]? Art, bool IsWindowsCurrent, double? Volume = null)
{
    public bool HasDuration => Duration > TimeSpan.Zero;
    public string Display => Title.Length > 0 ? Title : "Unknown title";

    /// <summary>The same arithmetic the Music widget uses, so both agree on the position.</summary>
    public MediaSnapshot AsSnapshot() => new(true, Title, Artist, Album, Source, Status, Position, Duration, PositionAtUtc, Art);
    public TimeSpan PositionNow(DateTime utcNow) => MediaProgress.Position(AsSnapshot(), utcNow);
    public double FractionNow(DateTime utcNow) => MediaProgress.Fraction(AsSnapshot(), utcNow);
}

/// <summary>Skip moves relative to the current position (the argument is the signed amount); Seek goes to an absolute position; Volume sets the app's own volume.</summary>
internal enum MediaCommand { PlayPause, Previous, Next, Seek, Skip, Volume }

/// <summary>The result of asking a session to do something. "Refused" means Windows delivered it but the app said no.</summary>
internal enum CommandResult { Sent, NotSupported, Refused, SessionGone, Failed }

/// <summary>Friendly source names. Unknown apps keep a cleaned-up version of their own id; no name is invented.</summary>
internal static class SourceNames
{
    public static string Friendly(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "Unknown app";
        string id = appId.Trim();
        string lower = id.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("msedge") || lower.Contains("microsoftedge")) return "Microsoft Edge";
        if (lower.Contains("chrome")) return "Google Chrome";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("zunemusic") || lower.Contains("zunevideo") || lower.Contains("mediaplayer")) return "Windows Media Player";
        if (lower.Contains("itunes") || lower.Contains("applemusic")) return "Apple Music";
        string cleaned = MediaProgress.FriendlyApp(id);
        return cleaned.Length == 0 ? "Unknown app" : cleaned;
    }
}

/// <summary>Which session the Island shows.</summary>
internal static class SourceChooser
{
    /// <summary>
    /// The chosen source when it is available; otherwise (or on "auto") the session that is playing, preferring the one Windows
    /// calls current; otherwise Windows' current session; otherwise the first. Null when there are no sessions.
    /// </summary>
    public static MediaSessionInfo? Pick(IReadOnlyList<MediaSessionInfo> sessions, string preferredId)
    {
        if (sessions.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            MediaSessionInfo? chosen = sessions.FirstOrDefault(s => string.Equals(s.Id, preferredId, StringComparison.OrdinalIgnoreCase));
            if (chosen is not null) return chosen;
        }

        return sessions.Where(s => s.Status == MediaStatus.Playing).OrderByDescending(s => s.IsWindowsCurrent).FirstOrDefault()
            ?? sessions.FirstOrDefault(s => s.IsWindowsCurrent)
            ?? sessions[0];
    }
}

/// <summary>Which Island buttons are enabled for a session. An unsupported control is disabled, never faked.</summary>
internal sealed record IslandControls(bool PlayPause, bool Previous, bool Next, bool Seek, bool Volume = false)
{
    public static readonly IslandControls Off = new(false, false, false, false);

    /// <summary>The 10-second jumps are seeks, so they need exactly what seeking needs.</summary>
    public bool Skip => Seek;

    public static IslandControls For(MediaSessionInfo? s) =>
        s is null ? Off : new IslandControls(s.Caps.CanTogglePlayPause, s.Caps.Previous, s.Caps.Next, s.Caps.Seek && s.HasDuration, s.Volume is not null);

    /// <summary>Why a control is off, for its tooltip.</summary>
    public static string WhyOff(MediaSessionInfo? s, string what) =>
        s is null ? "No media source" : $"{s.Source} does not offer \"{what}\" right now";
}

internal static class SeekMath
{
    public static readonly TimeSpan SkipStep = TimeSpan.FromSeconds(10);

    /// <summary>The position after jumping by <paramref name="delta"/>, kept inside the track.</summary>
    public static TimeSpan Skip(TimeSpan position, TimeSpan delta, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return TimeSpan.Zero;
        TimeSpan t = position + delta;
        return t < TimeSpan.Zero ? TimeSpan.Zero : t > duration ? duration : t;
    }

    /// <summary>The position for a click at this fraction of the bar, kept inside the track.</summary>
    public static TimeSpan Target(double fraction, TimeSpan duration) =>
        duration <= TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromTicks((long)(Math.Clamp(fraction, 0, 1) * duration.Ticks));
}
