using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.IO;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// Ties the catalog, the offline store, the sources and the downloader together for the settings window.
/// Downloads run one at a time (a second request waits its turn). Everything here is UI-free.
/// </summary>
internal sealed class LibraryService
{
    private readonly Catalog _catalog;
    private readonly LibraryStore _store;
    private readonly SourceRegistry _sources;
    private readonly DownloadManager _downloads;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly Dictionary<string, CancellationTokenSource> _running = new(StringComparer.OrdinalIgnoreCase);

    public LibraryService(Catalog catalog, LibraryStore store, SourceRegistry sources, DownloadManager downloads, IEnumerable<string> selectedIds, CatalogQuality? quality = null, IEnumerable<string>? favoriteIds = null)
    {
        _catalog = catalog;
        _store = store;
        _sources = sources;
        _downloads = downloads;

        var selected = new HashSet<string>(selectedIds, StringComparer.OrdinalIgnoreCase);
        var favorites = new HashSet<string>(favoriteIds ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        Items = catalog.Items.Select(i =>
        {
            var vm = new LibraryItemViewModel(i, catalog.FindSource(i.SourceId));
            vm.Info = store.GetMetadata(i.Id);
            vm.Quality = quality?.Find(i.Id);
            vm.IsFavorite = favorites.Contains(i.Id);
            ApplyStoreState(vm);
            vm.IsSelected = selected.Contains(i.Id) && vm.State == ItemState.Ready;
            return vm;
        }).ToList();
    }

    /// <summary>The real thing: built-in plus user catalog, the offline folder under %AppData%, Commons and direct-URL sources.</summary>
    public static LibraryService CreateDefault(IEnumerable<string> selectedIds, IEnumerable<string>? favoriteIds = null)
    {
        Catalog catalog = CatalogLoader.Load();
        var store = new LibraryStore(LibraryStore.DefaultFolder);

        // Timeout covers waiting for the server's answer, not the length of a download (which has its own stall check).
        HttpClient http = NetClient.Create();

        var sources = new SourceRegistry(catalog, new IVideoSource[] { new CommonsSource(http, ResolvedSnapshot.LoadEmbedded()), new DirectUrlSource(http) });
        return new LibraryService(catalog, store, sources, new DownloadManager(http, store), selectedIds, CatalogQuality.LoadEmbedded(), favoriteIds);
    }

    public IReadOnlyList<LibraryItemViewModel> Items { get; }

    public IReadOnlyList<string> Categories => _catalog.Categories;

    public string StorageText => $"{VideoSupport.FormatFileSize(_store.TotalBytesOnDisk())} used by downloaded videos";

    public string FolderPath => _store.VideosFolder;

    /// <summary>Free space on the drive that holds the downloads, or -1 when it cannot be read.</summary>
    public long FreeSpaceBytes() => _store.FreeSpaceBytes();

    public long TotalBytes() => _store.TotalBytesOnDisk();

    /// <summary>Partly downloaded files (kept so a download can resume).</summary>
    public (int Count, long Bytes) Incomplete() => _store.IncompleteSummary();

    public bool AnyBusy => Items.Any(i => i.IsBusy);

    /// <summary>Deletes every downloaded video and every partial file. Nothing is touched while a download is running.</summary>
    public int DeleteAllDownloads()
    {
        if (AnyBusy)
        {
            return 0;
        }

        int count = 0;
        foreach (LibraryItemViewModel vm in Items.Where(i => i.State == ItemState.Ready).ToList())
        {
            Delete(vm);
            count++;
        }

        _store.ClearIncomplete();
        foreach (LibraryItemViewModel vm in Items.Where(i => i.State != ItemState.Ready && i.PartialBytes > 0))
        {
            ApplyStoreState(vm);
        }

        return count;
    }

    /// <summary>Deletes only the partial files. Returns how many were removed.</summary>
    public int ClearIncomplete()
    {
        if (AnyBusy)
        {
            return 0;
        }

        int n = _store.ClearIncomplete();
        foreach (LibraryItemViewModel vm in Items.Where(i => i.State != ItemState.Ready))
        {
            ApplyStoreState(vm);
        }

        return n;
    }

    /// <summary>Ids of the ready videos the user ticked.</summary>
    public IReadOnlyList<string> SelectedReadyIds() => Items.Where(i => i.IsSelected && i.State == ItemState.Ready).Select(i => i.Id).ToList();

    /// <summary>Where the downloaded file is on this PC, or null if it is not downloaded.</summary>
    public string? LocalPathOf(LibraryItemViewModel vm) => _store.PathOf(vm.Id);

    private void ApplyStoreState(LibraryItemViewModel vm)
    {
        StoredVideo? stored = _store.Get(vm.Id);
        vm.Stored = stored;
        vm.State = stored is not null ? ItemState.Ready : ItemState.NotDownloaded;
        vm.PartialBytes = stored is null ? PartialBytesOf(vm.Id) : 0;
        if (stored is not null)
        {
            vm.ErrorText = "";
        }
    }

    private long PartialBytesOf(string id)
    {
        try
        {
            if (!Directory.Exists(_store.VideosFolder))
            {
                return 0;
            }

            return Directory.EnumerateFiles(_store.VideosFolder, LibraryStore.SafeFileStem(id) + ".*.part")
                .Select(f => new FileInfo(f).Length).DefaultIfEmpty(0).Max();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>The reason the last refresh failed, in plain words, or null.</summary>
    public string? LastRefreshError { get; private set; }

    /// <summary>Set when a source answered from saved information instead of live (for example the API host is blocked).</summary>
    public string? LastRefreshNote { get; private set; }

    /// <summary>Asks every source for the current size, resolution and licence of its items. Offline is not an error:
    /// the saved information stays on the cards and false is returned.</summary>
    public async Task<bool> RefreshInfoAsync(CancellationToken ct)
    {
        bool allReached = true;
        LastRefreshError = null;
        LastRefreshNote = null;
        foreach (var group in Items.GroupBy(i => _sources.For(i.Item)).Where(g => g.Key is not null))
        {
            IVideoSource source = group.Key!;
            try
            {
                var found = await source.ResolveManyAsync(group.Select(g => g.Item).ToList(), ct);
                if (source is ISourceStatus { StatusNote: { } note })
                {
                    LastRefreshNote = note;
                }

                _store.SaveMetadata(found);
                foreach (LibraryItemViewModel vm in group)
                {
                    if (found.TryGetValue(vm.Id, out ResolvedVideo? info))
                    {
                        vm.Info = info;
                    }
                    else
                    {
                        vm.Unavailable = vm.State != ItemState.Ready;
                    }
                }
            }
            catch (LibraryException ex)
            {
                allReached = false;
                LastRefreshError = ex.Message;
                AppLog.Error("Could not refresh library information: " + ex.Message, ex);
            }
        }

        return allReached;
    }

    /// <summary>Downloads one video. Never throws for expected problems: the result is shown on the card.</summary>
    public async Task DownloadAsync(LibraryItemViewModel vm, IProgress<DownloadProgress>? extraProgress = null)
    {
        if (vm.IsBusy || vm.State == ItemState.Ready)
        {
            return;
        }

        IVideoSource? source = _sources.For(vm.Item);
        if (source is null)
        {
            vm.State = ItemState.Failed;
            vm.ErrorText = "This item uses a source type this version does not know.";
            return;
        }

        var cts = new CancellationTokenSource();
        lock (_running)
        {
            _running[vm.Id] = cts;
        }

        vm.ErrorText = "";
        vm.Fraction = 0;
        vm.ProgressText = "";
        vm.State = ItemState.Queued;
        // Progress<T> delivers its callbacks later. Once this download has ended, a late callback must not
        // move the card back to "Downloading".
        bool active = true;
        var progress = new Progress<DownloadProgress>(p =>
        {
            if (!active)
            {
                return;
            }

            vm.ApplyProgress(p);
            extraProgress?.Report(p);
        });

        try
        {
            await _oneAtATime.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            active = false;
            Finish(vm);
            ApplyStoreState(vm);
            return;
        }

        try
        {
            StoredVideo? stored = null;
            Exception? error = null;
            try
            {
                stored = await _downloads.DownloadAsync(vm.Item, source, progress, cts.Token);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                active = false;
            }

            switch (error)
            {
                case null:
                    vm.Stored = stored;
                    vm.State = ItemState.Ready;
                    vm.PartialBytes = 0;
                    vm.IsSelected = true; // A video you just downloaded is probably one you want to see.
                    break;

                case OperationCanceledException:
                    ApplyStoreState(vm); // Back to "paused" with the bytes kept.
                    break;

                case LibraryException ex:
                    AppLog.Error($"Download of '{vm.Title}' failed ({ex.Kind}): {ex.Message}", ex);
                    ApplyStoreState(vm);
                    vm.State = ItemState.Failed;
                    vm.ErrorText = ex.Message;
                    if (ex.Kind == LibraryErrorKind.NotFound)
                    {
                        vm.Unavailable = true;
                    }

                    break;

                default:
                    AppLog.Error($"Download of '{vm.Title}' failed unexpectedly", error);
                    ApplyStoreState(vm);
                    vm.State = ItemState.Failed;
                    vm.ErrorText = "Something unexpected went wrong: " + error.Message;
                    break;
            }
        }
        finally
        {
            _oneAtATime.Release();
            Finish(vm);
        }
    }

    private void Finish(LibraryItemViewModel vm)
    {
        lock (_running)
        {
            if (_running.Remove(vm.Id, out CancellationTokenSource? c))
            {
                c.Dispose();
            }
        }
    }

    public void Cancel(LibraryItemViewModel vm)
    {
        lock (_running)
        {
            if (_running.TryGetValue(vm.Id, out CancellationTokenSource? c))
            {
                c.Cancel();
            }
        }
    }

    public void CancelAll()
    {
        lock (_running)
        {
            foreach (CancellationTokenSource c in _running.Values)
            {
                c.Cancel();
            }
        }
    }

    /// <summary>Deletes the downloaded file (or the partial one) and resets the card.</summary>
    public void Delete(LibraryItemViewModel vm)
    {
        if (vm.IsBusy)
        {
            return;
        }

        _store.Remove(vm.Id);
        vm.IsSelected = false;
        vm.ErrorText = "";
        vm.Stored = null;
        ApplyStoreState(vm);
    }
}
