using System.IO;

namespace MacAerialScreenSaver.Library;

/// <summary>Which video files each engine can play.</summary>
internal static class MediaFormats
{
    /// <summary>WebM and Ogg need the web engine (WebView2). The stock Windows media stack cannot play them.</summary>
    public static bool NeedsWebEngine(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".webm", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".ogv", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase);
    }

    public static bool CanPlayWithMediaElement(string path) => VideoSupport.HasSupportedExtension(path);

    /// <summary>Everything the web engine is asked to try. MKV and MOV may or may not work, depending on the codec inside.</summary>
    public static readonly IReadOnlyList<string> WebEngineExtensions =
        new[] { ".mp4", ".m4v", ".mov", ".webm", ".ogv", ".mkv" };

    public static bool CanPlayWithWebEngine(string path) =>
        WebEngineExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Why a custom file cannot be played, or null when it looks fine.</summary>
    public static string? Problem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "No file chosen.";
        }

        if (!File.Exists(path))
        {
            return "The file was not found. It may have been moved or deleted.";
        }

        if (!CanPlayWithMediaElement(path) && !CanPlayWithWebEngine(path))
        {
            return "This file type is not supported. Use MP4, M4V, MOV, WebM, OGV, MKV or WMV.";
        }

        return null;
    }

    /// <summary>Filter text for the Open File dialog of the "My videos" tab.</summary>
    public static string OpenFileDialogFilter
    {
        get
        {
            string patterns = string.Join(";", WebEngineExtensions.Concat(VideoSupport.SupportedExtensions)
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(e => "*" + e));
            return $"Video files ({patterns})|{patterns}";
        }
    }
}

/// <summary>One video in the playlist.</summary>
/// <summary>
/// <paramref name="TrimStart"/> and <paramref name="TrimEnd"/> are seconds of the file that are never shown (an end card
/// or a title card that belongs to the original footage). The file itself is never altered.
/// </summary>
internal sealed record PlaylistEntry(string Id, string FilePath, string Title, string Credit, bool FromLibrary,
    double TrimStart = 0, double TrimEnd = 0);

internal sealed record PlaylistResult(IReadOnlyList<PlaylistEntry> Entries, IReadOnlyList<string> Problems);

internal static class PlaylistBuilder
{
    /// <summary>Selected downloaded library videos first, then the user's own files. Missing items are reported, not fatal.</summary>
    public static PlaylistResult Build(SaverSettings settings, LibraryStore store, Catalog catalog)
    {
        var entries = new List<PlaylistEntry>();
        var problems = new List<string>();

        foreach (string id in settings.LibraryVideoIds)
        {
            string? path = store.PathOf(id);
            if (path is null)
            {
                CatalogItem? item = catalog.FindItem(id);
                problems.Add($"\"{item?.Title ?? id}\" is selected but not downloaded.");
                continue;
            }

            StoredVideo stored = store.Get(id)!;
            CatalogItem? known = catalog.FindItem(id);
            entries.Add(new PlaylistEntry(id, path, stored.Title, CreditText(stored), true,
                Math.Max(0, known?.StartTrimSeconds ?? 0), Math.Max(0, known?.EndTrimSeconds ?? 0)));
        }

        if (settings.IncludeCustomVideos)
        {
            foreach (string path in settings.VideoPaths)
            {
                VideoCheckResult check = VideoSupport.Check(path);
                bool webOk = MediaFormats.CanPlayWithWebEngine(path) && File.Exists(path);
                if (check == VideoCheckResult.Ok || webOk)
                {
                    entries.Add(new PlaylistEntry("file:" + path, path, Path.GetFileNameWithoutExtension(path), "", false));
                }
                else
                {
                    problems.Add($"{VideoSupport.Describe(check)} ({path})");
                }
            }
        }

        return new PlaylistResult(entries, problems);
    }

    /// <summary>"Title - Author, CC BY 3.0" for the on-screen credit line (CC BY needs the author named).</summary>
    public static string CreditText(StoredVideo v)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(v.Author))
        {
            parts.Add(v.Author);
        }

        if (!string.IsNullOrWhiteSpace(v.LicenseName))
        {
            parts.Add(v.LicenseName);
        }

        return parts.Count == 0 ? v.Title : $"{v.Title} - {string.Join(", ", parts)}";
    }
}

/// <summary>
/// Hands out playlist positions one at a time. With shuffle on, each pass is a new random order and the first
/// video of a new pass is never the one that just played (when there is more than one video).
/// </summary>
internal sealed class PlaylistCursor
{
    private readonly int _count;
    private readonly bool _shuffle;
    private readonly Random _random;
    private int[] _order = Array.Empty<int>();
    private int _position;
    private int _last = -1;

    public PlaylistCursor(int count, bool shuffle, Random? random = null)
    {
        _count = Math.Max(0, count);
        _shuffle = shuffle;
        _random = random ?? new Random();
        _position = int.MaxValue;
    }

    /// <summary>Index of the next video to play, or -1 when the playlist is empty.</summary>
    public int Next()
    {
        if (_count == 0)
        {
            return -1;
        }

        if (_position >= _count)
        {
            NewPass();
        }

        _last = _order[_position++];
        return _last;
    }

    private void NewPass()
    {
        _order = Enumerable.Range(0, _count).ToArray();
        if (_shuffle)
        {
            for (int i = _order.Length - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                (_order[i], _order[j]) = (_order[j], _order[i]);
            }

            if (_count > 1 && _order[0] == _last)
            {
                int swap = _random.Next(1, _count);
                (_order[0], _order[swap]) = (_order[swap], _order[0]);
            }
        }

        _position = 0;
    }
}

/// <summary>Chooses which monitor shows video when "all monitors" is off.</summary>
internal static class MonitorSelector
{
    /// <summary>Index of the monitor with the primary flag, or 0.</summary>
    public static int PickPrimary(IReadOnlyList<bool> isPrimary)
    {
        for (int i = 0; i < isPrimary.Count; i++)
        {
            if (isPrimary[i])
            {
                return i;
            }
        }

        return 0;
    }
}
