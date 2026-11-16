using System.IO;
using Windows.Media.Control;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>Where sessions come from and where commands go. The real one talks to Windows; tests use a fake.</summary>
internal interface IMediaSessionBackend
{
    Task<IReadOnlyList<MediaSessionInfo>> ListAsync();

    /// <summary>Sends a command to one session (by id). For Seek, <paramref name="position"/> is the new position.</summary>
    Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position);
}

/// <summary>
/// Lists every media session Windows knows (GetSessions, not just the current one) and sends transport commands to a chosen one.
/// It reads the same sessions as the Windows volume flyout. What each app exposes is up to that app, so every capability
/// comes from the session's own playback info.
/// </summary>
internal sealed class GsmtcBackend : IMediaSessionBackend
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private sealed record ArtEntry(string Key, byte[]? Art, int Tries, DateTime NextTryUtc);

    private const int MaxArtTries = 6;
    private readonly Dictionary<string, ArtEntry> _art = new(StringComparer.OrdinalIgnoreCase);

    private async Task<GlobalSystemMediaTransportControlsSessionManager> ManagerAsync() =>
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

    public async Task<IReadOnlyList<MediaSessionInfo>> ListAsync()
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager = await ManagerAsync();
            string? current = manager.GetCurrentSession()?.SourceAppUserModelId;
            var list = new List<MediaSessionInfo>();
            foreach (GlobalSystemMediaTransportControlsSession session in manager.GetSessions())
            {
                try
                {
                    list.Add(await ReadAsync(session, string.Equals(session.SourceAppUserModelId, current, StringComparison.OrdinalIgnoreCase)));
                }
                catch (Exception ex) when (IsWinRtProblem(ex))
                {
                    // One app's session failing to read must not hide the others.
                }
            }

            var alive = new HashSet<string>(list.Select(l => l.Id), StringComparer.OrdinalIgnoreCase);
            foreach (string gone in _art.Keys.Where(k => !alive.Contains(k)).ToList()) _art.Remove(gone);
            return list;
        }
        catch (Exception ex) when (IsWinRtProblem(ex))
        {
            _manager = null;
            return Array.Empty<MediaSessionInfo>();
        }
    }

    private async Task<MediaSessionInfo> ReadAsync(GlobalSystemMediaTransportControlsSession session, bool isCurrent)
    {
        string id = session.SourceAppUserModelId ?? "";
        GlobalSystemMediaTransportControlsSessionMediaProperties props = await session.TryGetMediaPropertiesAsync();
        GlobalSystemMediaTransportControlsSessionPlaybackInfo info = session.GetPlaybackInfo();
        GlobalSystemMediaTransportControlsSessionTimelineProperties line = session.GetTimelineProperties();
        GlobalSystemMediaTransportControlsSessionPlaybackControls c = info.Controls;

        MediaStatus status = info.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaStatus.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaStatus.Paused,
            _ => MediaStatus.Stopped,
        };

        string title = props.Title ?? "", artist = props.Artist ?? "", album = props.AlbumTitle ?? "";
        string key = title + "\u001f" + artist + "\u001f" + album;
        byte[]? art = await ArtFor(id, key, props);

        TimeSpan duration = line.EndTime - line.StartTime;
        TimeSpan position = line.Position - line.StartTime;
        if (duration < TimeSpan.Zero || duration > TimeSpan.FromDays(2)) duration = TimeSpan.Zero;
        var caps = new SessionCaps(c.IsPlayEnabled, c.IsPauseEnabled, c.IsNextEnabled, c.IsPreviousEnabled, c.IsPlaybackPositionEnabled, c.IsPlayPauseToggleEnabled);
        return new MediaSessionInfo(id, SourceNames.Friendly(id), title, artist, album, status, position, duration, line.LastUpdatedTime.UtcDateTime, caps, art, isCurrent);
    }

    /// <summary>
    /// The artwork of the current track. Read once per track and kept (the same array instance is returned every poll, so nothing is decoded twice).
    /// Apps such as browsers often publish the thumbnail a moment after the title, so an empty result is retried a few times, two seconds apart.
    /// </summary>
    private async Task<byte[]?> ArtFor(string id, string key, GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        DateTime now = DateTime.UtcNow;
        bool same = _art.TryGetValue(id, out ArtEntry? e) && e.Key == key;
        if (same && (e!.Art is not null || e.Tries >= MaxArtTries || now < e.NextTryUtc)) return e.Art;

        byte[]? fresh = await ReadArtAsync(props);
        int tries = same ? e!.Tries + 1 : 1;
        if (same && fresh is not null && e!.Art is not null && fresh.AsSpan().SequenceEqual(e.Art)) fresh = e.Art; // identical picture: keep the decoded one
        _art[id] = new ArtEntry(key, fresh, tries, now + TimeSpan.FromSeconds(2));
        return fresh;
    }

    public async Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position)
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager = await ManagerAsync();
            GlobalSystemMediaTransportControlsSession? session = manager.GetSessions()
                .FirstOrDefault(s => string.Equals(s.SourceAppUserModelId, sessionId, StringComparison.OrdinalIgnoreCase));
            if (session is null) return CommandResult.SessionGone;
            GlobalSystemMediaTransportControlsSessionPlaybackControls c = session.GetPlaybackInfo().Controls;

            bool accepted;
            switch (command)
            {
                case MediaCommand.PlayPause:
                {
                    // Decide from the session's state right now, not from what the window last showed.
                    GlobalSystemMediaTransportControlsSessionPlaybackInfo fresh = session.GetPlaybackInfo();
                    MediaStatus now = fresh.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? MediaStatus.Playing
                        : fresh.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused ? MediaStatus.Paused : MediaStatus.Stopped;
                    var caps = new SessionCaps(c.IsPlayEnabled, c.IsPauseEnabled, c.IsNextEnabled, c.IsPreviousEnabled, c.IsPlaybackPositionEnabled, c.IsPlayPauseToggleEnabled);
                    switch (PlayPauseDecision.Choose(now, caps))
                    {
                        case PlayPauseAction.Pause: accepted = await session.TryPauseAsync(); break;
                        case PlayPauseAction.Play: accepted = await session.TryPlayAsync(); break;
                        case PlayPauseAction.Toggle: accepted = await session.TryTogglePlayPauseAsync(); break;
                        default: return CommandResult.NotSupported;
                    }

                    break;
                }
                case MediaCommand.Next:
                    if (!c.IsNextEnabled) return CommandResult.NotSupported;
                    accepted = await session.TrySkipNextAsync();
                    break;
                case MediaCommand.Previous:
                    if (!c.IsPreviousEnabled) return CommandResult.NotSupported;
                    accepted = await session.TrySkipPreviousAsync();
                    break;
                case MediaCommand.Seek:
                    if (!c.IsPlaybackPositionEnabled) return CommandResult.NotSupported;
                    GlobalSystemMediaTransportControlsSessionTimelineProperties line = session.GetTimelineProperties();
                    accepted = await session.TryChangePlaybackPositionAsync((line.StartTime + position).Ticks);
                    break;
                default:
                    return CommandResult.NotSupported;
            }

            return accepted ? CommandResult.Sent : CommandResult.Refused;
        }
        catch (Exception ex) when (IsWinRtProblem(ex))
        {
            return CommandResult.Failed;
        }
    }

    private static bool IsWinRtProblem(Exception ex) =>
        ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException or IOException or NotSupportedException or ArgumentException or NullReferenceException;

    private static async Task<byte[]?> ReadArtAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        try
        {
            if (props.Thumbnail is null) return null;
            using Windows.Storage.Streams.IRandomAccessStreamWithContentType stream = await props.Thumbnail.OpenReadAsync();
            if (stream.Size > MaxArtBytes) return null;
            // Read until the end instead of trusting Size (some apps report 0): copy at most MaxArtBytes.
            using Stream input = stream.AsStreamForRead();
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                memory.Write(buffer, 0, read);
                if (memory.Length > MaxArtBytes) return null;
            }

            return memory.Length == 0 ? null : memory.ToArray();
        }
        catch (Exception ex) when (IsWinRtProblem(ex))
        {
            return null;
        }
    }

    private const int MaxArtBytes = 6_000_000;
}

