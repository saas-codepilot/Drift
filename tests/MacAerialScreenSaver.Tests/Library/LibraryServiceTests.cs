using System.IO;
using System.Net;
using System.Net.Http;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public sealed class LibraryServiceTests : IDisposable
{
    private readonly string _root = Helpers.TempFolder();

    public void Dispose() => Helpers.Cleanup(_root);

    private static Catalog TwoItemCatalog() => Catalog.Parse("""
        {"sources":[{"id":"s","name":"Test source","kind":"fake"}],
         "items":[{"id":"a","title":"Alpha","category":"Space","sourceId":"s","sourceKey":"k1"},
                  {"id":"b","title":"Beta","category":"Cities","sourceId":"s","sourceKey":"k2"}]}
        """);

    private LibraryService Make(byte[] data, Func<CatalogItem, ResolvedVideo>? resolve = null, FakeHandler? handler = null, IEnumerable<string>? selected = null, Catalog? catalog = null)
    {
        catalog ??= TwoItemCatalog();
        var store = new LibraryStore(_root);
        var source = new FakeSource(resolve ?? (_ => Helpers.Video(data)));
        var registry = new SourceRegistry(catalog, new IVideoSource[] { source });
        var downloads = new DownloadManager(new HttpClient(handler ?? FakeHandler.ForFile(data)), store, _ => long.MaxValue);
        return new LibraryService(catalog, store, registry, downloads, selected ?? Array.Empty<string>());
    }

    [Fact]
    public void InitialState_NothingDownloaded_ShowsSourceAndCategories()
    {
        LibraryService s = Make(Helpers.Bytes(10));
        Assert.Equal(2, s.Items.Count);
        Assert.Equal(ItemState.NotDownloaded, s.Items[0].State);
        Assert.True(s.Items[0].CanDownload);
        Assert.False(s.Items[0].CanDelete);
        Assert.Equal("Test source", s.Items[0].SourceText);
        Assert.Equal(new[] { "Cities", "Space" }, s.Categories);
    }

    [Fact]
    public async Task Download_ThenCardIsReadyAndSelected_AndSurvivesRestart()
    {
        byte[] data = Helpers.Bytes(50_000);
        LibraryService s = Make(data);
        LibraryItemViewModel a = s.Items[0];

        await s.DownloadAsync(a);

        Assert.Equal(ItemState.Ready, a.State);
        Assert.True(a.IsSelected);
        Assert.True(a.CanDelete);
        Assert.False(a.CanDownload);
        Assert.Equal("1080p (1920x1080)", a.ResolutionText);
        Assert.Equal("CC BY 4.0 - Jane", a.LicenseText);
        Assert.Equal(new[] { "a" }, s.SelectedReadyIds());

        LibraryService again = Make(data, selected: new[] { "a", "b" });
        Assert.Equal(ItemState.Ready, again.Items[0].State);
        Assert.True(again.Items[0].IsSelected);
        Assert.False(again.Items[1].IsSelected); // "b" was selected but is not downloaded
    }

    [Fact]
    public async Task Download_Failure_ShowsMessageAndAllowsRetry()
    {
        byte[] data = Helpers.Bytes(1000);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        LibraryService s = Make(data, handler: handler);

        await s.DownloadAsync(s.Items[0]);

        Assert.Equal(ItemState.Failed, s.Items[0].State);
        Assert.True(s.Items[0].ShowError);
        Assert.Contains("500", s.Items[0].ErrorText);
        Assert.True(s.Items[0].CanDownload);
    }

    [Fact]
    public async Task Download_ForbiddenLicence_IsShownAsError()
    {
        byte[] data = Helpers.Bytes(1000);
        LibraryService s = Make(data, resolve: _ => Helpers.Video(data, "CC BY-NC 4.0"));

        await s.DownloadAsync(s.Items[0]);

        Assert.Equal(ItemState.Failed, s.Items[0].State);
        Assert.Contains("licence", s.Items[0].ErrorText);
    }

    [Fact]
    public async Task Cancel_KeepsPartialDataAndOffersResume()
    {
        byte[] data = Helpers.Bytes(2_000_000);
        LibraryService? service = null;
        LibraryItemViewModel? card = null;
        bool cancelOnce = true;

        // The server stream cancels the download while the second chunk is being read.
        var handler = new FakeHandler(req =>
        {
            long from = req.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0;
            var body = new HookStream(data[(int)from..], () =>
            {
                if (cancelOnce)
                {
                    cancelOnce = false;
                    service!.Cancel(card!);
                }
            });
            return new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(body) };
        });
        service = Make(data, handler: handler);
        card = service.Items[0];

        await service.DownloadAsync(card);

        Assert.Equal(ItemState.NotDownloaded, card.State);
        Assert.True(card.PartialBytes > 0);
        Assert.Equal("Resume", card.DownloadButtonText);
        Assert.Contains("Paused", card.StatusText);

        await service.DownloadAsync(card);
        Assert.Equal(ItemState.Ready, card.State);
        Assert.Equal(data, File.ReadAllBytes(Directory.GetFiles(Path.Combine(_root, "videos")).Single()));
    }

    [Fact]
    public async Task Delete_RemovesTheFileAndResetsTheCard()
    {
        byte[] data = Helpers.Bytes(5000);
        LibraryService s = Make(data);
        await s.DownloadAsync(s.Items[0]);
        string path = Directory.GetFiles(Path.Combine(_root, "videos")).Single();

        s.Delete(s.Items[0]);

        Assert.False(File.Exists(path));
        Assert.Equal(ItemState.NotDownloaded, s.Items[0].State);
        Assert.False(s.Items[0].IsSelected);
        Assert.Empty(s.SelectedReadyIds());
    }

    [Fact]
    public async Task RefreshInfo_FillsSizeAndResolution_AndMarksMissingItemsUnavailable()
    {
        byte[] data = Helpers.Bytes(2048);
        var leaving = new LeavingOutSource(i => i.Id == "a" ? Helpers.Video(data) : null);
        Catalog c = TwoItemCatalog();
        var store = new LibraryStore(_root);
        var s = new LibraryService(c, store, new SourceRegistry(c, new IVideoSource[] { leaving }),
            new DownloadManager(new HttpClient(FakeHandler.ForFile(data)), store, _ => long.MaxValue), Array.Empty<string>());

        bool reached = await s.RefreshInfoAsync(CancellationToken.None);

        Assert.True(reached);
        Assert.Equal("2.0 KB", s.Items[0].SizeText);
        Assert.Contains("1080p", s.Items[0].DetailsText);
        Assert.True(s.Items[1].Unavailable);
        Assert.False(s.Items[1].CanDownload);
        Assert.Contains("No longer available", s.Items[1].StatusText);
        Assert.True(new LibraryStore(_root).GetMetadata("a")!.SizeBytes > 0); // saved for offline use
    }

    [Fact]
    public async Task RefreshInfo_Offline_KeepsSavedInfoAndReportsFalse()
    {
        byte[] data = Helpers.Bytes(2048);
        var store = new LibraryStore(_root);
        store.SaveMetadata(new Dictionary<string, ResolvedVideo> { ["a"] = Helpers.Video(data) });
        Catalog c = TwoItemCatalog();
        var offline = new LeavingOutSource(_ => throw new LibraryException(LibraryErrorKind.Network, "offline"));
        var s = new LibraryService(c, store, new SourceRegistry(c, new IVideoSource[] { offline }),
            new DownloadManager(new HttpClient(FakeHandler.ForFile(data)), store, _ => long.MaxValue), Array.Empty<string>());

        bool reached = await s.RefreshInfoAsync(CancellationToken.None);

        Assert.False(reached);
        Assert.Equal("2.0 KB", s.Items[0].SizeText);   // from the saved copy
        Assert.False(s.Items[0].Unavailable);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(59.6, "1:00")]
    [InlineData(196, "3:16")]
    [InlineData(3593, "59:53")]
    [InlineData(3725, "1:02:05")]
    public void FormatDuration_IsReadable(double seconds, string expected)
    {
        Assert.Equal(expected, LibraryItemViewModel.FormatDuration(seconds));
    }

    [Fact]
    public void ApplyProgress_FormatsBytesAndSpeed()
    {
        var vm = new LibraryItemViewModel(Helpers.Item(), null);
        vm.ApplyProgress(new DownloadProgress(DownloadPhase.Downloading, 5L * 1024 * 1024, 10L * 1024 * 1024, 2L * 1024 * 1024));
        Assert.Equal(ItemState.Downloading, vm.State);
        Assert.Equal(0.5, vm.Fraction, 3);
        Assert.Equal("5.0 MB of 10.0 MB - 2.0 MB/s", vm.ProgressText);
        Assert.True(vm.CanCancel);
        Assert.False(vm.CanDownload);
        vm.ApplyProgress(new DownloadProgress(DownloadPhase.Downloading, 100, 0, 0));
        Assert.True(vm.IsIndeterminate);
    }

    [Fact]
    public void PropertyChanged_IsRaisedForTheStatusLine()
    {
        var vm = new LibraryItemViewModel(Helpers.Item(), null);
        var names = new List<string?>();
        vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);
        vm.State = ItemState.Ready;
        Assert.Contains("StatusText", names);
        Assert.Contains("CanDelete", names);
    }
}

