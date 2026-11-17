using System.IO;
using Windows.Media.Control;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>Where sessions come from and where commands go. The real one talks to Windows; tests use a fake.</summary>
internal interface IMediaSessionBackend
{
    Task<IReadOnlyList<MediaSessionInfo>> ListAsync();

    /// <summary>
    /// Sends a command to one session (by id). <paramref name="position"/>: the new position for Seek, the signed jump for Skip.
    /// <paramref name="level"/>: 0 to 1, for Volume.
    /// </summary>
    Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position, double level = 0);
}

/// <summary>A real Windows media session behind <see cref="ISessionHandle"/>. State and capabilities are read from Windows each time they are asked for.</summary>
internal sealed class GsmtcSessionHandle : ISessionHandle
{
    private readonly GlobalSystemMediaTransportControlsSession _s;

    public GsmtcSessionHandle(GlobalSystemMediaTransportControlsSession session) => _s = session;

    public static MediaStatus Map(GlobalSystemMediaTransportControlsSessionPlaybackStatus status) => status switch
    {
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaStatus.Playing,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaStatus.Paused,
        _ => MediaStatus.Stopped,
    };

    public static SessionCaps CapsOf(GlobalSystemMediaTransportControlsSessionPlaybackControls c) =>
        new(c.IsPlayEnabled, c.IsPauseEnabled, c.IsNextEnabled, c.IsPreviousEnabled, c.IsPlaybackPositionEnabled, c.IsPlayPauseToggleEnabled);

    public MediaStatus Status => Map(_s.GetPlaybackInfo().PlaybackStatus);

    public SessionCaps Caps => CapsOf(_s.GetPlaybackInfo().Controls);

    public TimeSpan Duration
    {
        get
        {
            GlobalSystemMediaTransportControlsSessionTimelineProperties t = _s.GetTimelineProperties();
            TimeSpan d = t.EndTime - t.StartTime;
            return d < TimeSpan.Zero || d > TimeSpan.FromDays(2) ? TimeSpan.Zero : d;
        }
    }

    public TimeSpan Position
    {
        get
        {
            GlobalSystemMediaTransportControlsSessionTimelineProperties t = _s.GetTimelineProperties();
            TimeSpan p = t.Position - t.StartTime;
            if (Status == MediaStatus.Playing) p += DateTimeOffset.UtcNow - t.LastUpdatedTime; // the timeline is a snapshot from LastUpdatedTime
            TimeSpan d = Duration;
            return p < TimeSpan.Zero ? TimeSpan.Zero : d > TimeSpan.Zero && p > d ? d : p;
        }
    }

    public async Task<bool> PlayAsync() => await _s.TryPlayAsync();
    public async Task<bool> PauseAsync() => await _s.TryPauseAsync();
    public async Task<bool> ToggleAsync() => await _s.TryTogglePlayPauseAsync();
    public async Task<bool> NextAsync() => await _s.TrySkipNextAsync();
    public async Task<bool> PreviousAsync() => await _s.TrySkipPreviousAsync();

    public async Task<bool> SeekAsync(TimeSpan position)
    {
        GlobalSystemMediaTransportControlsSessionTimelineProperties t = _s.GetTimelineProperties();
        return await _s.TryChangePlaybackPositionAsync((t.StartTime + position).Ticks);
    }
}

/// <summary>Gives every session its own id. Two sessions of the same app would otherwise share one, and a command could reach the wrong one.</summary>
internal static class SessionIds
{
    public static IReadOnlyList<string> Make(IReadOnlyList<string> appIds)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ids = new List<string>(appIds.Count);
        foreach (string raw in appIds)
        {
            string id = raw ?? "";
            seen[id] = seen.TryGetValue(id, out int n) ? n + 1 : 1;
            ids.Add(seen[id] == 1 ? id : id + "#" + seen[id]);
        }

        return ids;
    }
}

