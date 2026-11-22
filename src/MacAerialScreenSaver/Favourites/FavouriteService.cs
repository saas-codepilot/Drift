using System.IO;
using System.Net.Http;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Favourites;

/// <summary>
/// The heart button's brain: saves the song, then (when asked) looks for a free copy and downloads it in the chosen format, one at a time in the background.
/// It never touches YouTube, Spotify or any other streaming service, and it only downloads files whose licence <see cref="LicensePolicy"/> allows.
/// </summary>
internal sealed class FavouriteService
{
    private static readonly Lazy<FavouriteService> SharedLazy = new(() =>
    {
        HttpClient http = NetClient.Create(TimeSpan.FromMinutes(10));
        return new FavouriteService(new FavouriteStore(), new IFreeCopySource[] { new CommonsFreeCopySource(http), new InternetArchiveFreeCopySource(http) }, new FavouriteDownloader(http), new MusicBrainzTagSource(http));
    });

    public static FavouriteService Shared => SharedLazy.Value;

    private readonly IReadOnlyList<IFreeCopySource> _sources;
    private readonly FavouriteDownloader _downloader;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly object _lock = new();
    private readonly List<Task> _running = new();

    private readonly ITagSource? _tags;

    public FavouriteService(FavouriteStore store, IReadOnlyList<IFreeCopySource> sources, FavouriteDownloader downloader, ITagSource? tags = null)
    {
        _tags = tags;
        Store = store;
        _sources = sources;
        _downloader = downloader;
    }

    public FavouriteStore Store { get; }

    public bool IsFavourite(MediaSessionInfo? s) => s is not null && s.Title.Length > 0 && Store.Find(FavouriteKey.For(s.Title, s.Artist)) is not null;

    /// <summary>The heart: saves the song, or removes it again when it was already a favourite. Returns true when it is now a favourite. Downloaded files stay on disk.</summary>
    public bool Toggle(MediaSessionInfo s, string lyrics = "")
    {
        if (s.Title.Length == 0) return false;
        FavouriteEntry? existing = Store.Find(FavouriteKey.For(s.Title, s.Artist));
        if (existing is not null)
        {
            Store.Remove(existing.Id);
            return false;
        }

        (FavouriteEntry entry, bool added) = Store.Add(FavouriteEntry.From(s));
        if (added)
        {
            // Sorted at once from the words we already have, then refined in the background with online tags. Both are guesses the user can change.
            (string mood, string genre) = SongClassifier.FromText(entry.Title, entry.Album, lyrics);
            Store.Update(entry.Id, x => { x.Mood = mood; x.Genre = genre; x.SortedBy = "auto"; });
            if (_tags is not null) StartTask(() => RefineAsync(entry.Id, lyrics));
            if (Store.Settings.AutoDownload) StartDownload(entry.Id);
        }

        return true;
    }

    /// <summary>The user picks the mood: it is kept for good (the automatic sorting never touches it again).</summary>
    public void SetMood(string id, string mood) => Store.Update(id, x => { x.Mood = FavouriteMoods.Normalize(mood); x.SortedBy = "you"; });

    /// <summary>The user picks (or clears) the genre.</summary>
    public void SetGenre(string id, string genre) => Store.Update(id, x => { x.Genre = (genre ?? "").Trim(); x.SortedBy = "you"; });

    /// <summary>"Sort again": runs the automatic sorting again for songs the user did not sort by hand.</summary>
    public void Resort(string id)
    {
        FavouriteEntry? e = Store.FindById(id);
        if (e is null || e.SortedBy == "you") return;
        (string mood, string genre) = SongClassifier.FromText(e.Title, e.Album);
        Store.Update(id, x => { x.Mood = mood; x.Genre = genre; x.SortedBy = "auto"; });
        if (_tags is not null) StartTask(() => RefineAsync(id, ""));
    }

