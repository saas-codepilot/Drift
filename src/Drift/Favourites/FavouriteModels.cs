using System.IO;
using System.Text.Json;
using Drift.Dynamic;

namespace Drift.Favourites;

internal enum FavouriteStatus { Saved, Searching, Downloading, Downloaded, NoFreeCopy, Error }

/// <summary>One favourite song: the details the Island knew when the heart was pressed, and what happened to the free-copy download.</summary>
internal sealed class FavouriteEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string Source { get; set; } = "";
    public double DurationSeconds { get; set; }
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
    public FavouriteStatus Status { get; set; } = FavouriteStatus.Saved;
    public string Note { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Format { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string LicenseName { get; set; } = "";
    public string LicenseUrl { get; set; } = "";
    public string Author { get; set; } = "";
    public int Attempts { get; set; }

    /// <summary>One of <see cref="FavouriteMoods"/> keys ("sad", "romantic", ... or "other" when nothing was recognised).</summary>
    public string Mood { get; set; } = FavouriteMoods.Other;

    /// <summary>A genre such as "Pop" or "Qawwali"; empty when unknown.</summary>
    public string Genre { get; set; } = "";

    /// <summary>"" = not sorted yet, "auto" = sorted by Drift from the title, the lyrics and online tags, "you" = chosen by the user (never overwritten).</summary>
    public string SortedBy { get; set; } = "";

    public string DisplayName => Artist.Length > 0 ? Artist + " - " + Title : Title;

    public static FavouriteEntry From(MediaSessionInfo s) => new()
    {
        Key = FavouriteKey.For(s.Title, s.Artist),
        Title = s.Title.Trim(),
        Artist = s.Artist.Trim(),
        Album = s.Album.Trim(),
        Source = s.Source,
        DurationSeconds = s.Duration.TotalSeconds,
    };
}

/// <summary>The moods the Favourites tabs are made of. The key is what is saved; the label is what is shown.</summary>
internal static class FavouriteMoods
{
    public const string Other = "other";

    public static readonly (string Key, string Label)[] All =
    {
        ("sad", "Sad"), ("romantic", "Romantic"), ("happy", "Happy"), ("party", "Party"),
        ("chill", "Chill"), ("energetic", "Energetic"), ("devotional", "Devotional"), (Other, "Unsorted"),
    };

    public static string Label(string key) => All.FirstOrDefault(m => m.Key == key).Label ?? "Unsorted";

    public static string Normalize(string? key) => All.Any(m => m.Key == key) ? key! : Other;
}

internal static class FavouriteKey
{
    /// <summary>The same song from another tab, with "(Official Video)" and similar tags removed, is the same favourite.</summary>
    public static string For(string? title, string? artist) => TrackNames.TitleKey(title) + "|" + TrackNames.ArtistKey(artist);
}

/// <summary>Where and how free copies are downloaded. Formats are what the free source offers; nothing is converted.</summary>
internal sealed class FavouriteSettings
{
    public static readonly string[] Formats = { "any", "ogg", "opus", "mp3", "flac", "wav", "webm", "mp4" };

    public bool AutoDownload { get; set; } = true;

    /// <summary>"any" or one of <see cref="Formats"/>.</summary>
    public string Format { get; set; } = "any";

    /// <summary>When no free copy exists in the chosen format, take another format instead of nothing.</summary>
    public bool FallbackToAnyFormat { get; set; } = true;

    /// <summary>Empty = the Music folder's "Drift Favourites".</summary>
    public string Folder { get; set; } = "";

    public void Normalize()
    {
        Format = (Format ?? "any").Trim().ToLowerInvariant();
        if (Array.IndexOf(Formats, Format) < 0) Format = "any";
        Folder = (Folder ?? "").Trim();
    }

    public string ResolvedFolder() =>
        Folder.Length > 0 ? Folder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Drift Favourites");
}

internal sealed class FavouriteFile
{
    public int Version { get; set; } = 1;
    public FavouriteSettings Settings { get; set; } = new();
    public List<FavouriteEntry> Items { get; set; } = new();
}

/// <summary>favourites.json next to the Island's settings. Written through a temp file so a crash never leaves half a file; a damaged file is kept as .bad.</summary>
internal sealed class FavouriteStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _lock = new();
    private readonly string _path;
    private FavouriteFile _file;

    public FavouriteStore(string? path = null)
    {
        _path = path ?? Path.Combine(IslandStore.DataFolder, "favourites.json");
        _file = Load();
    }

    public event Action? Changed;

    internal string FilePath => _path;

    public FavouriteSettings Settings
    {
        get { lock (_lock) return _file.Settings; }
    }

    public IReadOnlyList<FavouriteEntry> Items
    {
        get { lock (_lock) return _file.Items.OrderByDescending(i => i.SavedUtc).ToList(); }
    }

    public FavouriteEntry? Find(string key)
    {
        lock (_lock) return _file.Items.FirstOrDefault(i => i.Key == key);
    }

    public FavouriteEntry? FindById(string id)
    {
        lock (_lock) return _file.Items.FirstOrDefault(i => i.Id == id);
    }

    /// <summary>Adds the song unless it is already saved. Returns the entry and whether it is new.</summary>
    public (FavouriteEntry Entry, bool Added) Add(FavouriteEntry entry)
    {
        lock (_lock)
        {
            Recover();
            FavouriteEntry? existing = _file.Items.FirstOrDefault(i => i.Key == entry.Key);
            if (existing is not null) return (existing, false);
            _file.Items.Add(entry);
            Save();
        }

        Changed?.Invoke();
        return (entry, true);
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            Recover();
            int n = _file.Items.RemoveAll(i => i.Id == id);
            if (n == 0) return false;
            Save();
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>Applies a change to one entry and saves it.</summary>
    public void Update(string id, Action<FavouriteEntry> change)
    {
        lock (_lock)
        {
            Recover();
            FavouriteEntry? e = _file.Items.FirstOrDefault(i => i.Id == id);
            if (e is null) return;
            change(e);
            Save();
        }

        Changed?.Invoke();
    }

    public void SaveSettings()
    {
        lock (_lock)
        {
            Recover();
            _file.Settings.Normalize();
            Save();
        }

        Changed?.Invoke();
    }

    private FavouriteFile Load()
    {
        StoredFileRead read = StoredFile.Read(_path);
        if (read.State == StoredFileState.Missing) return new FavouriteFile();
        if (read.State == StoredFileState.Unreadable)
        {
            // Busy or locked, not damaged: the file is left alone, and this empty list is never saved over it (see Recover).
            AppLog.Error("Could not read favourites.json (it is in use or cannot be opened); keeping the file as it is and trying again on the next change", read.Error);
            return StoredFile.MarkUnreadable(new FavouriteFile(), _path);
        }

        try
        {
            FavouriteFile? f = JsonSerializer.Deserialize<FavouriteFile>(read.Text, JsonOptions);
            if (f is null) throw new JsonException("The file is empty.");
            f.Settings ??= new FavouriteSettings();
            f.Settings.Normalize();
            f.Items ??= new List<FavouriteEntry>();
            // A download that was running when the app closed is not running any more.
            foreach (FavouriteEntry e in f.Items)
            {
                if (e.Status is FavouriteStatus.Searching or FavouriteStatus.Downloading)
                {
                    e.Status = FavouriteStatus.Saved;
                    e.Note = "Interrupted when the app closed.";
                }
            }

            return f;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            AppLog.Error("Could not read favourites.json; the damaged file is kept as .bad", ex);
            StoredFile.KeepDamagedCopy(_path, move: true);
            return new FavouriteFile();
        }
    }

    /// <summary>
    /// When the file could not be read at start (it was busy), reads it again before a change, so the change is made to the user's real list
    /// instead of to an empty stand-in. Called with the lock held.
    /// </summary>
    private void Recover()
    {
        if (!StoredFile.IsFromFailedRead(_file)) return;
        FavouriteFile again = Load();
        if (StoredFile.IsFromFailedRead(again)) return; // still busy: Save refuses to write the stand-in
        // Songs saved while the file was busy are kept on top of the real list.
        foreach (FavouriteEntry e in _file.Items)
        {
            if (!again.Items.Any(i => i.Key == e.Key)) again.Items.Add(e);
        }

        _file = again;
    }

    private void Save()
    {
        if (!StoredFile.MaySave(_file, _path, "favourites.json")) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_file, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not save favourites.json", ex);
        }
    }
}
