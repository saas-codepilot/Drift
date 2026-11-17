namespace MacAerialScreenSaver;

internal enum LaunchMode
{
    /// <summary>/s - show the screen saver fullscreen.</summary>
    Run,

    /// <summary>/c - show the settings. Also used when started with no arguments.</summary>
    Configure,

    /// <summary>/p HWND - render inside the tiny preview window in Windows' settings dialog.</summary>
    Preview,

    /// <summary>/trial - open the playback trial that compares MediaElement and WebView2. Not a Windows argument.</summary>
    Trial,

    /// <summary>/diagnose [file] - test the connection to the video source without opening a window, write a report. Not a Windows argument.</summary>
    Diagnose,

    /// <summary>/selftest folder - play downloaded videos in the real player and report what happened. For CI and support. Not a Windows argument.</summary>
    SelfTest,

    /// <summary>/codecs [file] - ask WebView2 which codecs this PC can decode (H.264, VP9, AV1, HEVC) and write the answer. Not a Windows argument.</summary>
    Codecs,

    /// <summary>/tabtest [file] - open the real settings window, show every tab in turn and report any error or hidden window. For CI and support. Not a Windows argument.</summary>
    TabTest,

    /// <summary>/mediatest [file] [play|pause|toggle|next|prev|back|fwd|volume=0.5] - list the Windows media sessions with what each supports, optionally send one command and report the state afterwards. For support.</summary>
    MediaTest,

    /// <summary>/tray - start hidden in the notification area (used by "Start with Windows").</summary>
    Tray,
}

/// <summary>
/// Windows starts a .scr file with one of these command lines:
///   /s            run the saver
///   /c or /c:1234 configure (optional parent window handle)
///   /p 1234       preview inside window handle 1234
/// Matching is case-insensitive and "-" is accepted instead of "/".
/// </summary>
///
/// "/s /test" is the same as "/s" but marks the run as a manual test started from the settings window (it only changes
/// the log text), so a test is never confused with a run started by Windows after the idle time.
internal sealed record LaunchOptions(LaunchMode Mode, IntPtr ParentWindow, bool IsManualTest = false, string? Extra = null)
{
    public static LaunchOptions Parse(string[] args)
    {
        if (args is null || args.Length == 0)
        {
            return new LaunchOptions(LaunchMode.Configure, IntPtr.Zero);
        }

        string first = (args[0] ?? string.Empty).Trim().ToLowerInvariant();
        string? handleText = args.Length > 1 ? args[1] : null;

        int colon = first.IndexOf(':');
        if (colon > 0)
        {
            handleText = first[(colon + 1)..];
            first = first[..colon];
        }

        IntPtr handle = IntPtr.Zero;
        if (handleText is not null && long.TryParse(handleText.Trim(), out long value))
        {
            handle = new IntPtr(value);
        }

        LaunchMode mode = first switch
        {
            "/s" or "-s" => LaunchMode.Run,
            "/p" or "-p" => LaunchMode.Preview,
            "/trial" or "-trial" => LaunchMode.Trial,
            "/diagnose" or "-diagnose" => LaunchMode.Diagnose,
            "/selftest" or "-selftest" => LaunchMode.SelfTest,
            "/codecs" or "-codecs" => LaunchMode.Codecs,
            "/tabtest" or "-tabtest" => LaunchMode.TabTest,
            "/mediatest" or "-mediatest" => LaunchMode.MediaTest,
            "/tray" or "-tray" => LaunchMode.Tray,
            _ => LaunchMode.Configure, // "/c", "-c", or anything unknown
        };

        bool manualTest = mode == LaunchMode.Run && args.Skip(1).Any(a => string.Equals(a?.Trim(), "/test", StringComparison.OrdinalIgnoreCase));
        string? extra = mode is LaunchMode.Diagnose or LaunchMode.SelfTest or LaunchMode.Codecs or LaunchMode.TabTest or LaunchMode.MediaTest && args.Length > 1 ? args[1] : null;
        return new LaunchOptions(mode, handle, manualTest, extra);
    }
}
