namespace Drift;

/// <summary>User settings stored as JSON in %AppData%\Drift\settings.json.</summary>
internal sealed class SaverSettings
{
    /// <summary>Full paths of the local video files to play.</summary>
    public List<string> VideoPaths { get; set; } = new();

    /// <summary>Ids of downloaded library videos that take part in playback.</summary>
    public List<string> LibraryVideoIds { get; set; } = new();

    /// <summary>Also play the files in <see cref="VideoPaths"/>.</summary>
    public bool IncludeCustomVideos { get; set; } = true;

    /// <summary>Length of the dissolve between videos, in seconds. 0 means a plain cut.</summary>
    public double FadeSeconds { get; set; } = 2.0;

    /// <summary>True fills the screen (edges may be cropped); false shows the whole picture with black bars.</summary>
    public bool FillScreen { get; set; } = true;

    /// <summary>False plays video on the main monitor only; other monitors stay black.</summary>
    public bool AllMonitors { get; set; } = false;

    /// <summary>Play videos in random order instead of list order.</summary>
    public bool Shuffle { get; set; } = true;

    /// <summary>Screen savers should be silent by default.</summary>
    public bool Muted { get; set; } = true;

    /// <summary>0.0 to 1.0. Only used when Muted is false.</summary>
    public double Volume { get; set; } = 0.5;

    /// <summary>Minutes of inactivity before the standalone watcher starts the saver.</summary>
    public int IdleMinutes { get; set; } = 5;

    /// <summary>Favourite library video ids (the star on a card). Kept across restarts.</summary>
    public List<string> FavoriteIds { get; set; } = new();

    /// <summary>Favourite personal video files (full paths), starred on the My Library tab.</summary>
    public List<string> FavoriteLocalPaths { get; set; } = new();

    /// <summary>
    /// When true, ending the screen saver (a key, a click, the wheel, a touch) locks the PC, so Windows asks for the PIN or password. Off by default,
    /// so nothing changes for anyone who does not turn it on.
    /// </summary>
    public bool LockWhenSaverEnds { get; set; }

    /// <summary>When true, the PC is put to sleep after the screen saver has run without a break for <see cref="SleepAfterMinutes"/>.</summary>
    public bool SleepAfterSaver { get; set; }

    /// <summary>Minutes the screen saver runs before the PC sleeps (only used when <see cref="SleepAfterSaver"/> is on).</summary>
    public int SleepAfterMinutes { get; set; } = SleepTimer.DefaultMinutes;

    /// <summary>
    /// When true, moving the mouse ends the screen saver, like Windows' own screen savers. Off by default: then the mouse only shows the pointer, so
    /// the Dynamic Island and the player controls in the screen saver can be used with it (a key, click, wheel or touch still ends the saver).
    /// </summary>
    public bool EndOnMouseMove { get; set; }

    /// <summary>When true the screen saver does not start (Windows idle start or tray "Start screensaver" still works manually).</summary>
    public bool Paused { get; set; }

    /// <summary>Closing the window keeps Drift running in the notification area (tray). Downloads continue.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Start Drift hidden in the tray when you sign in to Windows.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>"Dark" (default) or "Light". Applied instantly when changed and restored on the next start.</summary>
    public string Theme { get; set; } = "Dark";

    // ---- cinematic playback (all optional: a settings file from an older version simply gets these defaults) ----

    /// <summary>How one video changes to the next (see <see cref="Playback.TransitionStyles"/>). The length is <see cref="FadeSeconds"/>.</summary>
    public string TransitionStyle { get; set; } = Playback.TransitionStyles.Crossfade;

    /// <summary>"smart", "random" or "sequential". Empty in files from older versions: then <see cref="Shuffle"/> decides.</summary>
    public string PlayOrder { get; set; } = "";

    /// <summary>A clip is shown for at least this many seconds (shorter clips repeat). 0 = no minimum.</summary>
    public int MinClipSeconds { get; set; }

    /// <summary>A clip is shown for at most this many seconds. 0 = the whole clip.</summary>
    public int MaxClipSeconds { get; set; }

    /// <summary>"fill", "smartcrop", "fit" or "original". Empty in older files: then <see cref="FillScreen"/> decides.</summary>
    public string FitMode { get; set; } = "";

    /// <summary>Where a cropped picture is anchored, in percent (50 = centred).</summary>
    public double CropX { get; set; } = 50;

    public double CropY { get; set; } = 50;

    /// <summary>Percent, 100 = unchanged.</summary>
    public double Brightness { get; set; } = 100;

    public double Contrast { get; set; } = 100;

    public double Saturation { get; set; } = 100;

    /// <summary>A very light warm tint, 0 to 30 percent.</summary>
    public double Warmth { get; set; }

