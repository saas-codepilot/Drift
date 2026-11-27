using System.Globalization;

namespace Drift.Troubleshooting;

/// <summary>The outcome of one check. Info is neutral: nothing is wrong, there is just nothing to test right now (a visualizer is not on screen, say).</summary>
internal enum DiagStatus
{
    Pass,
    Info,
    Warning,
    Failed,
}

/// <summary>One diagnostic test result: what was checked, what was found and, when it is not a pass, what to do about it.</summary>
internal sealed record DiagResult(string Id, string Title, DiagStatus Status, string Detail, string Fix = "");

/// <summary>One line of the live status list.</summary>
internal sealed record DiagLine(string Label, string Value, DiagStatus Status);

internal sealed class MonitorFact
{
    public string Name { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public int RefreshHz { get; init; }

    /// <summary>Windows' scaling for this monitor in percent (100, 125, 150...), or 0 when Windows did not say.</summary>
    public int ScalePercent { get; init; }

    public bool Primary { get; init; }
}

/// <summary>
/// Everything the diagnostics look at, as plain values read from the running app in one quick pass (no audio is opened or restarted to get them).
/// The checks themselves only read this, so they can be tested with made-up snapshots.
/// </summary>
internal sealed class DiagnosticsSnapshot
{
    public DateTime Taken { get; set; } = DateTime.Now;
    public string AppVersion { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public int OsBuild { get; set; }

    // Audio output device
    public bool OutputQueried { get; set; }
    public string OutputError { get; set; } = "";
    public string OutputName { get; set; } = "";
    public string OutputState { get; set; } = "";
    public int ActiveOutputCount { get; set; }
    public bool? OutputMuted { get; set; }
    public double? OutputVolume { get; set; }

    // Selected source and capture
    public string SourceKind { get; set; } = "system"; // system | player | app
    public string SourceLabel { get; set; } = "System audio";
    public bool CaptureRunning { get; set; }
    public int Leases { get; set; }
    public string CaptureProblem { get; set; } = "";

    // Per-application capture
    public bool LoopbackSupported { get; set; }
    public int AudioAppCount { get; set; }
    public int PlayingAppCount { get; set; }
    public string AppListError { get; set; } = "";
    public bool? SelectedAppRunning { get; set; }

    // The newest analysed picture of the sound
    public bool HasFrame { get; set; }
    public double FrameAgeMs { get; set; }
    public double FrameRms { get; set; }
    public bool SpectrumHasEnergy { get; set; }
    public double Bpm { get; set; }
    public double BpmConfidence { get; set; }

    // Equalizer
    public bool EqEnabled { get; set; }
    public string EqPreset { get; set; } = "";
    public bool EqPresetBuiltIn { get; set; }
    public bool EqPresetKnown { get; set; } = true;
    public double EqPreampDb { get; set; }
    public bool EqFlat { get; set; } = true;

    // Desktop visualizers
    /// <summary>False when this window runs without Drift's tray part, which is what shows the overlays (so an overlay that is on but not open is expected).</summary>
    public bool ModesStarted { get; set; } = true;
    public bool FloatingEnabled { get; set; }
    public bool FloatingOpen { get; set; }
    public bool EdgeEnabled { get; set; }
    public int EdgeWindows { get; set; }
    public int EdgeExpected { get; set; }
    public string ModesProblem { get; set; } = "";

    // Monitors
    public List<MonitorFact> Monitors { get; set; } = new();

    // App files and runtime
    public bool SettingsFolderWritable { get; set; } = true;
    public string SettingsFolderError { get; set; } = "";
    public int RecentErrorCount { get; set; }
    public string LastErrorLine { get; set; } = "";
    public bool WebView2Found { get; set; } = true;
    public string WebView2Version { get; set; } = "";

    /// <summary>Notes about things that could not be read at all (a probe that threw), so a gap in the report is explained.</summary>
    public List<string> CollectionNotes { get; set; } = new();

    /// <summary>A sound is reaching the analyser right now.</summary>
    public bool Hearing => HasFrame && FrameAgeMs < 600;
}

/// <summary>Turns a snapshot into the live status list and the test results. Pure: nothing here touches Windows.</summary>
internal static class DiagnosticsEvaluator
{
    public static DiagStatus Worst(IEnumerable<DiagResult> results)
    {
        DiagStatus worst = DiagStatus.Pass;
        foreach (DiagResult r in results)
        {
            if (r.Status == DiagStatus.Failed) return DiagStatus.Failed;
            if (r.Status == DiagStatus.Warning) worst = DiagStatus.Warning;
        }

        return worst;
    }

