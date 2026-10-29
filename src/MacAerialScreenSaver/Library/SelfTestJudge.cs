namespace MacAerialScreenSaver.Library;

/// <summary>
/// Collects what the real player reports during "/selftest" and decides pass or fail. Passing needs two different
/// videos to have played with a real decoded size, at least one crossfade to have completed, and no error, fatal
/// failure or switch to the fallback player. Nothing here is mocked: the events come from the running player.
/// </summary>
internal sealed class SelfTestJudge
{
    private readonly List<string> _lines = new();
    private readonly HashSet<string> _playing = new();
    private int _crossfades;
    private int _problems;
    private bool _zeroSize;

    public void Add(string kind, string text)
    {
        lock (_lines)
        {
            _lines.Add($"{kind}: {text}");
            switch (kind)
            {
                case "playing":
                    // text is "id|width|height"
                    string[] parts = text.Split('|');
                    _playing.Add(parts[0]);
                    if (parts.Length < 3 || !int.TryParse(parts[1], out int w) || !int.TryParse(parts[2], out int h) || w <= 0 || h <= 0)
                    {
                        _zeroSize = true;
                    }

                    break;
                case "log":
                    if (text.Contains("crossfade #", StringComparison.Ordinal) && text.Contains("done", StringComparison.Ordinal))
                    {
                        _crossfades++;
                    }

                    break;
                case "error":
                case "fatal":
                case "fallback":
                    _problems++;
                    break;
            }
        }
    }

    public bool Done
    {
        get
        {
            lock (_lines)
            {
                return (_playing.Count >= 2 && _crossfades >= 1) || _problems > 0;
            }
        }
    }

    public bool Passed
    {
        get
        {
            lock (_lines)
            {
                return _playing.Count >= 2 && _crossfades >= 1 && _problems == 0 && !_zeroSize;
            }
        }
    }

    public string Report(bool timedOut)
    {
        lock (_lines)
        {
            string verdict = Passed
                ? "PASS: two videos played in the real WebView2 player with a real decoded size, and the crossfade between them completed."
                : "FAIL: " + (timedOut ? "timed out before two videos and a crossfade were seen. " : "") +
                  (_problems > 0 ? "The player reported a problem. " : "") + (_zeroSize ? "A video reported size 0x0. " : "") +
                  $"(videos seen: {_playing.Count}, crossfades: {_crossfades})";
            return verdict + Environment.NewLine + string.Join(Environment.NewLine, _lines);
        }
    }
}