    /// <summary>1.0 = normal speed.</summary>
    public double PlaybackSpeed { get; set; } = 1.0;

    /// <summary>Sound fades out and in at a transition instead of switching.</summary>
    public bool AudioFade { get; set; } = true;

    /// <summary>Videos that never play sound, even when sound is on.</summary>
    public List<string> SilentVideoIds { get; set; } = new();

    /// <summary>Restart the player and skip broken videos by itself.</summary>
    public bool AutoRecover { get; set; } = true;

    // ---- multiple monitors (all optional: older files get the old behaviour) ----

    /// <summary>"main", "independent" or "panorama" (see <see cref="MultiMonitor.MonitorModes"/>). Empty in older files: then <see cref="AllMonitors"/> decides.</summary>
    public string MonitorMode { get; set; } = "";

    /// <summary>With several monitors playing, true deals the videos from one shared order so two monitors do not show the same video at once.</summary>
    public bool SharedShuffle { get; set; }

    /// <summary>Monitor key (for example DISPLAY2) to what that monitor does. Entries of unplugged monitors are kept.</summary>
    public Dictionary<string, MultiMonitor.MonitorProfile> Monitors { get; set; } = new();

    /// <summary>The monitors the panorama spans, by key.</summary>
    public List<string> PanoramaMonitors { get; set; } = new();

    private static string Monitors_Key(string key) => key.Trim().ToUpperInvariant();

    /// <summary>Repairs values that are missing or out of range (e.g. from a hand-edited file).</summary>
    public void Normalize()
    {
        VideoPaths ??= new List<string>();
        VideoPaths = VideoPaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        LibraryVideoIds ??= new List<string>();
        LibraryVideoIds = LibraryVideoIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        FadeSeconds = double.IsNaN(FadeSeconds) ? 2.0 : Math.Clamp(FadeSeconds, 0.0, 8.0);
        Volume = double.IsNaN(Volume) ? 0.5 : Math.Clamp(Volume, 0.0, 1.0);
        IdleMinutes = Math.Clamp(IdleMinutes, 1, 240);
        SleepAfterMinutes = SleepTimer.ClampMinutes(SleepAfterMinutes);
        FavoriteIds ??= new List<string>();
        FavoriteIds = FavoriteIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        FavoriteLocalPaths ??= new List<string>();
        FavoriteLocalPaths = FavoriteLocalPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Theme = ThemeManager.Normalize(Theme);

        MonitorMode = MultiMonitor.MonitorModes.Normalize(MonitorMode, AllMonitors);
        AllMonitors = MonitorMode != MultiMonitor.MonitorModes.Main;
        var cleaned = new Dictionary<string, MultiMonitor.MonitorProfile>(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, MultiMonitor.MonitorProfile? profile) in Monitors ?? new Dictionary<string, MultiMonitor.MonitorProfile>())
        {
            if (string.IsNullOrWhiteSpace(key) || profile is null) continue;
            profile.Normalize();
            cleaned[Monitors_Key(key)] = profile;
        }

        Monitors = cleaned;
        PanoramaMonitors = (PanoramaMonitors ?? new List<string>()).Where(k => !string.IsNullOrWhiteSpace(k)).Select(Monitors_Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        TransitionStyle = Playback.TransitionStyles.Normalize(TransitionStyle);
        PlayOrder = Playback.PlayOrders.Normalize(PlayOrder, Shuffle);
        Shuffle = PlayOrder != Playback.PlayOrders.Sequential;
        FitMode = Playback.DisplayModes.Normalize(FitMode, FillScreen);
        FillScreen = FitMode is Playback.DisplayModes.Fill or Playback.DisplayModes.SmartCrop;
        MinClipSeconds = Math.Clamp(MinClipSeconds, 0, 600);
        MaxClipSeconds = MaxClipSeconds <= 0 ? 0 : Math.Clamp(MaxClipSeconds, Math.Max(5, MinClipSeconds), 3600);
        CropX = Num(CropX, 50, 0, 100);
        CropY = Num(CropY, 50, 0, 100);
        Brightness = Num(Brightness, 100, 60, 140);
        Contrast = Num(Contrast, 100, 60, 140);
        Saturation = Num(Saturation, 100, 0, 160);
        Warmth = Num(Warmth, 0, 0, 30);
        PlaybackSpeed = Num(PlaybackSpeed, 1.0, 0.5, 1.5);
        SilentVideoIds ??= new List<string>();
        SilentVideoIds = SilentVideoIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static double Num(double value, double fallback, double min, double max) =>
        double.IsNaN(value) || double.IsInfinity(value) ? fallback : Math.Clamp(value, min, max);
}