    private async Task RefineAsync(string id, string lyrics)
    {
        FavouriteEntry? e = Store.FindById(id);
        if (e is null || _tags is null) return;
        IReadOnlyList<string> tags;
        try
        {
            tags = await _tags.TagsAsync(e.Title, e.Artist, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            AppLog.Error("Could not read online tags for " + e.DisplayName, ex);
            return;
        }

        if (tags.Count == 0) return;
        (string mood, string genre) = SongClassifier.FromText(e.Title, e.Album, lyrics, string.Join(" ", tags));
        Store.Update(id, x =>
        {
            if (x.SortedBy == "you") return;
            if (mood != FavouriteMoods.Other) x.Mood = mood;
            if (genre.Length > 0) x.Genre = genre;
            x.SortedBy = "auto";
        });
    }

    /// <summary>One line about a song's favourite status for the heart's tooltip (empty when it is not a favourite).</summary>
    public string StatusFor(MediaSessionInfo? s)
    {
        FavouriteEntry? e = s is null || s.Title.Length == 0 ? null : Store.Find(FavouriteKey.For(s.Title, s.Artist));
        return e is null ? "" : FavouritesView.StatusText(e);
    }

    /// <summary>"I already have this song": copies a file the user owns into the favourites folder and links it to the favourite.</summary>
    public bool AttachFile(string id, string sourceFile)
    {
        FavouriteEntry? e = Store.FindById(id);
        if (e is null || !File.Exists(sourceFile)) return false;
        string folder = Store.Settings.ResolvedFolder();
        Directory.CreateDirectory(folder);
        string ext = Path.GetExtension(sourceFile);
        string target = Path.Combine(folder, FavouriteDownloader.SafeName(e.DisplayName) + ext);
        for (int n = 2; File.Exists(target); n++) target = Path.Combine(folder, $"{FavouriteDownloader.SafeName(e.DisplayName)} ({n}){ext}");
        File.Copy(sourceFile, target);
        Store.Update(id, x =>
        {
            x.Status = FavouriteStatus.Downloaded;
            x.FilePath = target;
            x.Format = ext.TrimStart('.').ToLowerInvariant();
            x.Note = "Your own file.";
            x.LicenseName = "";
            x.SourceUrl = "";
        });
        return true;
    }

    /// <summary>"Find a copy" / "Try again" from the Favourites list.</summary>
    public void Retry(string id) => StartDownload(id);

    private void StartDownload(string id) => StartTask(() => ProcessAsync(id));

    private void StartTask(Func<Task> work)
    {
        Task t = Task.Run(work);
        lock (_lock)
        {
            _running.RemoveAll(x => x.IsCompleted);
            _running.Add(t);
        }
    }

    /// <summary>Completes when every started download has finished (for tests and for closing the app cleanly).</summary>
    public Task WhenIdleAsync()
    {
        lock (_lock) return Task.WhenAll(_running.ToArray());
    }

    private static string HostOf(IFreeCopySource source) =>
        source.Name.Contains("Wikimedia", StringComparison.OrdinalIgnoreCase) ? "commons.wikimedia.org" : source.Name.Contains("Archive", StringComparison.OrdinalIgnoreCase) ? "archive.org" : source.Name;

    private async Task ProcessAsync(string id)
    {
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            FavouriteEntry? e = Store.FindById(id);
            if (e is null) return;
            Store.Update(id, x => { x.Status = FavouriteStatus.Searching; x.Note = "Looking for a free copy..."; x.Attempts++; });
            var asked = new TrackQuery(e.Title, e.Artist, e.Album, e.DurationSeconds);
            var copies = new List<FreeCopy>();
            string trouble = "";
            foreach (IFreeCopySource source in _sources)
            {
                try
                {
                    copies.AddRange(await source.SearchAsync(asked, CancellationToken.None).ConfigureAwait(false));
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
                {
                    trouble = $"{source.Name}: " + NetworkErrorText.Describe(ex, HostOf(source));
                    AppLog.Error("Favourite search failed", ex);
                }
            }

            if (copies.Count == 0 && trouble.Length > 0)
            {
                Store.Update(id, x => { if (x.Status == FavouriteStatus.Downloaded) return; x.Status = FavouriteStatus.Error; x.Note = trouble + " Press Try again."; });
                return;
            }

            (FreeCopy? pick, string note) = FormatPicker.Choose(copies, Store.Settings);
            if (pick is null)
            {
                Store.Update(id, x => { if (x.Status == FavouriteStatus.Downloaded) return; x.Status = FavouriteStatus.NoFreeCopy; x.Note = note + " The song stays in your favourites."; });
                return;
            }

            Store.Update(id, x => { x.Status = FavouriteStatus.Downloading; x.Note = $"Downloading {pick.Format} from {pick.SourceName}..."; });
            try
            {
                string path = await _downloader.DownloadAsync(e, pick, Store.Settings.ResolvedFolder(), CancellationToken.None).ConfigureAwait(false);
                Store.Update(id, x =>
                {
                    x.Status = FavouriteStatus.Downloaded;
                    x.FilePath = path;
                    x.Format = pick.Format;
                    x.SourceUrl = pick.Info.PageUrl;
                    x.LicenseName = pick.Info.LicenseName;
                    x.LicenseUrl = pick.Info.LicenseUrl;
                    x.Author = pick.Info.Author;
                    x.Note = note;
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or TaskCanceledException)
            {
                AppLog.Error("Favourite download failed", ex);
                Store.Update(id, x => { if (x.Status == FavouriteStatus.Downloaded) return; x.Status = FavouriteStatus.Error; x.Note = "The download failed: " + ex.Message + " Press Try again."; });
            }
        }
        finally
        {
            _one.Release();
        }
    }
}
