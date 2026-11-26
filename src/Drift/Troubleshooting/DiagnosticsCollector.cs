using System.IO;
using System.Runtime.InteropServices;
using Drift.Audio;
using NAudio.CoreAudioApi;

namespace Drift.Troubleshooting;

/// <summary>
/// Reads the live state of the app and the PC into a <see cref="DiagnosticsSnapshot"/>. It only reads: no capture is opened, restarted or stopped, no
/// setting is changed and nothing is recorded. Every probe is isolated, so one that fails becomes a note in the report instead of ending the pass.
/// </summary>
internal static class DiagnosticsCollector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    public static DiagnosticsSnapshot Collect(AudioStudio studio, VisualizerModes modes, Func<IReadOnlyList<Widgets.MonitorInfo>>? monitorSource = null)
    {
        var s = new DiagnosticsSnapshot
        {
            Taken = DateTime.Now,
            AppVersion = AppVersion(),
            OsVersion = Environment.OSVersion.VersionString,
            OsBuild = Environment.OSVersion.Version.Build,
            LoopbackSupported = AudioSources.ProcessLoopbackSupported(),
        };

        Probe(s, "audio output device", () => Output(s));
        Probe(s, "audio source and capture", () => Source(s, studio));
        Probe(s, "applications with sound", () => Apps(s, studio));
        Probe(s, "equalizer", () => Equalizer(s, studio));
        List<Widgets.MonitorInfo> monitors = new();
        Probe(s, "monitors", () =>
        {
            monitors = (monitorSource ?? (() => MonitorHelper.GetMonitors()))().ToList();
            s.Monitors = monitors.Select(m => new MonitorFact
            {
                Name = m.DisplayName,
                Width = (int)m.Bounds.Width,
                Height = (int)m.Bounds.Height,
                RefreshHz = m.RefreshHz,
                Primary = m.IsPrimary,
                ScalePercent = ScaleOf(m.Bounds),
            }).ToList();
        });
        Probe(s, "desktop visualizers", () => Modes(s, studio, modes, monitors));
        Probe(s, "settings folder", () => Folder(s));
        Probe(s, "log", () => Log(s));
        Probe(s, "WebView2", () => WebView(s));
        return s;
    }

    /// <summary>The cheap part of a refresh, safe to repeat every couple of seconds: memory reads only (source, capture state, newest sound picture, overlay windows).</summary>
    public static void UpdateLive(DiagnosticsSnapshot s, AudioStudio studio, VisualizerModes modes)
    {
        s.Taken = DateTime.Now;
        Probe(s, "audio source and capture", () => Source(s, studio));
        Probe(s, "desktop visualizers", () => Modes(s, studio, modes, null));
    }

    private static void Probe(DiagnosticsSnapshot s, string what, Action probe)
    {
        try
        {
            probe();
        }
        catch (Exception ex)
        {
            s.CollectionNotes.Add($"The {what} could not be read: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public static string AppVersion()
    {
        var v = typeof(DiagnosticsCollector).Assembly.GetName().Version;
        return v is null ? "unknown" : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    private static void Output(DiagnosticsSnapshot s)
    {
        s.OutputQueried = true;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            s.ActiveOutputCount = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Count;
            MMDevice device;
            try
            {
                device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch (COMException ex) when (ex.HResult == unchecked((int)0x80070490))
            {
                return; // "Element not found": Windows has no playback device. That is a finding, not a failure of the check.
            }

            using (device)
            {
                s.OutputName = device.FriendlyName;
                s.OutputState = device.State == DeviceState.Active ? "Active" : device.State.ToString();
                try
                {
                    s.OutputMuted = device.AudioEndpointVolume.Mute;
                    s.OutputVolume = device.AudioEndpointVolume.MasterVolumeLevelScalar;
                }
                catch (Exception ex) when (ex is COMException or InvalidOperationException)
                {
                    s.OutputMuted = null; // some devices have no volume control
                }
            }
        }
        catch (Exception ex)
        {
            s.OutputError = ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static void Source(DiagnosticsSnapshot s, AudioStudio studio)
    {
        AudioAnalysisService a = studio.Analysis;
        AudioSourceSelection src = a.Source;
        s.SourceKind = src.Kind switch { AudioSourceKind.Player => "player", AudioSourceKind.App => "app", _ => "system" };
        s.SourceLabel = src.Label;
        s.CaptureRunning = a.Running;
        s.Leases = a.Leases;
        s.CaptureProblem = a.Problem;
        AudioFrame? f = a.Latest;
        if (f is null) return;
        s.HasFrame = true;
        s.FrameAgeMs = Math.Max(0, Environment.TickCount64 - f.TickMs);
        s.FrameRms = f.Rms;
        s.SpectrumHasEnergy = f.Rms > 0.0005 || f.Spectrum.Any(v => v > 0.02f);
        s.Bpm = f.Bpm;
        s.BpmConfidence = f.BpmConfidence;
    }

    private static void Apps(DiagnosticsSnapshot s, AudioStudio studio)
    {
        if (!s.LoopbackSupported || s.OutputName.Length == 0) return;
        try
        {
            List<AudioSessionInfo> sessions = WindowsAudioSessions.Sessions();
            Dictionary<int, ProcessEntry> processes = WindowsAudioSessions.Processes();
            IReadOnlyList<AudioApp> apps = AudioApps.Group(sessions, processes, Environment.ProcessId);
            s.AudioAppCount = apps.Count;
            s.PlayingAppCount = apps.Count(x => x.Playing);
            AudioSourceSelection src = studio.Analysis.Source;
            if (src.Kind == AudioSourceKind.App) s.SelectedAppRunning = AudioApps.FindRoot(src.App, processes, sessions, Environment.ProcessId) is not null;
        }
        catch (Exception ex)
        {
            s.AppListError = ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static void Equalizer(DiagnosticsSnapshot s, AudioStudio studio)
    {
        EqSettings eq = studio.Settings.Equalizer;
        s.EqEnabled = eq.Enabled;
        s.EqPreset = eq.Preset ?? "";
        s.EqPresetBuiltIn = EqPresets.IsBuiltIn(s.EqPreset);
        s.EqPresetKnown = EqPresets.Find(eq, s.EqPreset) is not null;
        s.EqPreampDb = eq.PreampDb;
        s.EqFlat = eq.Bands.All(b => Math.Abs(b) < 0.05);
    }

    private static void Modes(DiagnosticsSnapshot s, AudioStudio studio, VisualizerModes modes, List<Widgets.MonitorInfo>? monitors)
    {
        s.ModesStarted = modes.Started;
        s.FloatingEnabled = studio.Settings.Floating.Enabled;
        s.FloatingOpen = modes.FloatingOpen;
        s.EdgeEnabled = studio.Settings.Edge.Enabled;
        s.EdgeWindows = modes.EdgeWindows;
        s.ModesProblem = modes.Problem;
        if (monitors is { Count: > 0 })
        {
            int primary = Math.Max(0, monitors.FindIndex(m => m.IsPrimary));
            s.EdgeExpected = VisualizerLayout.EdgeAreas(monitors.Select(m => m.Bounds).ToList(), primary, studio.Settings.Edge.AllMonitors).Count;
        }
    }

    private static int ScaleOf(System.Windows.Rect bounds)
    {
        try
        {
            IntPtr monitor = MonitorFromPoint(new Point { X = (int)(bounds.X + bounds.Width / 2), Y = (int)(bounds.Y + bounds.Height / 2) }, 2);
            if (monitor == IntPtr.Zero || GetDpiForMonitor(monitor, 0, out uint dpi, out _) != 0 || dpi == 0) return 0;
            return (int)Math.Round(dpi * 100.0 / 96);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 0;
        }
    }

    private static void Folder(DiagnosticsSnapshot s)
    {
        string folder = SettingsStore.FolderPath;
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".diag-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            s.SettingsFolderWritable = true;
        }
        catch (Exception ex)
        {
            s.SettingsFolderWritable = false;
            s.SettingsFolderError = ex.GetType().Name;
        }
    }

    /// <summary>The newest lines of Drift's own log (read while it may be open for writing). Empty when there is no log.</summary>
    public static List<string> ReadLogLines(string path, int max = 400)
    {
        var lines = new List<string>();
        if (!File.Exists(path)) return lines;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        var queue = new Queue<string>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            queue.Enqueue(line);
            if (queue.Count > max) queue.Dequeue();
        }

        lines.AddRange(queue);
        return lines;
    }

    /// <summary>Counts the ERROR lines from the last 7 days and keeps the newest one (cleaned and shortened).</summary>
    public static (int Count, string Last) RecentErrors(IEnumerable<string> lines, DateTime now)
    {
        int count = 0;
        string last = "";
        foreach (string l in lines)
        {
            if (l.Length < 26 || !DateTime.TryParseExact(l[..19], "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime at)) continue;
            if (l.Substring(20, 5) != "ERROR" || now - at > TimeSpan.FromDays(7)) continue;
            count++;
            last = l[26..];
        }

        last = ReportRedactor.Clean(last, SettingsStore.FolderPath);
        if (last.Length > 160) last = last[..160] + "...";
        return (count, last);
    }

    private static void Log(DiagnosticsSnapshot s)
    {
        (s.RecentErrorCount, s.LastErrorLine) = RecentErrors(ReadLogLines(AppLog.LogFilePath), DateTime.Now);
    }

    private static void WebView(DiagnosticsSnapshot s)
    {
        try
        {
            s.WebView2Version = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString() ?? "";
            s.WebView2Found = s.WebView2Version.Length > 0;
        }
        catch (Exception ex) when (ex is Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException or BadImageFormatException or DllNotFoundException)
        {
            s.WebView2Found = false;
        }
    }
}