    public static string Word(DiagStatus s) => s switch
    {
        DiagStatus.Pass => "Pass",
        DiagStatus.Warning => "Warning",
        DiagStatus.Failed => "Failed",
        _ => "Info",
    };

    public static string Summary(IReadOnlyList<DiagResult> results)
    {
        int pass = results.Count(r => r.Status == DiagStatus.Pass), warn = results.Count(r => r.Status == DiagStatus.Warning), fail = results.Count(r => r.Status == DiagStatus.Failed);
        if (fail > 0) return $"{fail} failed, {warn} warning{(warn == 1 ? "" : "s")}, {pass} passed. Start with the failed checks below: each one says what to do.";
        if (warn > 0) return $"No failures. {warn} warning{(warn == 1 ? "" : "s")}, {pass} passed. Warnings are worth a look but nothing is broken.";
        return $"All {pass} checks passed.";
    }

    // ---------- live status ----------

    public static List<DiagLine> LiveStatus(DiagnosticsSnapshot s)
    {
        var lines = new List<DiagLine>();
        lines.Add(new DiagLine("Audio output", OutputText(s), OutputStatus(s)));
        lines.Add(new DiagLine("Audio source", s.SourceLabel, DiagStatus.Info));
        lines.Add(new DiagLine("Capture", CaptureText(s), CaptureStatus(s)));
        lines.Add(new DiagLine("Per-app capture", s.LoopbackSupported ? $"Available (Windows build {s.OsBuild})" : $"Not available on this Windows (build {s.OsBuild}; needs {Drift.Audio.AudioSources.MinBuild} or newer)", s.LoopbackSupported ? DiagStatus.Pass : DiagStatus.Warning));
        lines.Add(new DiagLine("Tempo (BPM)", BpmText(s), DiagStatus.Info));
        lines.Add(new DiagLine("Equalizer", s.EqEnabled ? $"On, preset: {PresetName(s)}" : "Off", DiagStatus.Info));
        lines.Add(new DiagLine("Visualizer analysis (FFT)", FftText(s), FftStatus(s)));
        lines.Add(new DiagLine("Floating visualizer", !s.FloatingEnabled ? "Off" : !s.ModesStarted ? "On (shown by Drift's tray part)" : s.FloatingOpen ? "On, window open" : "On, but the window is not open", !s.FloatingEnabled || !s.ModesStarted || s.FloatingOpen ? DiagStatus.Info : DiagStatus.Warning));
        lines.Add(new DiagLine("Edge overlay", !s.EdgeEnabled ? "Off" : !s.ModesStarted ? "On (shown by Drift's tray part)" : $"On, {s.EdgeWindows} of {s.EdgeExpected} window{(s.EdgeExpected == 1 ? "" : "s")} open", !s.EdgeEnabled || !s.ModesStarted || s.EdgeWindows == s.EdgeExpected ? DiagStatus.Info : DiagStatus.Warning));
        lines.Add(new DiagLine("Monitors", MonitorsText(s), s.Monitors.Count == 0 ? DiagStatus.Warning : DiagStatus.Info));
        return lines;
    }

    private static string PresetName(DiagnosticsSnapshot s) => s.EqPresetBuiltIn || s.EqPreset.Length == 0 ? s.EqPreset : "your own preset";

