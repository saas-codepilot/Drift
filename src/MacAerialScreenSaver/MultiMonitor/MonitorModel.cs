namespace MacAerialScreenSaver.MultiMonitor;

/// <summary>How the monitors are used: video on the main one only, every monitor on its own, or one video spanning several monitors.</summary>
internal static class MonitorModes
{
    public const string Main = "main", Independent = "independent", Panorama = "panorama";

    /// <summary>An empty or unknown value comes from an older settings file: then the old "all monitors" switch decides.</summary>
    public static string Normalize(string? mode, bool legacyAllMonitors)
    {
        string m = (mode ?? "").Trim().ToLowerInvariant();
        return m is Main or Independent or Panorama ? m : legacyAllMonitors ? Independent : Main;
    }

    public static string Label(string mode) => mode switch
    {
        Independent => "Every monitor plays its own videos",
        Panorama => "Panorama: one video across the chosen monitors",
        _ => "Main monitor only (the others stay black)",
    };
}

/// <summary>What one monitor does. Kept by monitor key even while the monitor is unplugged, so it comes back with its settings.</summary>
internal sealed class MonitorProfile
{
    public const string Video = "video", Off = "off";

    /// <summary>"video" or "off" (black screen; widgets still show).</summary>
    public string Mode { get; set; } = Video;

    /// <summary>The videos this monitor plays: ids from the playlist (library ids, or "file:" and the path). Empty means the whole playlist.</summary>
    public List<string> VideoIds { get; set; } = new();

    /// <summary>What the monitor looked like when it was last connected, shown while it is unplugged.</summary>
    public string LastSeen { get; set; } = "";

    public void Normalize()
    {
        Mode = string.Equals(Mode, Off, StringComparison.OrdinalIgnoreCase) ? Off : Video;
        VideoIds = (VideoIds ?? new List<string>()).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        LastSeen ??= "";
    }
}

/// <summary>The key under which the panorama keeps its own video list in <see cref="SaverSettings.Monitors"/>.</summary>
internal static class MonitorProfiles
{
    public const string PanoramaKey = "PANORAMA";

    public static string Key(string? key) => (key ?? "").Trim().ToUpperInvariant();

    public static MonitorProfile Get(SaverSettings s, string key) =>
        s.Monitors.TryGetValue(Key(key), out MonitorProfile? p) ? p : new MonitorProfile();

    public static MonitorProfile GetOrAdd(SaverSettings s, string key)
    {
        string k = Key(key);
        if (!s.Monitors.TryGetValue(k, out MonitorProfile? p))
        {
            p = new MonitorProfile();
            s.Monitors[k] = p;
        }

        return p;
    }
}
