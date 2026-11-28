using Drift.Widgets;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Drift.Dynamic;

/// <summary>One live media session as the command layer sees it. The real one wraps a Windows session; tests use a fake that behaves like an app.</summary>
internal interface ISessionHandle
{
    /// <summary>Playback state right now (read fresh each time).</summary>
    MediaStatus Status { get; }

    /// <summary>What the session offers right now (read fresh each time).</summary>
    SessionCaps Caps { get; }

    TimeSpan Position { get; }

    TimeSpan Duration { get; }

    Task<bool> PlayAsync();
    Task<bool> PauseAsync();
    Task<bool> ToggleAsync();
    Task<bool> NextAsync();
    Task<bool> PreviousAsync();
    Task<bool> SeekAsync(TimeSpan position);
}

/// <summary>Turns a button press into the one real command to send, using the session's own current state and capabilities. This is the part that decides Play versus Pause.</summary>
internal static class CommandDispatcher
{
    public static async Task<CommandResult> ExecuteAsync(ISessionHandle h, MediaCommand command, TimeSpan argument)
    {
        SessionCaps c = h.Caps;
        bool accepted;
        switch (command)
        {
            case MediaCommand.PlayPause:
                switch (PlayPauseDecision.Choose(h.Status, c))
                {
                    case PlayPauseAction.Pause: accepted = await h.PauseAsync(); break;
                    case PlayPauseAction.Play: accepted = await h.PlayAsync(); break;
                    case PlayPauseAction.Toggle: accepted = await h.ToggleAsync(); break;
                    default: return CommandResult.NotSupported;
                }

                break;
            case MediaCommand.Next:
                if (!c.Next) return CommandResult.NotSupported;
                accepted = await h.NextAsync();
                break;
            case MediaCommand.Previous:
                if (!c.Previous) return CommandResult.NotSupported;
                accepted = await h.PreviousAsync();
                break;
            case MediaCommand.Seek:
            {
                if (!c.Seek || h.Duration <= TimeSpan.Zero) return CommandResult.NotSupported;
                accepted = await h.SeekAsync(SeekMath.Skip(TimeSpan.Zero, argument, h.Duration));
                break;
            }

            case MediaCommand.Skip:
            {
                if (!c.Seek || h.Duration <= TimeSpan.Zero) return CommandResult.NotSupported;
                accepted = await h.SeekAsync(SeekMath.Skip(h.Position, argument, h.Duration)); // from the position right now, not the one last drawn
                break;
            }

            default:
                return CommandResult.NotSupported;
        }

        return accepted ? CommandResult.Sent : CommandResult.Refused;
    }
}

/// <summary>When to look for artwork again. A browser often publishes the thumbnail well after the title, so an empty result is retried for a while.</summary>
internal static class ArtPolicy
{
    /// <summary>Seconds until the next read, or null to stop trying for this track. <paramref name="hasArt"/>: a picture is already shown (it is re-checked now and then).</summary>
    public static double? DelaySeconds(int tries, bool hasArt)
    {
        if (hasArt) return 30;
        return tries switch { < 3 => 2, < 8 => 5, < 16 => 15, _ => null };
    }
}

/// <summary>Which processes belong to a media source, so the app's own volume can be found.</summary>
internal static class AppProcessNames
{
    public static IReadOnlyList<string> For(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return Array.Empty<string>();
        string id = appId.Trim();
        string lower = id.ToLowerInvariant();
        if (lower.Contains("spotify")) return new[] { "spotify" };
        if (lower.Contains("msedge") || lower.Contains("microsoftedge")) return new[] { "msedge" };
        if (lower.Contains("chrome")) return new[] { "chrome" };
        if (lower.Contains("firefox")) return new[] { "firefox" };
        if (lower.Contains("brave")) return new[] { "brave" };
        if (lower.Contains("opera")) return new[] { "opera" };
        if (lower.Contains("vlc")) return new[] { "vlc" };
        if (lower.Contains("itunes")) return new[] { "itunes" };
        if (lower.EndsWith(".exe")) return new[] { lower[..^4] };
        int bang = id.LastIndexOf('!');
        string name = bang >= 0 && bang < id.Length - 1 ? id[(bang + 1)..] : id;
        int underscore = name.IndexOf('_');
        if (underscore > 0) name = name[..underscore];
        int dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1) name = name[(dot + 1)..];
        return name.Length == 0 ? Array.Empty<string>() : new[] { name.ToLowerInvariant() };
    }
}

/// <summary>An app's own volume (what the Windows volume mixer shows). Null from <see cref="Get"/> means "this app has no volume control right now".</summary>
internal interface IAppVolume
{
    double? Get(IReadOnlyList<string> processNames);

    bool Set(IReadOnlyList<string> processNames, double level);
}

/// <summary>
/// Remembers each app's volume for a few seconds. The Island lists the media sessions every second, and reading a volume walks every audio session on
/// the speaker and opens every process behind them, so asking Windows each time cost a lot for a number that rarely changes. A volume Drift sets itself
/// is remembered at once (the slider never jumps back); a change made in Windows' own volume mixer shows within <see cref="FreshFor"/>.
/// </summary>
internal sealed class CachedAppVolume : IAppVolume
{
    public static readonly TimeSpan DefaultFreshFor = TimeSpan.FromSeconds(5);

