namespace MacAerialScreenSaver;

/// <summary>User settings stored as JSON in %AppData%\MacAerialScreenSaver\settings.json.</summary>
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

    /// <summary>When true, the PC is put to sleep after the screen saver has run without a break for <see cref="SleepAfterMinutes"/>.</summary>
    public bool SleepAfterSaver { get; set; }

    /// <summary>Minutes the screen saver runs before the PC sleeps (only used when <see cref="SleepAfterSaver"/> is on).</summary>
    public int SleepAfterMinutes { get; set; } = SleepTimer.DefaultMinutes;

    /// <summary>When true the screen saver does not start (Windows idle start or tray "Start screensaver" still works manually).</summary>
    public bool Paused { get; set; }

    /// <summary>Closing the window keeps AeroScape running in the notification area (tray). Downloads continue.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Start AeroScape hidden in the tray when you sign in to Windows.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>"Dark" (default) or "Light". Applied instantly when changed and restored on the next start.</summary>
    public string Theme { get; set; } = "Dark";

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
    }
}
