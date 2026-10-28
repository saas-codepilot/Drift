using System.IO;
using System.Net;
using System.Net.Http;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public sealed class DownloadManagerTests : IDisposable
{
    private readonly string _root = Helpers.TempFolder();
    private readonly LibraryStore _store;

    public DownloadManagerTests() => _store = new LibraryStore(_root);

    public void Dispose() => Helpers.Cleanup(_root);

    private DownloadManager Manager(FakeHandler handler, Func<string, long>? free = null) =>
        new(new HttpClient(handler), _store, free ?? (_ => long.MaxValue));

    [Fact]
    public async Task Download_Succeeds_StoresFileAndReportsProgress()
    {
        byte[] data = Helpers.Bytes(300_000);
        var reports = new List<DownloadProgress>();
        var progress = new SyncProgress<DownloadProgress>(reports.Add);

        StoredVideo v = await Manager(FakeHandler.ForFile(data)).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), progress, CancellationToken.None);

        Assert.Equal(data.Length, v.SizeBytes);
        Assert.Equal("Jane", v.Author);
        Assert.Equal(1920, v.Width);
        Assert.Equal(data, File.ReadAllBytes(_store.PathOf("clip")!));
        Assert.False(File.Exists(_store.PartPathFor("clip", ".webm")));
        Assert.True(reports.Count >= 2);
        Assert.Equal(DownloadPhase.Preparing, reports[0].Phase);
        Assert.Equal(1.0, reports.Last(r => r.Phase == DownloadPhase.Downloading).Fraction);
    }

    [Fact]
    public async Task Download_IsListedAfterReopeningTheStore_OfflineCache()
    {
        byte[] data = Helpers.Bytes(10_000);
        await Manager(FakeHandler.ForFile(data)).DownloadAsync(Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None);

        var reopened = new LibraryStore(_root);
        Assert.NotNull(reopened.Get("clip"));
        Assert.Equal(data.Length, reopened.TotalBytesOnDisk());
    }

    [Fact]
    public async Task Download_ResumesFromPartFile_UsingRange()
    {
        byte[] data = Helpers.Bytes(100_000);
        Directory.CreateDirectory(_store.VideosFolder);
        File.WriteAllBytes(_store.PartPathFor("clip", ".webm"), data[..40_000]);
        var handler = FakeHandler.ForFile(data);

        await Manager(handler).DownloadAsync(Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None);

        Assert.Equal(40_000, handler.Requests.Single().Headers.Range!.Ranges.First().From);
        Assert.Equal(data, File.ReadAllBytes(_store.PathOf("clip")!));
    }

    [Fact]
    public async Task Download_ServerIgnoresRange_RestartsFromZero()
    {
        byte[] data = Helpers.Bytes(50_000);
        Directory.CreateDirectory(_store.VideosFolder);
        File.WriteAllBytes(_store.PartPathFor("clip", ".webm"), new byte[] { 9, 9, 9 });

        await Manager(FakeHandler.ForFile(data, ignoreRange: true)).DownloadAsync(Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None);

        Assert.Equal(data, File.ReadAllBytes(_store.PathOf("clip")!));
    }

    [Fact]
    public async Task Download_ChecksumMismatch_IsCorruptAndDeletesFile()
    {
        byte[] data = Helpers.Bytes(20_000);
        byte[] wrong = Helpers.Bytes(20_000);
        wrong[0] ^= 0xFF;

        var ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(FakeHandler.ForFile(wrong)).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.Corrupt, ex.Kind);
        Assert.Null(_store.Get("clip"));
        Assert.False(File.Exists(_store.PartPathFor("clip", ".webm")));
    }

    [Fact]
    public async Task Download_WrongLicence_IsRefusedBeforeAnyDownload()
    {
        byte[] data = Helpers.Bytes(1000);
        var handler = FakeHandler.ForFile(data);

        var ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(handler).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data, "CC BY-NC 4.0")), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.LicenseNotAllowed, ex.Kind);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Download_LowDiskSpace_IsRefusedWithPlainMessage()
    {
        byte[] data = Helpers.Bytes(1000);
        var handler = FakeHandler.ForFile(data);
        ResolvedVideo big = Helpers.Video(data) with { SizeBytes = 5L * 1024 * 1024 * 1024 };

        var ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(handler, _ => 1024L * 1024 * 1024).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => big), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.LowDiskSpace, ex.Kind);
        Assert.Contains("free disk space", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    public async Task Download_HttpError_IsReported(int status)
    {
        byte[] data = Helpers.Bytes(1000);
        var handler = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)status));

        var ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(handler).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.Http, ex.Kind);
        Assert.Contains(status.ToString(), ex.Message);
    }

    [Fact]
    public async Task Download_NetworkFailure_IsReportedAsNetwork()
    {
        byte[] data = Helpers.Bytes(1000);
        var handler = new FakeHandler(_ => throw new HttpRequestException("no route"));

        var ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(handler).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.Network, ex.Kind);
    }

    [Fact]
    public async Task Download_Cancelled_KeepsPartFileAndLaterResumes()
    {
        byte[] data = Helpers.Bytes(400_000);
        using var cts = new CancellationTokenSource();
        // Cancel as soon as the first progress report arrives.
        var progress = new SyncProgress<DownloadProgress>(p =>
        {
            if (p.Phase == DownloadPhase.Downloading)
            {
                cts.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Manager(FakeHandler.ForFile(data)).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), progress, cts.Token));

        Assert.Null(_store.Get("clip"));
        Assert.True(File.Exists(_store.PartPathFor("clip", ".webm")));

        await Manager(FakeHandler.ForFile(data)).DownloadAsync(Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None);
        Assert.Equal(data, File.ReadAllBytes(_store.PathOf("clip")!));
    }

    [Fact]
    public async Task Remove_DeletesFileAndPartFiles()
    {
        byte[] data = Helpers.Bytes(5000);
        await Manager(FakeHandler.ForFile(data)).DownloadAsync(Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None);
        File.WriteAllBytes(_store.PartPathFor("clip", ".mp4"), new byte[] { 1 });
        string path = _store.PathOf("clip")!;

        _store.Remove("clip");

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(_store.PartPathFor("clip", ".mp4")));
        Assert.Null(_store.Get("clip"));
    }

    [Fact]
    public void Store_FileWithWrongSize_IsNotReady()
    {
        Directory.CreateDirectory(_store.VideosFolder);
        File.WriteAllBytes(_store.FinalPathFor("a", ".webm"), new byte[10]);
        _store.Add(new StoredVideo { Id = "a", FileName = "a.webm", SizeBytes = 999 });
        Assert.Null(_store.Get("a"));
    }

    [Fact]
    public void Store_BrokenIndexFile_StartsEmptyInsteadOfCrashing()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "index.json"), "{{{ not json");
        var s = new LibraryStore(_root);
        Assert.Empty(s.All());
    }

    [Fact]
    public void Store_IndexFileNameCannotEscapeTheVideosFolder()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "index.json"), """[{"id":"evil","fileName":"../../secret.webm","sizeBytes":0}]""");
        var s = new LibraryStore(_root);
        Assert.Equal("secret.webm", s.All().Single().FileName);
    }

    [Fact]
    public void Store_MetadataSurvivesRestart()
    {
        var meta = Helpers.Video(Helpers.Bytes(10));
        _store.SaveMetadata(new Dictionary<string, ResolvedVideo> { ["clip"] = meta });
        var reopened = new LibraryStore(_root);
        Assert.Equal("Jane", reopened.GetMetadata("clip")!.Author);
    }

    [Theory]
    [InlineData("https://upload.wikimedia.org/a/b/Clip.webm", "video/webm", ".webm")]
    [InlineData("https://x.org/file", "video/mp4", ".mp4")]
    [InlineData("https://x.org/file.OGV", "", ".ogv")]
    [InlineData("https://x.org/file.exe", "", ".mp4")]
    public void ExtensionFor_PicksASafeVideoExtension(string url, string mime, string expected)
    {
        Assert.Equal(expected, LibraryStore.ExtensionFor(url, mime));
    }

    [Theory]
    [InlineData("good-id_1", "good-id_1")]
    [InlineData("../evil", "evil")]
    [InlineData("a b/c", "a_b_c")]
    [InlineData("///", "video")]
    public void SafeFileStem_RemovesPathCharacters(string id, string expected)
    {
        Assert.Equal(expected, LibraryStore.SafeFileStem(id));
    }

    private sealed class FailingStream : Stream
    {
        private int _served;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_served >= 100_000)
            {
                throw new IOException("Unable to read data from the transport connection.", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionReset));
            }

            int n = Math.Min(buffer.Length, 50_000);
            _served += n;
            return new ValueTask<int>(n);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ConnectionReset_MidDownload_IsANetworkErrorNotADiskError()
    {
        byte[] data = Helpers.Bytes(300_000);
        var handler = new FakeHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new FailingStream()) });

        LibraryException ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(handler).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.Network, ex.Kind);
        Assert.Contains("connection was lost", ex.Message);
        Assert.Contains("resume", ex.Message);
        Assert.True(File.Exists(_store.PartPathFor("clip", ".webm")), "the partial file must be kept for resuming");
    }

    [Fact]
    public async Task DnsFailure_OnTheVideoRequest_NamesDnsAndTheHost()
    {
        byte[] data = Helpers.Bytes(1000);
        var handler = new FakeHandler(_ => throw new HttpRequestException("No such host is known.", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)));

        LibraryException ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(handler).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.Network, ex.Kind);
        Assert.Contains("DNS", ex.Message);
    }

    [Fact]
    public async Task Forbidden_OnTheVideoRequest_ShowsTheStatusCode()
    {
        byte[] data = Helpers.Bytes(1000);
        var handler = new FakeHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));

        LibraryException ex = await Assert.ThrowsAsync<LibraryException>(() => Manager(handler).DownloadAsync(
            Helpers.Item(), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None));

        Assert.Equal(LibraryErrorKind.Http, ex.Kind);
        Assert.Contains("403", ex.Message);
    }
}

/// <summary>Progress&lt;T&gt; posts to another thread; the tests want the callback to run immediately.</summary>
internal sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T> _action;
    public SyncProgress(Action<T> action) => _action = action;
    public void Report(T value) => _action(value);

}
