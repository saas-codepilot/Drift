namespace MacAerialScreenSaver;

/// <summary>User settings stored as JSON in %AppData%\MacAerialScreenSaver\settings.json.</summary>
internal sealed class SaverSettings
{
    /// <summary>Full paths of the local video files to play.</summary>
    public List<string> VideoPaths { get; set; } = new();

    /// <summary>Play videos in random order instead of list order.</summary>
    public bool Shuffle { get; set; } = true;

    /// <summary>Screen savers should be silent by default.</summary>
    public bool Muted { get; set; } = true;

    /// <summary>0.0 to 1.0. Only used when Muted is false.</summary>
    public double Volume { get; set; } = 0.5;

    /// <summary>Minutes of inactivity before the standalone watcher starts the saver.</summary>
    public int IdleMinutes { get; set; } = 5;

    /// <summary>Repairs values that are missing or out of range (e.g. from a hand-edited file).</summary>
    public void Normalize()
    {
        VideoPaths ??= new List<string>();
        VideoPaths = VideoPaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        Volume = double.IsNaN(Volume) ? 0.5 : Math.Clamp(Volume, 0.0, 1.0);
        IdleMinutes = Math.Clamp(IdleMinutes, 1, 240);
    }
}
