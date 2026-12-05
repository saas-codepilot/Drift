namespace Drift.Dynamic;

internal enum PopupStep { None, Expand, Collapse }

/// <summary>
/// The "new track" popup: when a different song starts playing, the Island opens (artwork, title, artist), stays for a few seconds, then goes back to compact.
/// This class only decides; the Island window does the opening and closing. It never closes an Island the user opened or closed themselves.
/// </summary>
internal sealed class TrackPopup
{
    /// <summary>While the mouse is over the Island it stays open at least this much longer.</summary>
    public const double HoverGraceSeconds = 1.5;

    /// <summary>
    /// For this long after the first look, a change of song is only noted: Windows has not listed its players yet at start-up, so the song that was already
    /// playing would look like a new one.
    /// </summary>
    public const double WarmupSeconds = 3;

    private string? _lastKey; // null until the first look
    private DateTime? _firstLookUtc;
    private DateTime _endsUtc;
    private bool _active;

    /// <summary>True while a popup that this class opened is showing.</summary>
    public bool Active => _active;

    /// <param name="key">Which song is showing (empty = nothing).</param>
    /// <param name="playing">The song is playing (a paused song does not pop up).</param>
    /// <param name="allowed">The setting is on and neither Quiet Hours nor Focus Mode asks for silence.</param>
    /// <param name="expanded">The Island is open right now.</param>
    /// <param name="hovered">The mouse is over the Island.</param>
    public PopupStep Next(string key, bool playing, bool allowed, bool expanded, bool hovered, DateTime nowUtc, int seconds)
    {
        _firstLookUtc ??= nowUtc;
        bool warm = (nowUtc - _firstLookUtc.Value).TotalSeconds < WarmupSeconds;
        bool changed = !warm && _lastKey is not null && key.Length > 0 && key != _lastKey;
        _lastKey = key;
        var length = TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 60));

        if (_active)
        {
            if (!expanded)
            {
                _active = false; // the user closed it themselves: leave it closed
                return PopupStep.None;
            }

            if (!allowed)
            {
                _active = false;
                return PopupStep.Collapse; // quiet hours or focus began meanwhile
            }

            if (changed && playing) _endsUtc = nowUtc + length; // another song while the popup is up: show it for the full time
            if (hovered && _endsUtc < nowUtc + TimeSpan.FromSeconds(HoverGraceSeconds)) _endsUtc = nowUtc + TimeSpan.FromSeconds(HoverGraceSeconds);
            if (nowUtc >= _endsUtc)
            {
                _active = false;
                return PopupStep.Collapse;
            }

            return PopupStep.None;
        }

        if (!changed || !playing || !allowed || expanded) return PopupStep.None; // an Island the user already opened is left as it is
        _active = true;
        _endsUtc = nowUtc + length;
        return PopupStep.Expand;
    }

    /// <summary>Forgets a popup in progress (the Island was closed or the feature switched off).</summary>
    public void Cancel() => _active = false;
}
