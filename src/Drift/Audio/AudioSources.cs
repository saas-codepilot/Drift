using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Drift.Audio;

public enum AudioSourceKind
{
    /// <summary>Everything Windows is playing (loopback of the default playback device): the way the visualizer always worked.</summary>
    System,

    /// <summary>One application (and the helper processes it started), by process loopback.</summary>
    App,

    /// <summary>Only the Drift Player of Audio Studio.</summary>
    Player,
}

/// <summary>Which sound the visualizer and the tempo detector listen to. An application is identified by its program name, not by a process number, so it is found again after it restarts.</summary>
internal sealed record AudioSourceSelection(AudioSourceKind Kind, string App = "")
{
    public static AudioSourceSelection System { get; } = new(AudioSourceKind.System);
    public static AudioSourceSelection Player { get; } = new(AudioSourceKind.Player);

    public static AudioSourceSelection ForApp(string key) => string.IsNullOrWhiteSpace(key) ? System : new AudioSourceSelection(AudioSourceKind.App, AudioApps.KeyOf(key));

    public string Label => Kind switch
    {
        AudioSourceKind.Player => "Drift Player",
        AudioSourceKind.App => AudioApps.FriendlyName(App),
        _ => "System audio",
    };
}

/// <summary>The saved choice of source.</summary>
internal sealed class AudioSourceSettings
{
    /// <summary>"system", "app" or "player".</summary>
    public string Kind { get; set; } = "system";

    /// <summary>The program name (without ".exe", lower case) when <see cref="Kind"/> is "app".</summary>
    public string App { get; set; } = "";

    public void Normalize()
    {
        Kind = (Kind ?? "").Trim().ToLowerInvariant();
        App = AudioApps.KeyOf(App ?? "");
        if (Kind != "app" && Kind != "player") Kind = "system";
        if (Kind == "app" && App.Length == 0) Kind = "system";
        if (Kind != "app") App = "";
    }

    public AudioSourceSelection ToSelection() => Kind switch
    {
        "player" => AudioSourceSelection.Player,
        "app" when App.Length > 0 => new AudioSourceSelection(AudioSourceKind.App, App),
        _ => AudioSourceSelection.System,
    };

    public void Set(AudioSourceSelection s)
    {
        Kind = s.Kind switch { AudioSourceKind.App => "app", AudioSourceKind.Player => "player", _ => "system" };
        App = s.Kind == AudioSourceKind.App ? s.App : "";
        Normalize();
    }
}

/// <summary>The capture for a chosen source cannot be made right now (the application is not running, Windows is too old...). The message says why, in words for the user.</summary>
internal sealed class AudioSourceUnavailableException : Exception
{
    public AudioSourceUnavailableException(string message)
        : base(message)
    {
    }
}

/// <summary>One audio session Windows reports: which process plays sound and whether it is playing right now.</summary>
internal sealed record AudioSessionInfo(int Pid, bool Active);

/// <summary>A running application that has an audio session, ready to be listed and chosen.</summary>
internal sealed record AudioApp(string Key, string Name, int RootPid, bool Playing);

/// <summary>A process as the process snapshot reports it.</summary>
internal readonly record struct ProcessEntry(int Parent, string Exe);