/// <summary>
/// Keeps the latest list of sessions, refreshed in the background (never on the UI thread), and sends commands.
/// A command a session does not support is refused here without being sent, so the UI cannot pretend it worked.
/// </summary>
internal sealed class MediaSessionService
{
    private readonly IMediaSessionBackend _backend;
    private readonly object _gate = new();
    private IReadOnlyList<MediaSessionInfo> _sessions = Array.Empty<MediaSessionInfo>();
    private bool _busy;
    private DateTime _next = DateTime.MinValue;
    private readonly TimeSpan _interval;
    private long _seq, _applied;
    private string? _note;
    private DateTime _noteAtUtc;

    public MediaSessionService(IMediaSessionBackend backend, TimeSpan? interval = null)
    {
        _backend = backend;
        _interval = interval ?? TimeSpan.FromSeconds(1);
    }

    private static MediaSessionService? _shared;

    /// <summary>The one service the app uses (Windows backend).</summary>
    public static MediaSessionService Shared => _shared ??= new MediaSessionService(new GsmtcBackend());

    /// <summary>The latest sessions; starts a background refresh when one is due.</summary>
    public IReadOnlyList<MediaSessionInfo> Poll(DateTime utcNow)
    {
        bool start = false;
        lock (_gate)
        {
            if (!_busy && utcNow >= _next)
            {
                _busy = true;
                start = true;
            }
        }

        if (start) _ = Task.Run(RefreshAsync);
        lock (_gate) return _sessions;
    }