    private static string OutputText(DiagnosticsSnapshot s)
    {
        if (!s.OutputQueried) return "Not checked";
        if (s.OutputError.Length > 0) return "Could not be read";
        if (s.OutputName.Length == 0) return "No playback device found";
        return s.OutputName + (s.OutputState.Length > 0 && s.OutputState != "Active" ? $" ({s.OutputState})" : "");
    }

    private static DiagStatus OutputStatus(DiagnosticsSnapshot s) => !s.OutputQueried || s.OutputError.Length > 0 ? DiagStatus.Warning : s.OutputName.Length == 0 ? DiagStatus.Failed : s.OutputState is "" or "Active" ? DiagStatus.Pass : DiagStatus.Warning;

    private static string CaptureText(DiagnosticsSnapshot s)
    {
        if (s.Leases == 0) return "Idle (it starts when a visualizer is on screen)";
        if (s.CaptureRunning) return s.Hearing ? "Listening" : "Listening, but no sound is coming from the source";
        return s.CaptureProblem.Length > 0 ? "Not listening: " + s.CaptureProblem : "Starting...";
    }

    private static DiagStatus CaptureStatus(DiagnosticsSnapshot s) => s.Leases == 0 ? DiagStatus.Info : s.CaptureRunning ? (s.Hearing ? DiagStatus.Pass : DiagStatus.Warning) : s.CaptureProblem.Length > 0 ? DiagStatus.Failed : DiagStatus.Warning;

    private static string BpmText(DiagnosticsSnapshot s)
    {
        if (s.Leases == 0) return "Not measuring (no visualizer is listening)";
        if (!s.Hearing) return "No sound to measure";
        return Drift.Audio.BpmDisplay.Format(s.Bpm, s.BpmConfidence) + (s.Bpm > 0 ? $", confidence {s.BpmConfidence * 100:0}%" : ", no steady beat found yet");
    }

    private static string FftText(DiagnosticsSnapshot s)
    {
        if (s.Leases == 0) return "Idle";
        if (!s.HasFrame) return "No data yet";
        if (!s.Hearing) return $"Stalled: the last data is {s.FrameAgeMs / 1000:0.#} s old";
        return s.SpectrumHasEnergy ? "Active, receiving sound" : "Active, but the sound is silent";
    }

    private static DiagStatus FftStatus(DiagnosticsSnapshot s) => s.Leases == 0 ? DiagStatus.Info : !s.Hearing ? DiagStatus.Warning : s.SpectrumHasEnergy ? DiagStatus.Pass : DiagStatus.Info;

    private static string MonitorsText(DiagnosticsSnapshot s)
    {
        if (s.Monitors.Count == 0) return "None reported";
        return string.Join("; ", s.Monitors.Select(m => $"{m.Name} {m.Width}x{m.Height}" + (m.ScalePercent > 0 ? $" at {m.ScalePercent}%" : "") + (m.Primary ? " (main)" : "")));
    }

    // ---------- tests ----------

    public static List<DiagResult> Tests(DiagnosticsSnapshot s)
    {
        var r = new List<DiagResult>
        {
            OutputDevice(s), OutputVolume(s), SourceReady(s), CaptureState(s), PerAppSupport(s), PerAppSessions(s), Fft(s), Bpm(s), Equalizer(s), Floating(s), Edge(s), Monitors(s), Files(s), RecentErrors(s), WebView(s),
        };
        return r;
    }

    private static DiagResult OutputDevice(DiagnosticsSnapshot s)
    {
        const string id = "output-device";
        const string title = "Audio output device";
        if (!s.OutputQueried || s.OutputError.Length > 0)
            return new DiagResult(id, title, DiagStatus.Warning, "Windows would not tell Drift about the playback devices" + (s.OutputError.Length > 0 ? ": " + s.OutputError : "") + ".",
                "Open Windows Settings > System > Sound and make sure an output device is selected, then press Refresh. If it keeps happening, restart the Windows Audio service or the PC.");
        if (s.OutputName.Length == 0)
            return new DiagResult(id, title, DiagStatus.Failed, "Windows has no playback device, so there is nothing for the visualizer or the equalizer to hear.",
                "Plug in or switch on speakers or headphones. In Windows Settings > System > Sound, check that the device is enabled (not disabled or unplugged), then press Refresh.");
        if (s.OutputState is not ("" or "Active"))
            return new DiagResult(id, title, DiagStatus.Warning, $"\"{s.OutputName}\" is the default output but Windows reports it as {s.OutputState}.",
                "Reconnect the device or choose another default output in Windows Settings > System > Sound.");
        return new DiagResult(id, title, DiagStatus.Pass, $"{s.OutputName} is the default output ({s.ActiveOutputCount} playback device{(s.ActiveOutputCount == 1 ? "" : "s")} available).");
    }

