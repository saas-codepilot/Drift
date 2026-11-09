using System.IO;
using Windows.Media.Control;

namespace MacAerialScreenSaver.Widgets;

internal enum MediaStatus { Stopped, Playing, Paused }

/// <summary>What Windows says is playing right now. <see cref="HasSession"/> is false when no app has a media session (nothing is invented then).</summary>
internal sealed record MediaSnapshot(bool HasSession, string Title, string Artist, string Album, string App, MediaStatus Status, TimeSpan Position, TimeSpan Duration, DateTime PositionAtUtc, byte[]? Art)
{
    public static readonly MediaSnapshot None = new(false, "", "", "", "", MediaStatus.Stopped, TimeSpan.Zero, TimeSpan.Zero, DateTime.MinValue, null);

    public bool HasTitle => Title.Length > 0;
    public bool HasDuration => Duration > TimeSpan.Zero;
}

/// <summary>Playback position arithmetic. Windows reports the position at one moment; while playing it keeps moving.</summary>
internal static class MediaProgress
{
    public static TimeSpan Position(MediaSnapshot s, DateTime utcNow)
    {
        TimeSpan p = s.Position;
        if (s.Status == MediaStatus.Playing && s.PositionAtUtc > DateTime.MinValue && utcNow > s.PositionAtUtc) p += utcNow - s.PositionAtUtc;
        if (p < TimeSpan.Zero) p = TimeSpan.Zero;
        if (s.HasDuration && p > s.Duration) p = s.Duration;
        return p;
    }

    /// <summary>0 to 1, or 0 when the length is unknown (live streams).</summary>
    public static double Fraction(MediaSnapshot s, DateTime utcNow) => s.HasDuration ? Math.Clamp(Position(s, utcNow).TotalSeconds / s.Duration.TotalSeconds, 0, 1) : 0;

    public static string Format(TimeSpan t)
    {
        int total = (int)Math.Max(0, t.TotalSeconds);
        return total >= 3600 ? $"{total / 3600}:{total % 3600 / 60:00}:{total % 60:00}" : $"{total / 60}:{total % 60:00}";
    }

    public static string StatusText(MediaStatus s) => s switch { MediaStatus.Playing => "Playing", MediaStatus.Paused => "Paused", _ => "Stopped" };

    /// <summary>"Spotify.exe" becomes "Spotify"; package ids such as "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" use the part after the last dot or bang.</summary>
    public static string FriendlyApp(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        string t = id.Trim();
        int bang = t.LastIndexOf('!');
        if (bang >= 0 && bang < t.Length - 1) t = t[(bang + 1)..];
        if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) t = t[..^4];
        int dot = t.LastIndexOf('.');
        if (dot >= 0 && dot < t.Length - 1) t = t[(dot + 1)..];
        return t.Length == 0 ? "" : char.ToUpperInvariant(t[0]) + t[1..];
    }
}

/// <summary>
/// The Windows media session (the same source as the volume flyout): title, artist, album, artwork, status and position of the app that is playing.
/// It is read in the background at most every two seconds, and only while a music widget is on screen. Failures leave the widget in its "nothing playing" state.
/// </summary>
internal static class MediaService
{
    private static readonly object Gate = new();
    private static MediaSnapshot _current = MediaSnapshot.None;
    private static bool _busy;
    private static DateTime _next = DateTime.MinValue;
    private static GlobalSystemMediaTransportControlsSessionManager? _manager;
    private static string _artKey = "";
    private static byte[]? _art;

    /// <summary>Lets tests supply readings without a Windows media session.</summary>
    internal static Func<Task<MediaSnapshot>>? ReaderOverride { get; set; }

    internal static void ResetForTests()
    {
        lock (Gate)
        {
            _current = MediaSnapshot.None;
            _busy = false;
            _next = DateTime.MinValue;
            _manager = null;
            _artKey = "";
            _art = null;
            ReaderOverride = null;
        }
    }

    public static MediaSnapshot Get(DateTime utcNow)
    {
        bool start = false;
        lock (Gate)
        {
            if (!_busy && utcNow >= _next)
            {
                _busy = true;
                start = true;
            }
        }

        if (start) _ = Task.Run(RefreshAsync);
        lock (Gate) return _current;
    }

    internal static async Task RefreshAsync()
    {
        MediaSnapshot snapshot;
        try
        {
            snapshot = ReaderOverride is { } reader ? await reader().ConfigureAwait(false) : await ReadAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The Windows media API reports problems as several different exception types (COM, access, missing API on very old builds).
            // Any of them just means "no readable session right now".
            snapshot = MediaSnapshot.None;
            lock (Gate) _manager = null;
        }

        lock (Gate)
        {
            _current = snapshot;
            _busy = false;
            _next = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        }
    }

    private static async Task<MediaSnapshot> ReadAsync()
    {
        GlobalSystemMediaTransportControlsSessionManager? manager;
        lock (Gate) manager = _manager;
        if (manager is null)
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            lock (Gate) _manager = manager;
        }

        GlobalSystemMediaTransportControlsSession? session = manager.GetCurrentSession();
        if (session is null) return MediaSnapshot.None;
        GlobalSystemMediaTransportControlsSessionMediaProperties props = await session.TryGetMediaPropertiesAsync();
        GlobalSystemMediaTransportControlsSessionPlaybackInfo info = session.GetPlaybackInfo();
        GlobalSystemMediaTransportControlsSessionTimelineProperties line = session.GetTimelineProperties();
        MediaStatus status = info.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaStatus.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaStatus.Paused,
            _ => MediaStatus.Stopped,
        };

        string title = props.Title ?? "", artist = props.Artist ?? "", album = props.AlbumTitle ?? "";
        string key = title + "\u001f" + artist + "\u001f" + album;
        byte[]? art;
        bool same;
        lock (Gate)
        {
            same = key == _artKey;
            art = same ? _art : null;
        }

        if (!same)
        {
            art = await ReadArtAsync(props);
            lock (Gate)
            {
                _artKey = key;
                _art = art;
            }
        }

        TimeSpan duration = line.EndTime - line.StartTime;
        TimeSpan position = line.Position - line.StartTime;
        DateTime at = line.LastUpdatedTime.UtcDateTime;
        if (duration < TimeSpan.Zero || duration > TimeSpan.FromDays(2)) duration = TimeSpan.Zero;
        return new MediaSnapshot(true, title, artist, album, MediaProgress.FriendlyApp(session.SourceAppUserModelId), status, position, duration, at, art);
    }

    private static async Task<byte[]?> ReadArtAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        try
        {
            if (props.Thumbnail is null) return null;
            using Windows.Storage.Streams.IRandomAccessStreamWithContentType stream = await props.Thumbnail.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 6_000_000) return null;
            var buffer = new byte[stream.Size];
            using Stream s = stream.AsStreamForRead();
            await s.ReadExactlyAsync(buffer).ConfigureAwait(false);
            return buffer;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null; // no artwork: the widget shows a plain tile
        }
    }
}