    private readonly IAppVolume _inner;
    private readonly Func<DateTime> _clock;
    private readonly object _lock = new();
    private readonly Dictionary<string, (double? Level, DateTime At)> _known = new(StringComparer.Ordinal);

    public CachedAppVolume(IAppVolume inner, TimeSpan? freshFor = null, Func<DateTime>? clock = null)
    {
        _inner = inner;
        FreshFor = freshFor ?? DefaultFreshFor;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    public TimeSpan FreshFor { get; }

    private static string KeyOf(IReadOnlyList<string> names) => string.Join("|", names.Select(n => (n ?? "").ToLowerInvariant()));

    public double? Get(IReadOnlyList<string> processNames)
    {
        string key = KeyOf(processNames);
        DateTime now = _clock();
        lock (_lock)
        {
            if (_known.TryGetValue(key, out var known) && now - known.At < FreshFor && now >= known.At) return known.Level;
        }

        double? level = _inner.Get(processNames);
        lock (_lock)
        {
            _known[key] = (level, now);
            if (_known.Count > 64) // only a handful of apps play media; forget long-gone ones
            {
                foreach (string old in _known.Where(k => now - k.Value.At > TimeSpan.FromMinutes(1)).Select(k => k.Key).ToList()) _known.Remove(old);
            }
        }

        return level;
    }

    public bool Set(IReadOnlyList<string> processNames, double level)
    {
        bool set = _inner.Set(processNames, level);
        string key = KeyOf(processNames);
        lock (_lock)
        {
            if (set) _known[key] = (Math.Clamp(level, 0, 1), _clock());
            else _known.Remove(key); // read it again next time
        }

        return set;
    }
}

/// <summary>
/// App volume through the Windows audio sessions on the default speaker (the volume mixer's list). An app only has an entry while it is making sound,
/// so the volume control is available only then. Anything that goes wrong means "no volume control", never a pretend one.
/// </summary>
internal sealed class CoreAudioVolume : IAppVolume
{
    private const int ERender = 0, EMultimedia = 1, ClsctxAll = 23;
    private static readonly Guid SessionManagerIid = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

    public double? Get(IReadOnlyList<string> processNames)
    {
        double? best = null;
        Visit(processNames, v =>
        {
            if (v.GetMasterVolume(out float level) == 0) best = Math.Max(best ?? 0, level);
        });
        return best;
    }

    public bool Set(IReadOnlyList<string> processNames, double level)
    {
        bool any = false;
        Guid context = Guid.Empty;
        float value = (float)Math.Clamp(level, 0, 1);
        Visit(processNames, v =>
        {
            if (v.SetMasterVolume(value, ref context) == 0) any = true;
        });
        return any;
    }

    private static void Visit(IReadOnlyList<string> processNames, Action<ISimpleAudioVolume> action)
    {
        if (processNames.Count == 0) return;
        object? enumeratorObject = null, managerObject = null;
        IMMDevice? device = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            enumeratorObject = new MMDeviceEnumeratorCom();
            var enumerator = (IMMDeviceEnumerator)enumeratorObject;
            if (enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia, out device) != 0 || device is null) return;
            Guid iid = SessionManagerIid;
            if (device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out managerObject) != 0 || managerObject is null) return;
            var manager = (IAudioSessionManager2)managerObject;
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions is null) return;
            if (sessions.GetCount(out int count) != 0) return;
            for (int i = 0; i < count; i++)
            {
                object? control = null;
                try
                {
                    if (sessions.GetSession(i, out IAudioSessionControl? c) != 0 || c is null) continue;
                    control = c;
                    if (control is not IAudioSessionControl2 c2 || control is not ISimpleAudioVolume volume) continue;
                    if (c2.GetProcessId(out uint pid) != 0 || pid == 0) continue;
                    if (Matches(pid, processNames)) action(volume);
                }
                finally
                {
                    if (control is not null) Marshal.ReleaseComObject(control);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException or ArgumentException)
        {
            // No audio device, or the mixer could not be read: there is simply no volume control.
        }
        finally
        {
            foreach (object? o in new object?[] { sessions, managerObject, device, enumeratorObject })
            {
                if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
            }
        }
    }

    private static bool Matches(uint pid, IReadOnlyList<string> names)
    {
        try
        {
            using Process p = Process.GetProcessById((int)pid);
            string name = p.ProcessName.ToLowerInvariant();
            return names.Any(n => name == n || name.StartsWith(n, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    // ---- COM declarations (every method is declared, in order, so the call slots line up) ----

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? interfacePointer);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr audioSessionGuid, int streamFlags, out IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr audioSessionGuid, int streamFlags, out IntPtr audioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator? sessionEnum);
        [PreserveSig] int RegisterSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int sessionCount);
        [PreserveSig] int GetSession(int sessionCount, out IAudioSessionControl? session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingParam);
        [PreserveSig] int SetGroupingParam(ref Guid overrideValue, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingParam);
        [PreserveSig] int SetGroupingParam(ref Guid overrideValue, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);
        [PreserveSig] int GetProcessId(out uint retVal);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