/// <summary>A source whose answer map leaves out items for which the function returns null (or throws).</summary>
internal sealed class LeavingOutSource : IVideoSource
{
    private readonly Func<CatalogItem, ResolvedVideo?> _f;
    public LeavingOutSource(Func<CatalogItem, ResolvedVideo?> f) => _f = f;
    public string Kind => "fake";
    public Task<ResolvedVideo> ResolveAsync(CatalogItem item, CancellationToken ct) =>
        Task.FromResult(_f(item) ?? throw new LibraryException(LibraryErrorKind.NotFound, "gone"));
    public Task<IReadOnlyDictionary<string, ResolvedVideo>> ResolveManyAsync(IReadOnlyList<CatalogItem> items, CancellationToken ct)
    {
        var d = new Dictionary<string, ResolvedVideo>();
        foreach (CatalogItem i in items)
        {
            ResolvedVideo? v = _f(i);
            if (v is not null)
            {
                d[i.Id] = v;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, ResolvedVideo>>(d);
    }
}

/// <summary>A stream that runs a hook when its second read happens, so a test can act in the middle of a download.</summary>
internal sealed class HookStream : MemoryStream
{
    private readonly Action _hook;
    private int _reads;

    public HookStream(byte[] data, Action hook) : base(data) => _hook = hook;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (++_reads == 2)
        {
            _hook();
        }

        return base.ReadAsync(buffer, cancellationToken);
    }
}