/// <summary>
/// Finding the applications that can be listened to. Browsers play sound from a helper process (Chrome's audio service) that is a child of the main
/// browser process, so sessions are grouped by program, and the process to capture is the top-most one of that program: process loopback with "include the
/// process tree" then hears the helper too. All of it is pure logic over a snapshot of the processes, so it can be tested with made-up processes.
/// </summary>
internal static class AudioApps
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Google Chrome",
        ["msedge"] = "Microsoft Edge",
        ["firefox"] = "Firefox",
        ["brave"] = "Brave",
        ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi",
        ["spotify"] = "Spotify",
        ["vlc"] = "VLC media player",
        ["wmplayer"] = "Windows Media Player",
        ["itunes"] = "iTunes",
        ["musicbee"] = "MusicBee",
        ["foobar2000"] = "foobar2000",
        ["discord"] = "Discord",
        ["teams"] = "Microsoft Teams",
        ["zoom"] = "Zoom",
        ["mpc-hc64"] = "MPC-HC",
        ["potplayermini64"] = "PotPlayer",
        ["music.ui"] = "Windows Media Player (new)",
        ["applemusic"] = "Apple Music",
        ["tidal"] = "TIDAL",
        ["deezer"] = "Deezer",
    };

    /// <summary>The program name used as the key: no folder, no ".exe", lower case.</summary>
    public static string KeyOf(string exe)
    {
        string n = (exe ?? "").Trim();
        int slash = Math.Max(n.LastIndexOf('\\'), n.LastIndexOf('/'));
        if (slash >= 0) n = n[(slash + 1)..];
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.Trim().ToLowerInvariant();
    }

    public static string FriendlyName(string key)
    {
        if (Known.TryGetValue(key, out string? name)) return name;
        string k = key.Replace('_', ' ').Replace('-', ' ').Trim();
        return k.Length == 0 ? key : char.ToUpperInvariant(k[0]) + k[1..];
    }

    /// <summary>The top-most ancestor of a process that belongs to the same program (a browser's main process for its audio helper).</summary>
    public static int RootOf(int pid, IReadOnlyDictionary<int, ProcessEntry> processes)
    {
        if (!processes.TryGetValue(pid, out ProcessEntry self)) return pid;
        string key = KeyOf(self.Exe);
        int current = pid;
        for (int i = 0; i < 16; i++)
        {
            if (!processes.TryGetValue(current, out ProcessEntry e) || e.Parent == current || !processes.TryGetValue(e.Parent, out ProcessEntry parent)) break;
            if (KeyOf(parent.Exe) != key) break;
            current = e.Parent;
        }

        return current;
    }

    /// <summary>The applications with an audio session, one per program, playing ones first. Drift's own process and system sounds are left out.</summary>
    public static IReadOnlyList<AudioApp> Group(IEnumerable<AudioSessionInfo> sessions, IReadOnlyDictionary<int, ProcessEntry> processes, int ownPid)
    {
        var byKey = new Dictionary<string, List<AudioSessionInfo>>();
        foreach (AudioSessionInfo s in sessions)
        {
            if (s.Pid <= 4 || s.Pid == ownPid || !processes.TryGetValue(s.Pid, out ProcessEntry e)) continue;
            string key = KeyOf(e.Exe);
            if (key.Length == 0) continue;
            if (!byKey.TryGetValue(key, out List<AudioSessionInfo>? list)) byKey[key] = list = new List<AudioSessionInfo>();
            list.Add(s);
        }

        var apps = new List<AudioApp>();
        foreach ((string key, List<AudioSessionInfo> list) in byKey)
        {
            AudioSessionInfo lead = list.FirstOrDefault(s => s.Active) ?? list[0];
            apps.Add(new AudioApp(key, FriendlyName(key), RootOf(lead.Pid, processes), list.Any(s => s.Active)));
        }

        return apps.OrderByDescending(a => a.Playing).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The process to capture for a program: the top-most process of it (preferring the one whose tree has a playing session), or null when it is not running.</summary>
    public static int? FindRoot(string key, IReadOnlyDictionary<int, ProcessEntry> processes, IEnumerable<AudioSessionInfo> sessions, int ownPid)
    {
        key = KeyOf(key);
        List<int> mine = processes.Where(p => KeyOf(p.Value.Exe) == key && p.Key != ownPid).Select(p => p.Key).ToList();
        if (mine.Count == 0) return null;
        foreach (AudioSessionInfo s in sessions.Where(s => s.Active))
            if (mine.Contains(s.Pid)) return RootOf(s.Pid, processes);
        foreach (AudioSessionInfo s in sessions)
            if (mine.Contains(s.Pid)) return RootOf(s.Pid, processes);
        return mine.Select(p => RootOf(p, processes)).Distinct().OrderBy(p => p).First();
    }
}

/// <summary>Reads the real process list and audio sessions from Windows.</summary>
internal static class WindowsAudioSessions
{
    private const uint Th32csSnapProcess = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int PriClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Every process with its parent and program name.</summary>
    public static Dictionary<int, ProcessEntry> Processes()
    {
        var map = new Dictionary<int, ProcessEntry>();
        IntPtr snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var e = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>(), ExeFile = "" };
            for (bool ok = Process32First(snap, ref e); ok; ok = Process32Next(snap, ref e)) map[(int)e.ProcessId] = new ProcessEntry((int)e.ParentProcessId, e.ExeFile ?? "");
        }
        finally
        {
            CloseHandle(snap);
        }

        return map;
    }

    /// <summary>The audio sessions of the default playback device.</summary>
    public static List<AudioSessionInfo> Sessions()
    {
        var list = new List<AudioSessionInfo>();
        using var enumerator = new MMDeviceEnumerator();
        using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        AudioSessionManager manager = device.AudioSessionManager;
        manager.RefreshSessions();
        SessionCollection sessions = manager.Sessions;
        for (int i = 0; i < sessions.Count; i++)
        {
            using AudioSessionControl s = sessions[i]; // each control holds COM objects: give them back after reading
            try
            {
                if (s.IsSystemSoundsSession) continue;
                if (s.State == AudioSessionState.AudioSessionStateExpired) continue;
                list.Add(new AudioSessionInfo((int)s.GetProcessID, s.State == AudioSessionState.AudioSessionStateActive));
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                // a session that closed while it was being read
            }
        }

        return list;
    }

    /// <summary>The applications that can be listened to right now. Never throws: with no playback device the list is simply empty.</summary>
    public static IReadOnlyList<AudioApp> ListApps()
    {
        try
        {
            return AudioApps.Group(Sessions(), Processes(), Environment.ProcessId);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not list the applications that play sound", ex);
            return Array.Empty<AudioApp>();
        }
    }
}

