using System.IO;
using System.Text.Json;

namespace MacAerialScreenSaver.Library;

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
/// The offline cache: %AppData%\MacAerialScreenSaver\library\videos\ holds the files, index.json says what they are,
/// and metadata.json remembers what the sources last reported so the library list works without internet.
/// Files being downloaded end in ".part" and are never listed as ready.
/// </summary>
internal sealed class LibraryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly object _lock = new();
    private readonly Dictionary<string, StoredVideo> _videos = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ResolvedVideo> _metadata = new(StringComparer.OrdinalIgnoreCase);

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
            _videos[video.Id] = video;
            SaveIndex();
        }
    }

    /// <summary>Deletes the file, any unfinished download of it, and its index entry.</summary>
    public void Remove(string id)
    {
        lock (_lock)
        {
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
            foreach (var pair in fresh)
            {
                _metadata[pair.Key] = pair.Value;
            }

            WriteAtomic(MetadataPath, JsonSerializer.Serialize(_metadata, JsonOptions));
        }
    }

    private void Load()
    {
        lock (_lock)
        {
            var list = ReadJson<List<StoredVideo>>(IndexPath);
            if (list is not null)
            {
                foreach (StoredVideo v in list.Where(v => !string.IsNullOrWhiteSpace(v.Id) && !string.IsNullOrWhiteSpace(v.FileName)))
                {
                    // Never trust a file name from disk to leave the videos folder.
                    v.FileName = Path.GetFileName(v.FileName);
                    _videos[v.Id] = v;
                }
            }

            var meta = ReadJson<Dictionary<string, ResolvedVideo>>(MetadataPath);
            if (meta is not null)
            {
                _metadata = new Dictionary<string, ResolvedVideo>(meta, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    private void SaveIndex() => WriteAtomic(IndexPath, JsonSerializer.Serialize(_videos.Values.ToList(), JsonOptions));

    private static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Error($"Could not read {path}; starting with an empty list", ex);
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
