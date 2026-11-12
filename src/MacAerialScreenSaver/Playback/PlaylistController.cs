using System.IO;
using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Playback;

/// <summary>
/// Decides which video comes next and when to give up. The page asks for videos ("need"), the controller answers from
/// the playlist order. Videos whose file has gone missing, or that failed twice in this session, are skipped. If video
/// after video fails to play, it reports that nothing works instead of looping on errors forever.
/// </summary>
internal sealed class PlaylistController
{
    private readonly IReadOnlyList<PlaylistEntry> _entries;
    private readonly PlaybackSequencer _sequencer;
    private readonly PlayHistory? _history;
    private readonly Func<string, bool> _fileExists;
    private readonly List<string> _failures = new();
    private readonly List<string> _skipped = new();

    public PlaylistController(IReadOnlyList<PlaylistEntry> entries, string order, Random? random = null, PlayHistory? history = null,
        Func<string, bool>? fileExists = null, PlaybackHealth? health = null)
    {
        _entries = entries;
        _history = history;
        _fileExists = fileExists ?? File.Exists;
        Health = health ?? new PlaybackHealth();
        _sequencer = new PlaybackSequencer(entries.Select(e => e.Id).ToList(), order, random, () => _history?.Recent ?? Array.Empty<string>());
    }

    /// <summary>The older form: shuffle on means smart shuffle. It does not look at the disk (the playlist was already checked), exactly as before.</summary>
    public PlaylistController(IReadOnlyList<PlaylistEntry> entries, bool shuffle, Random? random = null)
        : this(entries, shuffle ? PlayOrders.Smart : PlayOrders.Sequential, random, null, _ => true)
    {
    }

    /// <summary>Several monitors with shared shuffle: asks whether a video is free (not on another monitor right now). Null means every video is allowed.</summary>
    public Func<string, bool>? IsFreeElsewhere { get; set; }

    /// <summary>Called when a video has really started, so other monitors can avoid it.</summary>
    public Action<string>? OnPlaying { get; set; }

    public int Count => _entries.Count;

    public IReadOnlyList<PlaylistEntry> Entries => _entries;

    public PlaybackHealth Health { get; }

    public int ConsecutiveFailures { get; private set; }

    /// <summary>What went wrong with the videos that failed since the last one that played.</summary>
    public IReadOnlyList<string> RecentFailures => _failures;

    /// <summary>Videos that were passed over because the file is gone or they failed repeatedly.</summary>
    public IReadOnlyList<string> Skipped => _skipped;

    /// <summary>The next playable video, or null when the playlist is empty or none of its videos can be played.</summary>
    public PlaylistEntry? NextEntry()
    {
        int index = _sequencer.Next(IsPlayable);
        if (index < 0 && IsFreeElsewhere is not null)
        {
            // Fewer videos than monitors: showing the same video twice is better than showing nothing.
            Func<string, bool>? keep = IsFreeElsewhere;
            IsFreeElsewhere = null;
            try
            {
                index = _sequencer.Next(IsPlayable);
            }
            finally
            {
                IsFreeElsewhere = keep;
            }
        }

        return index < 0 ? null : _entries[index];
    }

    private bool IsPlayable(int index)
    {
        PlaylistEntry e = _entries[index];
        if (Health.ShouldSkip(e.Id))
        {
            Note($"{e.Title}: skipped because it failed more than once.");
            return false;
        }

        if (IsFreeElsewhere is not null && !IsFreeElsewhere(e.Id)) return false;

        if (!_fileExists(e.FilePath))
        {
            Note($"{e.Title}: the file is missing.");
            return false;
        }

        return true;
    }

    private void Note(string text)
    {
        if (!_skipped.Contains(text))
        {
            _skipped.Add(text);
            AppLog.Info("Playlist: " + text);
        }
    }

    public PlaylistEntry? Find(string id) => _entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

    public void ReportPlaying(string id)
    {
        ConsecutiveFailures = 0;
        _failures.Clear();
        Health.VideoPlayed(id);
        _history?.RecordPlayed(id);
        OnPlaying?.Invoke(id);
    }

    /// <summary>Records a failed video. Returns true when it is time to give up (every video has failed in a row).</summary>
    public bool ReportError(string id, string text)
    {
        ConsecutiveFailures++;
        Health.VideoFailed(id);
        PlaylistEntry? e = Find(id);
        _failures.Add($"{e?.Title ?? id}: {text}");
        return ConsecutiveFailures >= Math.Max(2, _entries.Count);
    }
}
