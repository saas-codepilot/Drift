using System.IO;
using Windows.Media.Control;
using Drift.Widgets;

namespace Drift.Dynamic;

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
/// The sessions found by the last listing, by id. The whole table is replaced at once and never changed in place, so a command that looks up a
/// session while a listing is running sees either the old table or the new one, never one that is half rebuilt.
/// </summary>
internal sealed class SessionTable<T>
{
    private volatile IReadOnlyDictionary<string, T> _current = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);

    public int Count => _current.Count;

    public void Replace(IEnumerable<KeyValuePair<string, T>> entries)
    {
        var next = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, T> e in entries) next[e.Key] = e.Value;
        _current = next;
    }

    public bool TryGet(string id, out T value)
    {
        if (_current.TryGetValue(id, out T? found))
        {
            value = found;
            return true;
        }

        value = default!;
        return false;
    }
}

/// <summary>The artwork remembered per session. Every read and write takes the lock, because listings and commands run on different threads.</summary>
internal sealed class SessionArtCache<T> where T : class
{
    private readonly object _lock = new();
    private readonly Dictionary<string, T> _entries = new(StringComparer.OrdinalIgnoreCase);

    public int Count
    {
        get { lock (_lock) return _entries.Count; }
    }

    public T? Get(string id)
    {
        lock (_lock) return _entries.TryGetValue(id, out T? e) ? e : null;
    }

    public void Set(string id, T entry)
    {
        lock (_lock) _entries[id] = entry;
    }

    /// <summary>Forgets the artwork of sessions that have gone.</summary>
    public void KeepOnly(IReadOnlySet<string> alive)
    {
        lock (_lock)
        {
            foreach (string gone in _entries.Keys.Where(k => !alive.Contains(k)).ToList()) _entries.Remove(gone);
        }
    }
}

/// <summary>
/// Lists every media session Windows knows (GetSessions, not just the current one) and sends transport commands to a chosen one.
/// It reads the same sessions as the Windows volume flyout. What each app exposes is up to that app, so every capability
/// comes from the session's own playback info. Commands go to the very session object that was listed (not a lookup by app name).
/// </summary>
internal sealed class GsmtcBackend : IMediaSessionBackend
{
    // The listing runs on the thread pool (every poll, and several times after a command) while commands run at the same time, so the shared
    // state here is either replaced whole (_live), locked (_art) or created once under a lock (the manager).
    private readonly object _managerLock = new();
    private Task<GlobalSystemMediaTransportControlsSessionManager>? _manager;
    private sealed record ArtEntry(string Key, byte[]? Art, int Tries, DateTime NextTryUtc);

    private readonly SessionArtCache<ArtEntry> _art = new();
    private readonly SessionTable<(GlobalSystemMediaTransportControlsSession Session, string AppId)> _live = new();
    private readonly IAppVolume _volume;

    public GsmtcBackend(IAppVolume? volume = null) => _volume = volume ?? new CachedAppVolume(new CoreAudioVolume());

    private Task<GlobalSystemMediaTransportControlsSessionManager> ManagerAsync()
    {
        lock (_managerLock)
        {
            return _manager ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask();
        }
    }

    /// <summary>Forgets the manager after a failure, so the next call asks Windows for a new one (only if it is still the one that failed).</summary>
    private void ForgetManager(Task<GlobalSystemMediaTransportControlsSessionManager>? failed)
    {
        lock (_managerLock)
        {
            if (failed is null || ReferenceEquals(_manager, failed)) _manager = null;
        }
    }

    private void Index(GlobalSystemMediaTransportControlsSessionManager manager, out IReadOnlyList<string> ids, out List<GlobalSystemMediaTransportControlsSession> sessions)
    {
        sessions = manager.GetSessions().ToList();
        ids = SessionIds.Make(sessions.Select(s => s.SourceAppUserModelId ?? "").ToList());
        List<GlobalSystemMediaTransportControlsSession> found = sessions;
        IReadOnlyList<string> keys = ids;
        _live.Replace(Enumerable.Range(0, found.Count).Select(i =>
            new KeyValuePair<string, (GlobalSystemMediaTransportControlsSession, string)>(keys[i], (found[i], found[i].SourceAppUserModelId ?? ""))));
    }

    public async Task<IReadOnlyList<MediaSessionInfo>> ListAsync()
    {
        Task<GlobalSystemMediaTransportControlsSessionManager>? asked = null;
        try
        {
            asked = ManagerAsync();
            GlobalSystemMediaTransportControlsSessionManager manager = await asked;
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

            _art.KeepOnly(new HashSet<string>(list.Select(l => l.Id), StringComparer.OrdinalIgnoreCase));
            return list;
        }
        catch (Exception ex) when (IsWinRtProblem(ex))
        {
            ForgetManager(asked);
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
        ArtEntry? e = _art.Get(id);
        bool same = e is not null && e.Key == key;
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
        _art.Set(id, new ArtEntry(key, keep, tries, delay is null ? DateTime.MaxValue : now + TimeSpan.FromSeconds(delay.Value)));
        return keep;
    }

    public async Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position, double level = 0)
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager = await ManagerAsync();
            if (!_live.TryGet(sessionId, out var entry))
            {
                Index(manager, out _, out _); // the list changed since the last read
                if (!_live.TryGet(sessionId, out entry)) return CommandResult.SessionGone;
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

        if (start) _ = Task.Run(() => RefreshCoreAsync(fromPoll: true));
        lock (_gate) return _sessions;
    }

    public Task RefreshAsync() => RefreshCoreAsync(fromPoll: false);

    // One listing at a time: the poll and the refreshes after a command used to run side by side, and the Windows backend's state is shared.
    private readonly SemaphoreSlim _listing = new(1, 1);

    private async Task RefreshCoreAsync(bool fromPoll)
    {
        long mine = Interlocked.Increment(ref _seq);
        IReadOnlyList<MediaSessionInfo> result;
        await _listing.WaitAsync().ConfigureAwait(false);
        try
        {
            result = await _backend.ListAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            result = Array.Empty<MediaSessionInfo>(); // any failure just means "no readable sessions right now"
        }
        finally
        {
            _listing.Release();
        }

        lock (_gate)
        {
            // Two refreshes can be queued (the poll and one after a command); an older answer never replaces a newer one.
            if (mine > _applied)
            {
                _applied = mine;
                _sessions = result;
            }

            // Only the poll's own refresh ends the poll's "busy": a refresh after a command finishing must not let the poll start a second listing.
            if (fromPoll)
            {
                _busy = false;
                _next = DateTime.UtcNow + _interval;
            }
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