    private static DiagResult OutputVolume(DiagnosticsSnapshot s)
    {
        const string id = "output-volume";
        const string title = "Output not muted";
        if (s.OutputName.Length == 0 || s.OutputMuted is null) return new DiagResult(id, title, DiagStatus.Info, "Volume could not be read for this device.");
        if (s.OutputMuted == true) return new DiagResult(id, title, DiagStatus.Warning, "The default output is muted, so nothing is audible. (Capture can still see the sound, but you will not hear it.)", "Unmute the speakers with the volume icon in the taskbar.");
        if (s.OutputVolume is { } v && v < 0.02) return new DiagResult(id, title, DiagStatus.Warning, "The output volume is at 0%.", "Raise the volume with the volume icon in the taskbar.");
        return new DiagResult(id, title, DiagStatus.Pass, "The output is not muted.");
    }

    private static DiagResult SourceReady(DiagnosticsSnapshot s)
    {
        const string id = "source";
        const string title = "Selected audio source";
        switch (s.SourceKind)
        {
            case "player":
                return new DiagResult(id, title, DiagStatus.Pass, "Drift Player: the visualizer listens to Drift's own player. It shows movement while the Drift Player plays something.");
            case "app":
                if (!s.LoopbackSupported)
                    return new DiagResult(id, title, DiagStatus.Failed, $"{s.SourceLabel} is selected, but this version of Windows cannot listen to a single application.", "Choose \"System audio\" in Audio Studio > Visualizer > Audio source, or update Windows to version 2004 (build 19041) or newer.");
                if (s.SelectedAppRunning == false)
                    return new DiagResult(id, title, DiagStatus.Warning, $"{s.SourceLabel} is selected but it is not running.", $"Open {s.SourceLabel} (Drift picks it up by itself within a few seconds), or choose another source in Audio Studio > Visualizer > Audio source.");
                return new DiagResult(id, title, DiagStatus.Pass, $"{s.SourceLabel} is selected" + (s.SelectedAppRunning == true ? " and is running." : "."));
            default:
                return s.OutputName.Length == 0
                    ? new DiagResult(id, title, DiagStatus.Failed, "System audio is selected but there is no playback device to listen to.", "Connect an output device (see the audio output check above).")
                    : new DiagResult(id, title, DiagStatus.Pass, "System audio: the visualizer listens to everything Windows plays.");
        }
    }

    private static DiagResult CaptureState(DiagnosticsSnapshot s)
    {
        const string id = "capture";
        const string title = "Audio capture";
        if (s.Leases == 0) return new DiagResult(id, title, DiagStatus.Info, "Capture is idle. That is normal: it starts when a visualizer is on screen and stops when the last one closes, so Drift uses no audio resources in between.");
        if (s.CaptureRunning) return new DiagResult(id, title, DiagStatus.Pass, $"Capture is running for {s.SourceLabel}.");
        if (s.CaptureProblem.Length > 0)
            return new DiagResult(id, title, DiagStatus.Failed, $"Drift could not start listening to {s.SourceLabel}: {s.CaptureProblem}", s.SourceKind == "app" ? "Open the application, or switch the source to \"System audio\" in Audio Studio > Visualizer > Audio source." : "Check that a playback device is connected and enabled in Windows Settings > System > Sound. Drift retries by itself every few seconds.");
        return new DiagResult(id, title, DiagStatus.Warning, "Capture is starting.", "Press Refresh in a moment.");
    }

