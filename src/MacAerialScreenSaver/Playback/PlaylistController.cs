using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Playback;

/// <summary>
/// Decides which video comes next and when to give up. The page asks for videos ("need"), the controller answers from
/// the playlist order. If video after video fails to play, it reports that nothing works instead of looping on errors forever.
/// </summary>
internal sealed class PlaylistController
{
    private readonly IReadOnlyList<PlaylistEntry> _entries;
    private readonly PlaylistCursor _cursor;
    private readonly List<string> _failures = new();

    public PlaylistController(IReadOnlyList<PlaylistEntry> entries, bool shuffle, Random? random = null)
    {
        _entries = entries;
        _cursor = new PlaylistCursor(entries.Count, shuffle, random);
    }

    public int Count => _entries.Count;

    public IReadOnlyList<PlaylistEntry> Entries => _entries;

    public int ConsecutiveFailures { get; private set; }

    /// <summary>What went wrong with the videos that failed since the last one that played.</summary>
    public IReadOnlyList<string> RecentFailures => _failures;

    public PlaylistEntry? NextEntry()
    {
        int index = _cursor.Next();
        return index < 0 ? null : _entries[index];
    }

    public PlaylistEntry? Find(string id) => _entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

    public void ReportPlaying(string id)
    {
        ConsecutiveFailures = 0;
        _failures.Clear();
    }

    /// <summary>Records a failed video. Returns true when it is time to give up (every video has failed in a row).</summary>
    public bool ReportError(string id, string text)
    {
        ConsecutiveFailures++;
        PlaylistEntry? e = Find(id);
        _failures.Add($"{e?.Title ?? id}: {text}");
        return ConsecutiveFailures >= Math.Max(2, _entries.Count);
    }
}