    public async Task RefreshAsync()
    {
        long mine = Interlocked.Increment(ref _seq);
        IReadOnlyList<MediaSessionInfo> result;
        try
        {
            result = await _backend.ListAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            result = Array.Empty<MediaSessionInfo>(); // any failure just means "no readable sessions right now"
        }

        lock (_gate)
        {
            // Two refreshes can overlap (the poll and one after a command); an older answer never replaces a newer one.
            if (mine > _applied)
            {
                _applied = mine;
                _sessions = result;
            }

            _busy = false;
            _next = DateTime.UtcNow + _interval;
        }
    }

    /// <summary>Apps update their state a moment after a command, so look again several times instead of once.</summary>
    private async Task RefreshAfterCommandAsync()
    {
        foreach (int delay in new[] { 120, 350, 700, 1300, 2300 })
        {
            await Task.Delay(delay).ConfigureAwait(false);
            await RefreshAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The last command problem, while it is recent. Null when there is nothing to report.</summary>
    public string? CurrentNote(DateTime utcNow)
    {
        lock (_gate) return _note is not null && utcNow - _noteAtUtc < TimeSpan.FromSeconds(5) ? _note : null;
    }

    public async Task<CommandResult> SendAsync(MediaSessionInfo? session, MediaCommand command, TimeSpan position = default)
    {
        if (session is null) return CommandResult.SessionGone;
        IslandControls allowed = IslandControls.For(session);
        bool ok = command switch
        {
            MediaCommand.PlayPause => true, // decided from the session's fresh state by the backend, which refuses it honestly when unsupported
            MediaCommand.Previous => allowed.Previous,
            MediaCommand.Next => allowed.Next,
            MediaCommand.Seek => allowed.Seek,
            _ => false,
        };
        if (!ok)
        {
            lock (_gate)
            {
                _note = CommandNotes.For(CommandResult.NotSupported, session.Source);
                _noteAtUtc = DateTime.UtcNow;
            }

            return CommandResult.NotSupported;
        }

        CommandResult result;
        try
        {
            result = await _backend.SendAsync(session.Id, command, position).ConfigureAwait(false);
        }
        catch (Exception)
        {
            result = CommandResult.Failed;
        }

        lock (_gate)
        {
            _note = CommandNotes.For(result, session.Source);
            _noteAtUtc = DateTime.UtcNow;
        }

        _ = RefreshAfterCommandAsync();
        return result;
    }
}