/// <summary>
/// Lists every media session Windows knows (GetSessions, not just the current one) and sends transport commands to a chosen one.
/// It reads the same sessions as the Windows volume flyout. What each app exposes is up to that app, so every capability
/// comes from the session's own playback info. Commands go to the very session object that was listed (not a lookup by app name).
/// </summary>
internal sealed class GsmtcBackend : IMediaSessionBackend
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private sealed record ArtEntry(string Key, byte[]? Art, int Tries, DateTime NextTryUtc);

    private readonly Dictionary<string, ArtEntry> _art = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (GlobalSystemMediaTransportControlsSession Session, string AppId)> _live = new(StringComparer.OrdinalIgnoreCase);
    private readonly IAppVolume _volume;

    public GsmtcBackend(IAppVolume? volume = null) => _volume = volume ?? new CoreAudioVolume();

    private async Task<GlobalSystemMediaTransportControlsSessionManager> ManagerAsync() =>
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

    private void Index(GlobalSystemMediaTransportControlsSessionManager manager, out IReadOnlyList<string> ids, out List<GlobalSystemMediaTransportControlsSession> sessions)
    {
        sessions = manager.GetSessions().ToList();
        ids = SessionIds.Make(sessions.Select(s => s.SourceAppUserModelId ?? "").ToList());
        _live.Clear();
        for (int i = 0; i < sessions.Count; i++) _live[ids[i]] = (sessions[i], sessions[i].SourceAppUserModelId ?? "");
    }

    public async Task<IReadOnlyList<MediaSessionInfo>> ListAsync()
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager = await ManagerAsync();
            string? current = manager.GetCurrentSession()?.SourceAppUserModelId;
            Index(manager, out IReadOnlyList<string> ids, out List<GlobalSystemMediaTransportControlsSession> sessions);
            var list = new List<MediaSessionInfo>();
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    list.Add(await ReadAsync(sessions[i], ids[i], string.Equals(sessions[i].SourceAppUserModelId, current, StringComparison.OrdinalIgnoreCase)));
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

    private async Task<MediaSessionInfo> ReadAsync(GlobalSystemMediaTransportControlsSession session, string id, bool isCurrent)
    {
        string appId = session.SourceAppUserModelId ?? "";
        GlobalSystemMediaTransportControlsSessionMediaProperties props = await session.TryGetMediaPropertiesAsync();
        GlobalSystemMediaTransportControlsSessionPlaybackInfo info = session.GetPlaybackInfo();
        GlobalSystemMediaTransportControlsSessionTimelineProperties line = session.GetTimelineProperties();

        string title = props.Title ?? "", artist = props.Artist ?? "", album = props.AlbumTitle ?? "";
        string key = title + "\u001f" + artist + "\u001f" + album;
        byte[]? art = await ArtFor(id, key, props);

        TimeSpan duration = line.EndTime - line.StartTime;
        TimeSpan position = line.Position - line.StartTime;
        if (duration < TimeSpan.Zero || duration > TimeSpan.FromDays(2)) duration = TimeSpan.Zero;
        return new MediaSessionInfo(id, SourceNames.Friendly(appId), title, artist, album, GsmtcSessionHandle.Map(info.PlaybackStatus), position, duration,
            line.LastUpdatedTime.UtcDateTime, GsmtcSessionHandle.CapsOf(info.Controls), art, isCurrent, _volume.Get(AppProcessNames.For(appId)));
    }

    /// <summary>
    /// The artwork of the current track. Read once per track and kept (the same array instance is returned every poll, so nothing is decoded twice).
    /// An empty result is retried on <see cref="ArtPolicy"/>'s schedule; a shown picture is re-checked now and then (the app may change it).
    /// </summary>
    private async Task<byte[]?> ArtFor(string id, string key, GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        DateTime now = DateTime.UtcNow;
        bool same = _art.TryGetValue(id, out ArtEntry? e) && e.Key == key;
        if (same && now < e!.NextTryUtc) return e.Art;

        byte[]? fresh = await ReadArtAsync(props);
        int tries = same ? e!.Tries + 1 : 1;
        byte[]? keep = fresh;
        if (same && e!.Art is not null)
        {
            // Identical picture: keep the decoded copy. A failed re-read keeps the picture we already have for this track.
            keep = fresh is null || fresh.AsSpan().SequenceEqual(e.Art) ? e.Art : fresh;
        }

        double? delay = ArtPolicy.DelaySeconds(tries, keep is not null);
        _art[id] = new ArtEntry(key, keep, tries, delay is null ? DateTime.MaxValue : now + TimeSpan.FromSeconds(delay.Value));
        return keep;
    }

    public async Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position, double level = 0)
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager = await ManagerAsync();
            if (!_live.TryGetValue(sessionId, out var entry))
            {
                Index(manager, out _, out _); // the list changed since the last read
                if (!_live.TryGetValue(sessionId, out entry)) return CommandResult.SessionGone;
            }

            if (command == MediaCommand.Volume)
            {
                bool set = _volume.Set(AppProcessNames.For(entry.AppId), level);
                AppLog.Info($"Island volume -> {sessionId}: {(set ? "set to " + level.ToString("0.00") : "no volume control for this app")}");
                return set ? CommandResult.Sent : CommandResult.NotSupported;
            }

            var handle = new GsmtcSessionHandle(entry.Session);
            MediaStatus before = handle.Status;
            CommandResult result = await CommandDispatcher.ExecuteAsync(handle, command, position);
            AppLog.Info($"Island command {command} -> {sessionId}: state before {before}, result {result}");
            return result;
        }
        catch (Exception ex) when (IsWinRtProblem(ex))
        {
            AppLog.Error($"Island command {command} -> {sessionId} failed", ex);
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

    public async Task<CommandResult> SendAsync(MediaSessionInfo? session, MediaCommand command, TimeSpan position = default, double level = 0)
    {
        if (session is null) return CommandResult.SessionGone;
        IslandControls allowed = IslandControls.For(session);
        bool ok = command switch
        {
            MediaCommand.PlayPause => true, // decided from the session's fresh state by the backend, which refuses it honestly when unsupported
            MediaCommand.Previous => allowed.Previous,
            MediaCommand.Next => allowed.Next,
            MediaCommand.Seek => allowed.Seek,
            MediaCommand.Skip => allowed.Skip,
            MediaCommand.Volume => allowed.Volume,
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
            result = await _backend.SendAsync(session.Id, command, position, level).ConfigureAwait(false);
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
