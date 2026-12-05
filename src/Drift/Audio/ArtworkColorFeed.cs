using System.Windows.Media;
using System.Windows.Threading;
using Drift.Dynamic;

namespace Drift.Audio;

/// <summary>
/// Keeps the visualizers' "match the artwork" colours up to date by itself. Until now only a visible Island window told the visualizer which colours the
/// song has, so the edge glow and the floating visualizer stayed on the default colours whenever the Island was hidden (or its own artwork theme was off).
/// This feed looks at the same song the Island would show (the source chosen in Dynamic Studio, else what is playing) and takes the same colours from its
/// picture. It does nothing, and asks Windows for nothing, unless a visualizer that uses artwork colours is switched on.
/// </summary>
internal sealed class ArtworkColorFeed
{
    private static readonly Lazy<ArtworkColorFeed> SharedLazy = new(() => new ArtworkColorFeed(AudioStudio.Shared, MediaSessionService.Shared, () => DesktopIslandController.Shared.Settings.PreferredSourceId));

    private readonly AudioStudio _studio;
    private readonly MediaSessionService _media;
    private readonly Func<string> _preferredSource;
    private readonly Func<byte[]?, ArtworkTheme?> _themeOf;
    private readonly Func<DateTime> _now;
    private DispatcherTimer? _timer;

    public ArtworkColorFeed(AudioStudio studio, MediaSessionService media, Func<string> preferredSource, Func<byte[]?, ArtworkTheme?>? themeOf = null, Func<DateTime>? now = null)
    {
        _studio = studio;
        _media = media;
        _preferredSource = preferredSource;
        _themeOf = themeOf ?? ArtworkThemes.For;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public static ArtworkColorFeed Shared => SharedLazy.Value;

    /// <summary>How often the song is looked at. A new song's colours arrive within this time.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>True when something on screen would use the artwork colours: the default colour mode with the option on, in a visualizer that is switched on.</summary>
    public static bool Wanted(AudioStudioSettings s) =>
        s.Visualizer.ArtworkColors && s.Visualizer.ColorMode == "drift" && (s.Edge.Enabled || s.Floating.Enabled || s.Visualizer.ShowInIsland);

    /// <summary>One look at the song. Returns true when the colours changed. Public to the tests, which call it instead of waiting for the timer.</summary>
    internal bool Update()
    {
        if (!Wanted(_studio.Settings)) return false; // nothing would show them: leave whatever the Island set, and do not poll Windows

        MediaSessionInfo? song = SourceChooser.Pick(_media.Poll(_now()), _preferredSource());
        ArtworkTheme? theme = song is null ? null : _themeOf(song.Art);
        Color? start = theme?.Start, end = theme?.End;
        if (start == _studio.ArtworkStart && end == _studio.ArtworkEnd) return false;
        _studio.SetArtwork(start, end);
        return true;
    }

    /// <summary>Starts looking (on the screen thread). Safe to call twice.</summary>
    public void Start()
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Interval };
        _timer.Tick += (_, _) =>
        {
            try
            {
                Update();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.IO.IOException)
            {
                AppLog.Error("Artwork colours: could not read the song", ex); // a timer that throws would end the app
            }
        };
        _timer.Start();
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    internal bool Running => _timer is not null;
}