    private static DiagResult PerAppSupport(DiagnosticsSnapshot s)
    {
        const string id = "per-app-support";
        const string title = "Per-app capture available";
        return s.LoopbackSupported
            ? new DiagResult(id, title, DiagStatus.Pass, $"This Windows (build {s.OsBuild}) supports listening to a single application.")
            : new DiagResult(id, title, DiagStatus.Warning, $"This Windows (build {s.OsBuild}) is too old for per-application capture; \"System audio\" and \"Drift Player\" still work.", "Update Windows to version 2004 (build 19041) or newer to listen to one application at a time.");
    }

    private static DiagResult PerAppSessions(DiagnosticsSnapshot s)
    {
        const string id = "per-app-apps";
        const string title = "Applications with sound";
        if (!s.LoopbackSupported) return new DiagResult(id, title, DiagStatus.Info, "Not applicable on this version of Windows.");
        if (s.AppListError.Length > 0) return new DiagResult(id, title, DiagStatus.Warning, "The list of applications could not be read: " + s.AppListError, "Check the audio output device above, then press Refresh.");
        if (s.AudioAppCount == 0) return new DiagResult(id, title, DiagStatus.Info, "No application has opened an audio session yet.", "Start playing something in a browser, Spotify or a media player, then press Refresh and pick it in Audio Studio > Visualizer > Audio source.");
        return new DiagResult(id, title, DiagStatus.Pass, $"{s.AudioAppCount} application{(s.AudioAppCount == 1 ? "" : "s")} can be listened to ({s.PlayingAppCount} playing sound right now).");
    }

    private static DiagResult Fft(DiagnosticsSnapshot s)
    {
        const string id = "fft";
        const string title = "Visualizer analysis (FFT)";
        if (s.Leases == 0) return new DiagResult(id, title, DiagStatus.Info, "Nothing is listening, so nothing is being analysed. Turn on a visualizer (or open Audio Studio > Visualizer) and press Refresh to test it.");
        if (!s.CaptureRunning) return new DiagResult(id, title, DiagStatus.Warning, "The analysis has no sound to work on because capture is not running.", "See the audio capture check above.");
        if (!s.HasFrame) return new DiagResult(id, title, DiagStatus.Warning, "Capture is running but has not produced any data yet.", "Play something with sound, then press Refresh. If nothing appears, switch the source to \"System audio\".");
        if (!s.Hearing) return new DiagResult(id, title, DiagStatus.Warning, $"The analysis stopped receiving data {s.FrameAgeMs / 1000:0.#} seconds ago: the selected source is silent.", s.SourceKind == "player" ? "Play something in the Drift Player, or switch the source to \"System audio\"." : s.SourceKind == "app" ? $"Play something in {s.SourceLabel}, or switch the source to \"System audio\"." : "Play something on this PC. If you are sure sound is playing, check that the right output device is the Windows default.");
        return s.SpectrumHasEnergy
            ? new DiagResult(id, title, DiagStatus.Pass, "The analysis is receiving sound and producing a spectrum.")
            : new DiagResult(id, title, DiagStatus.Info, "The analysis is running but the sound is silent right now.");
    }

    private static DiagResult Bpm(DiagnosticsSnapshot s)
    {
        const string id = "bpm";
        const string title = "BPM detection";
        if (s.Leases == 0 || !s.Hearing) return new DiagResult(id, title, DiagStatus.Info, "There is no sound being analysed, so there is no tempo to measure. Play music and press Refresh.");
        if (s.Bpm <= 0 || s.BpmConfidence < Drift.Audio.BpmEstimator.ShowConfidence) return new DiagResult(id, title, DiagStatus.Info, "Sound is playing but no steady beat has been found (normal for speech, ambient sound or music without a clear pulse; it needs about 5 seconds of steady rhythm).");
        return new DiagResult(id, title, DiagStatus.Pass, $"{Drift.Audio.BpmDisplay.Format(s.Bpm, s.BpmConfidence)} at {s.BpmConfidence * 100:0}% confidence.");
    }