/// <summary>Chooses and builds the capture for a source.</summary>
internal static class AudioSources
{
    /// <summary>Process loopback needs Windows 10 version 2004 (build 19041) or newer.</summary>
    public const int MinBuild = 19041;

    public static bool ProcessLoopbackSupported(Version? os = null) => (os ?? Environment.OSVersion.Version).Build >= MinBuild;

    public static ILoopbackCapture Create(AudioSourceSelection selection) => Create(selection, PlayerTap.Shared, () => WindowsAudioSessions.Processes(), () => WindowsAudioSessions.Sessions(), pid => new ProcessLoopbackCapture(pid));

    /// <summary>Builds the capture (not started yet). The process list, the sessions and the process capture are passed in so the choice can be tested.</summary>
    internal static ILoopbackCapture Create(AudioSourceSelection selection, PlayerTap tap, Func<Dictionary<int, ProcessEntry>> processes, Func<List<AudioSessionInfo>> sessions, Func<int, ILoopbackCapture> process)
    {
        switch (selection.Kind)
        {
            case AudioSourceKind.Player:
                return new PlayerTapCapture(tap);
            case AudioSourceKind.App:
                if (!ProcessLoopbackSupported()) throw new AudioSourceUnavailableException("Listening to a single application needs Windows 10 version 2004 or newer. Choose System audio or Drift Player instead.");
                List<AudioSessionInfo> list;
                try { list = sessions(); } catch (Exception ex) when (ex is COMException or InvalidOperationException) { list = new List<AudioSessionInfo>(); }
                int? pid = AudioApps.FindRoot(selection.App, processes(), list, Environment.ProcessId);
                if (pid is null) throw new AudioSourceUnavailableException($"{selection.Label} is not running. Drift will pick it up as soon as it starts.");
                return process(pid.Value);
            default:
                return new NAudioLoopback();
        }
    }
}

/// <summary>
/// The sound of Drift's own player, taken from its output chain just before the sound card (after the equalizer and the volume), so the visualizer
/// shows what the player really plays. Nothing is captured from Windows: it works on every Windows version.
/// </summary>
internal sealed class PlayerTap
{
    public static PlayerTap Shared { get; } = new();

    /// <summary>Interleaved samples (the array is reused: copy it), how many values are valid, the channel count and the sample rate.</summary>
    public event Action<float[], int, int, int>? Block;

    public bool HasListeners => Block is not null;

    public void Publish(float[] samples, int count, int channels, int rate) => Block?.Invoke(samples, count, channels, rate);
}

/// <summary>Passes the player's sound on unchanged and shows a copy to the <see cref="PlayerTap"/> while somebody is listening.</summary>
internal sealed class TapSampleProvider : NAudio.Wave.ISampleProvider
{
    private readonly NAudio.Wave.ISampleProvider _source;
    private readonly PlayerTap _tap;
    private float[] _copy = new float[8192];

    public TapSampleProvider(NAudio.Wave.ISampleProvider source, PlayerTap tap)
    {
        _source = source;
        _tap = tap;
    }

    public NAudio.Wave.WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int n = _source.Read(buffer, offset, count);
        if (n > 0 && _tap.HasListeners)
        {
            if (_copy.Length < n) _copy = new float[n];
            Array.Copy(buffer, offset, _copy, 0, n);
            _tap.Publish(_copy, n, WaveFormat.Channels, WaveFormat.SampleRate);
        }

        return n;
    }
}

/// <summary>An <see cref="ILoopbackCapture"/> that listens to the <see cref="PlayerTap"/>. It starts and stops by (un)subscribing, so while nobody uses it nothing is copied.</summary>
internal sealed class PlayerTapCapture : ILoopbackCapture
{
    private readonly PlayerTap _tap;
    private bool _on;

    public PlayerTapCapture(PlayerTap tap) => _tap = tap;

    public int SampleRate { get; private set; } = 48000;
    public int Channels { get; private set; } = 2;
    public event Action<float[], int>? Samples;
    public event Action<Exception?>? Stopped
    {
        add { }
        remove { }
    }

    public void Start()
    {
        if (_on) return;
        _on = true;
        _tap.Block += OnBlock;
    }

    public void Stop()
    {
        if (!_on) return;
        _on = false;
        _tap.Block -= OnBlock;
    }

    private void OnBlock(float[] samples, int count, int channels, int rate)
    {
        Channels = Math.Max(1, channels);
        SampleRate = rate;
        Samples?.Invoke(samples, count);
    }

    public void Dispose() => Stop();
}
