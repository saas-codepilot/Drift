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
}

/// <summary>
/// Windows starts a .scr file with one of these command lines:
///   /s            run the saver
///   /c or /c:1234 configure (optional parent window handle)
///   /p 1234       preview inside window handle 1234
/// Matching is case-insensitive and "-" is accepted instead of "/".
/// </summary>
internal sealed record LaunchOptions(LaunchMode Mode, IntPtr ParentWindow)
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
            _ => LaunchMode.Configure, // "/c", "-c", or anything unknown
        };

        return new LaunchOptions(mode, handle);
    }
}