    private static DiagResult Equalizer(DiagnosticsSnapshot s)
    {
        const string id = "equalizer";
        const string title = "Equalizer";
        if (!s.EqEnabled) return new DiagResult(id, title, DiagStatus.Info, "The equalizer is switched off (it only ever affects the Drift Player).", "Turn it on in Audio Studio > Equalizer if you want it.");
        if (!s.EqPresetKnown) return new DiagResult(id, title, DiagStatus.Warning, "The equalizer is on but its saved preset name is not in the preset list, so the sliders no longer match a preset.", "Choose a preset in Audio Studio > Equalizer, or save the current sliders as a new preset.");
        string detail = $"On, preset: {PresetName(s)}" + (s.EqFlat && Math.Abs(s.EqPreampDb) < 0.05 ? " (flat: it does not change the sound)" : "") + ". It applies to the Drift Player only.";
        return new DiagResult(id, title, DiagStatus.Pass, detail);
    }

    private static DiagResult Floating(DiagnosticsSnapshot s)
    {
        const string id = "floating";
        const string title = "Floating visualizer";
        if (!s.FloatingEnabled) return new DiagResult(id, title, DiagStatus.Info, "The floating visualizer is off.");
        if (!s.ModesStarted) return new DiagResult(id, title, DiagStatus.Info, "The floating visualizer is switched on. It is shown by Drift's tray part, which is not running in this window, so it cannot be tested here.");
        if (s.FloatingOpen) return new DiagResult(id, title, DiagStatus.Pass, "The floating visualizer window is open.");
        return new DiagResult(id, title, DiagStatus.Warning, "The floating visualizer is switched on but its window is not open" + (s.ModesProblem.Length > 0 ? ": " + s.ModesProblem : "") + ".", "Switch it off and on again in Audio Studio > Visualizer > On the desktop. If it keeps failing, export the report and check the log section.");
    }

    private static DiagResult Edge(DiagnosticsSnapshot s)
    {
        const string id = "edge";
        const string title = "Edge overlay";
        if (!s.EdgeEnabled) return new DiagResult(id, title, DiagStatus.Info, "The edge overlay is off.");
        if (!s.ModesStarted) return new DiagResult(id, title, DiagStatus.Info, "The edge overlay is switched on. It is shown by Drift's tray part, which is not running in this window, so it cannot be tested here.");
        if (s.EdgeWindows == s.EdgeExpected && s.EdgeExpected > 0) return new DiagResult(id, title, DiagStatus.Pass, $"The edge overlay is showing on {s.EdgeWindows} monitor{(s.EdgeWindows == 1 ? "" : "s")}.");
        return new DiagResult(id, title, DiagStatus.Warning, $"The edge overlay is switched on but {s.EdgeWindows} of {s.EdgeExpected} overlay windows are open" + (s.ModesProblem.Length > 0 ? ": " + s.ModesProblem : "") + ".", "Switch the edge visualizer off and on again in Audio Studio > Visualizer > On the desktop. After plugging or unplugging a monitor, give it a second to settle.");
    }

    private static DiagResult Monitors(DiagnosticsSnapshot s)
    {
        const string id = "monitors";
        const string title = "Monitors and scaling";
        if (s.Monitors.Count == 0) return new DiagResult(id, title, DiagStatus.Warning, "Windows reported no monitors.", "Press Refresh. If this stays, reconnect the display cable or restart the graphics driver (Win + Ctrl + Shift + B).");
        var scales = s.Monitors.Where(m => m.ScalePercent > 0).Select(m => m.ScalePercent).Distinct().ToList();
        string list = string.Join(", ", s.Monitors.Select(m => $"{m.Width}x{m.Height}" + (m.ScalePercent > 0 ? $" @ {m.ScalePercent}%" : "") + (m.RefreshHz > 0 ? $" {m.RefreshHz} Hz" : "")));
        if (scales.Count > 1) return new DiagResult(id, title, DiagStatus.Info, $"{s.Monitors.Count} monitors with different scaling: {list}. Drift places its windows in physical pixels, so this is handled, but text can look a different size from one screen to the next.");
        return new DiagResult(id, title, DiagStatus.Pass, $"{s.Monitors.Count} monitor{(s.Monitors.Count == 1 ? "" : "s")}: {list}.");
    }

