using System.IO;
using System.Text.Json;

namespace Drift.Library;

/// <summary>A downloaded video as remembered on disk. Everything needed to list and play it offline.</summary>
internal sealed class StoredVideo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string FileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double DurationSeconds { get; set; }
    public string LicenseName { get; set; } = "";
    public string LicenseUrl { get; set; } = "";
    public string Author { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public string Sha1 { get; set; } = "";
    public DateTime DownloadedUtc { get; set; }
}

/// <summary>
/// The offline cache: %AppData%\Drift\library\videos\ holds the files, index.json says what they are,
/// and metadata.json remembers what the sources last reported so the library list works without internet.
/// Files being downloaded end in ".part" and are never listed as ready.
/// </summary>
internal sealed class LibraryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly object _lock = new();
    private readonly Dictionary<string, StoredVideo> _videos = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ResolvedVideo> _metadata = new(StringComparer.OrdinalIgnoreCase);

    // True while index.json / metadata.json exist but could not be read (busy, locked). Then they are never overwritten with the
    // incomplete list in memory: they are read again and merged before the next change (see RecoverIndex and RecoverMetadata).
    private bool _indexUnreadable, _metadataUnreadable;

    public string RootFolder { get; }

    public string VideosFolder => Path.Combine(RootFolder, "videos");

    private string IndexPath => Path.Combine(RootFolder, "index.json");

    private string MetadataPath => Path.Combine(RootFolder, "metadata.json");

    public LibraryStore(string rootFolder)
    {
        RootFolder = rootFolder;
        Load();
    }

    public static string DefaultFolder => Path.Combine(SettingsStore.FolderPath, "library");

    /// <summary>Ids can come from a user catalog, so only plain characters are allowed in file names.</summary>
    public static string SafeFileStem(string id)
    {
        var chars = id.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        string stem = new string(chars).Trim('_');
        return stem.Length == 0 ? "video" : stem;
    }

    public static string ExtensionFor(string downloadUrl, string mime)
    {
        string ext = "";
        if (Uri.TryCreate(downloadUrl, UriKind.Absolute, out Uri? uri))
        {
            ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        }

        if (ext is ".webm" or ".mp4" or ".m4v" or ".mov" or ".ogv" or ".ogg" or ".mkv")
        {
            return ext;
        }

        return mime.ToLowerInvariant() switch
        {
            "video/webm" => ".webm",
            "video/mp4" => ".mp4",
            "video/ogg" or "application/ogg" => ".ogv",
            "video/quicktime" => ".mov",
            _ => ".mp4",
        };
    }

    public string FinalPathFor(string id, string extension) => Path.Combine(VideosFolder, SafeFileStem(id) + extension);

    public string PartPathFor(string id, string extension) => FinalPathFor(id, extension) + ".part";

    /// <summary>The ready video, or null when it was never downloaded or its file is missing or has the wrong size.</summary>
    public StoredVideo? Get(string id)
    {
        lock (_lock)
        {
            if (!_videos.TryGetValue(id, out StoredVideo? v))
            {
                return null;
            }

            string path = Path.Combine(VideosFolder, v.FileName);
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length > 0 && (v.SizeBytes <= 0 || info.Length == v.SizeBytes) ? v : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }
    }

    public string? PathOf(string id)
    {
        StoredVideo? v = Get(id);
        return v is null ? null : Path.Combine(VideosFolder, v.FileName);
    }

    public IReadOnlyList<StoredVideo> All()
    {
        lock (_lock)
        {
            return _videos.Values.ToList();
        }
    }

    /// <summary>Bytes already downloaded for an unfinished item (0 when none).</summary>
    public long PartialBytes(string id, string extension)
    {
        try
        {
            var f = new FileInfo(PartPathFor(id, extension));
            return f.Exists ? f.Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    public long FreeSpaceBytes()
    {
        try
        {
            Directory.CreateDirectory(VideosFolder);
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(VideosFolder))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return -1;
        }
    }

    private IEnumerable<string> PartFiles()
    {
        try
        {
            return Directory.Exists(VideosFolder) ? Directory.GetFiles(VideosFolder, "*.part") : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    public (int Count, long Bytes) IncompleteSummary()
    {
        long bytes = 0;
        int count = 0;
        foreach (string f in PartFiles())
        {
            try
            {
                bytes += new FileInfo(f).Length;
                count++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip a file that vanished or cannot be read.
            }
        }

        return (count, bytes);
    }

    /// <summary>Deletes ".part" files only. Finished videos are never touched.</summary>
    public int ClearIncomplete()
    {
        int removed = 0;
        foreach (string f in PartFiles())
        {
            try
            {
                File.Delete(f);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Could not delete a partial download", ex);
            }
        }

        return removed;
    }

    public long TotalBytesOnDisk()
    {
        lock (_lock)
        {
            return _videos.Keys.Select(Get).Where(v => v is not null).Sum(v => v!.SizeBytes);
        }
    }

    public void Add(StoredVideo video)
    {
        lock (_lock)
        {
            RecoverIndex();
            _videos[video.Id] = video;
            SaveIndex();
        }
    }

    /// <summary>Deletes the file, any unfinished download of it, and its index entry.</summary>
    public void Remove(string id)
    {
        lock (_lock)
        {
            RecoverIndex();
            if (_videos.TryGetValue(id, out StoredVideo? v))
            {
                TryDelete(Path.Combine(VideosFolder, v.FileName));
                _videos.Remove(id);
                SaveIndex();
            }

            if (Directory.Exists(VideosFolder))
            {
                string stem = SafeFileStem(id);
                foreach (string part in Directory.EnumerateFiles(VideosFolder, stem + ".*.part"))
                {
                    TryDelete(part);
                }
            }
        }
    }

    public ResolvedVideo? GetMetadata(string id)
    {
        lock (_lock)
        {
            return _metadata.TryGetValue(id, out ResolvedVideo? m) ? m : null;
        }
    }

    public void SaveMetadata(IReadOnlyDictionary<string, ResolvedVideo> fresh)
    {
        lock (_lock)
        {
            RecoverMetadata();
            foreach (var pair in fresh)
            {
                _metadata[pair.Key] = pair.Value;
            }

            if (_metadataUnreadable)
            {
                AppLog.Error("Not saving metadata.json: it could not be read, so saving now would drop what it holds. It is tried again next time.");
                return;
            }

            WriteAtomic(MetadataPath, JsonSerializer.Serialize(_metadata, JsonOptions));
        }
    }

    private void Load()
    {
        lock (_lock)
        {
            var list = ReadJson<List<StoredVideo>>(IndexPath, out _indexUnreadable);
            MergeIndex(list, replace: true);

            var meta = ReadJson<Dictionary<string, ResolvedVideo>>(MetadataPath, out _metadataUnreadable);
            if (meta is not null)
            {
                _metadata = new Dictionary<string, ResolvedVideo>(meta, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    private void MergeIndex(List<StoredVideo>? list, bool replace)
    {
        if (list is null) return;
        foreach (StoredVideo v in list.Where(v => v is not null && !string.IsNullOrWhiteSpace(v.Id) && !string.IsNullOrWhiteSpace(v.FileName)))
        {
            // Never trust a file name from disk to leave the videos folder.
            v.FileName = Path.GetFileName(v.FileName);
            if (replace) _videos[v.Id] = v;
            else _videos.TryAdd(v.Id, v); // what changed in memory since then wins
        }
    }

    /// <summary>index.json could not be read at start: read it again before a change, so the change is made to the full list. Lock held.</summary>
    private void RecoverIndex()
    {
        if (!_indexUnreadable) return;
        var list = ReadJson<List<StoredVideo>>(IndexPath, out bool still);
        if (still) return;
        MergeIndex(list, replace: false);
        _indexUnreadable = false;
        AppLog.Info("index.json could be read again; the downloaded videos it lists are back.");
    }

    /// <summary>metadata.json could not be read at start: read it again and keep what it holds. Lock held.</summary>
    private void RecoverMetadata()
    {
        if (!_metadataUnreadable) return;
        var meta = ReadJson<Dictionary<string, ResolvedVideo>>(MetadataPath, out bool still);
        if (still) return;
        if (meta is not null)
        {
            foreach (var pair in meta) _metadata.TryAdd(pair.Key, pair.Value);
        }

        _metadataUnreadable = false;
    }

    private void SaveIndex()
    {
        if (_indexUnreadable)
        {
            // Writing now would replace the user's list of downloaded videos with only what is in memory.
            AppLog.Error("Not saving index.json: it could not be read, so saving now would drop the videos it lists. It is tried again on the next change.");
            return;
        }

        WriteAtomic(IndexPath, JsonSerializer.Serialize(_videos.Values.ToList(), JsonOptions));
    }

    /// <summary>Reads a JSON file. A busy or locked file sets <paramref name="unreadable"/> and is left alone; a damaged one is copied to .bad.</summary>
    private static T? ReadJson<T>(string path, out bool unreadable) where T : class
    {
        StoredFileRead read = StoredFile.Read(path);
        unreadable = read.State == StoredFileState.Unreadable;
        if (unreadable)
        {
            AppLog.Error($"Could not read {path} (it is in use or cannot be opened); it is kept as it is and read again before the next change", read.Error);
            return null;
        }

        if (read.State == StoredFileState.Missing) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(read.Text, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            AppLog.Error($"Could not read {path}; starting with an empty list", ex);
            StoredFile.KeepDamagedCopy(path, move: false);
            return null;
        }
    }

    private void WriteAtomic(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(RootFolder);
            string temp = path + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error($"Could not save {path}", ex);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error($"Could not delete {path}", ex);
        }
    }
}