    private static DiagResult Files(DiagnosticsSnapshot s)
    {
        const string id = "settings-folder";
        const string title = "Settings folder";
        return s.SettingsFolderWritable
            ? new DiagResult(id, title, DiagStatus.Pass, "Drift can save its settings and log.")
            : new DiagResult(id, title, DiagStatus.Failed, "Drift cannot write to its settings folder" + (s.SettingsFolderError.Length > 0 ? ": " + s.SettingsFolderError : "") + ", so changes will not be remembered.", "Check that the disk is not full or read-only and that your account may write to %AppData%\\Drift. Security software sometimes blocks this folder: allow Drift in it.");
    }

    private static DiagResult RecentErrors(DiagnosticsSnapshot s)
    {
        const string id = "log-errors";
        const string title = "Recent errors in the log";
        if (s.RecentErrorCount == 0) return new DiagResult(id, title, DiagStatus.Pass, "No errors in the recent log.");
        return new DiagResult(id, title, DiagStatus.Warning, $"{s.RecentErrorCount} error{(s.RecentErrorCount == 1 ? "" : "s")} in the recent log. The newest: {s.LastErrorLine}", "Some errors are harmless (a device that was unplugged). If something is not working, press \"Export report\" and send the file when asking for help.");
    }

    private static DiagResult WebView(DiagnosticsSnapshot s)
    {
        const string id = "webview2";
        const string title = "Video engine (WebView2)";
        return s.WebView2Found
            ? new DiagResult(id, title, DiagStatus.Pass, "Microsoft Edge WebView2 is installed" + (s.WebView2Version.Length > 0 ? " (version " + s.WebView2Version + ")." : "."))
            : new DiagResult(id, title, DiagStatus.Failed, "Microsoft Edge WebView2 Runtime was not found, so videos cannot play.", "Install the \"Evergreen\" WebView2 Runtime from Microsoft (search for \"WebView2 Runtime download\"), then restart Drift.");
    }
}

/// <summary>Scrubs what should not leave the PC from text that goes into a report.</summary>
internal static class ReportRedactor
{
    public static string Clean(string text, string settingsFolder = "", string? userName = null, string? machineName = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        userName ??= Environment.UserName;
        machineName ??= Environment.MachineName;
        string s = text;
        s = RemoveTitles(s);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[A-Za-z]:\\[^\r\n""'<>|*?]*?([A-Za-z0-9_.\- ]+\.cs)(?=[:\s)]|$)", "$1"); // build-machine source paths: keep the file name
        if (settingsFolder.Length > 0) s = s.Replace(settingsFolder, "%AppData%\\Drift", StringComparison.OrdinalIgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"https?://[^\s""'<>]+", m => StripUrl(m.Value));
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", "<email>");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\\\\[^\s\\""']+\\[^\r\n""'<>|*?]*?\.[A-Za-z0-9]{2,5}(?![A-Za-z0-9\\])|\\\\[^\s\\""']+\\[^\r\n""'<>|*?]*", "<network path>");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[A-Za-z]:\\[^\r\n""'<>|*?]*?\.[A-Za-z0-9]{2,5}(?![A-Za-z0-9\\])|[A-Za-z]:\\[^\r\n""'<>|*?]*", m => KeepPath(m.Value)); // up to the file extension when there is one (paths hold spaces), else to the end of the line
        if (machineName.Length >= 3) s = s.Replace(machineName, "<computer>", StringComparison.OrdinalIgnoreCase);
        if (userName.Length >= 3) s = s.Replace(userName, "<user>", StringComparison.OrdinalIgnoreCase);
        return s;
    }

    /// <summary>Drift's log names the user's own videos, downloads and favourites in a few messages; those names are the user's content and never go into a report.</summary>
    private static string RemoveTitles(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(Playlist has \d+ video\(s\)): .*", "$1: <titles removed>");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(Download(?:ed| of) )'[^\r\n]*?'(?= \(|\s+failed|$)", "$1'<title>'");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(online tags for ).*?(?=: |$)", "$1<name>");
        return s;
    }

    private static string StripUrl(string url)
    {
        int q = url.IndexOfAny(new[] { '?', '#' });
        return q >= 0 ? url[..q] + "?<removed>" : url;
    }

    private static string KeepPath(string path)
    {
        // System folders are useful and not personal; anything else (documents, videos, user folders) is replaced.
        string[] keep = { @"C:\Windows\", @"C:\Program Files\", @"C:\Program Files (x86)\", "%AppData%" };
        foreach (string k in keep) if (path.StartsWith(k, StringComparison.OrdinalIgnoreCase)) return path;
        return "<path>";
    }
}

/// <summary>Builds the plain-text diagnostic report. Only facts about the app and the PC's audio and display set-up go in: no files, no recordings, no settings values beyond what is shown here.</summary>
internal static class DiagnosticsReport
{
    public const int MaxLogLines = 150, MaxLineLength = 500;

    public static string Build(DiagnosticsSnapshot s, IReadOnlyList<DiagResult> results, IEnumerable<string> logLines, string settingsFolder = "", string? userName = null, string? machineName = null)
    {
        string Clean(string t) => ReportRedactor.Clean(t, settingsFolder, userName, machineName);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Drift diagnostic report");
        sb.AppendLine("=======================");
        sb.AppendLine($"Created:   {s.Taken.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"Drift:     {s.AppVersion}");
        sb.AppendLine($"Windows:   {Clean(s.OsVersion)} (build {s.OsBuild})");
        sb.AppendLine();
        sb.AppendLine("This report contains: versions, audio and display device names, the checks below and the last lines of Drift's own log, with user names, computer name,");
        sb.AppendLine("file paths, web addresses' parameters and e-mail addresses removed. It does NOT contain: your files, videos, playlists, lyrics, audio recordings or any");
        sb.AppendLine("sound samples, passwords, or your settings. Nothing is sent anywhere: this is a file on your PC that you can read before sharing it.");
        sb.AppendLine();
        sb.AppendLine("Summary: " + DiagnosticsEvaluator.Summary(results));
        sb.AppendLine();
        sb.AppendLine("Live status");
        sb.AppendLine("-----------");
        foreach (DiagLine l in DiagnosticsEvaluator.LiveStatus(s)) sb.AppendLine($"{l.Label,-28} {Clean(l.Value)}");
        sb.AppendLine();
        sb.AppendLine("Checks");
        sb.AppendLine("------");
        foreach (DiagResult r in results)
        {
            sb.AppendLine($"[{DiagnosticsEvaluator.Word(r.Status).ToUpperInvariant(),-7}] {r.Title}");
            sb.AppendLine("          " + Clean(r.Detail));
            if (r.Fix.Length > 0 && r.Status is DiagStatus.Warning or DiagStatus.Failed) sb.AppendLine("          What to do: " + Clean(r.Fix));
        }

        if (s.CollectionNotes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Things that could not be read");
            sb.AppendLine("-----------------------------");
            foreach (string n in s.CollectionNotes) sb.AppendLine("- " + Clean(n));
        }

        sb.AppendLine();
        sb.AppendLine($"Recent log (last {MaxLogLines} lines, cleaned)");
        sb.AppendLine("----------------------------------------");
        int written = 0;
        foreach (string raw in logLines.TakeLast(MaxLogLines))
        {
            string line = Clean(raw.TrimEnd());
            if (line.Length > MaxLineLength) line = line[..MaxLineLength] + "...";
            sb.AppendLine(line);
            written++;
        }

        if (written == 0) sb.AppendLine("(the log is empty)");
        return sb.ToString();
    }
}
