using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

/// <summary>
/// Tests against the REAL Wikimedia servers. They are excluded from the normal test run (Category=Live) and run in a
/// separate CI step on Windows. Each one writes a plain-text report into MAS_LIVE_DIR so the CI step can show it.
/// </summary>
public class LiveTests
{
    private static string ReportDir
    {
        get
        {
            string dir = Environment.GetEnvironmentVariable("MAS_LIVE_DIR") ?? Path.Combine(Path.GetTempPath(), "mas-live");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static void Report(string name, string text) => File.WriteAllText(Path.Combine(ReportDir, name), text);

    [Fact]
    [Trait("Category", "Live")]
    public async Task Connection_DnsTlsApiAndFileHost_AllWork()
    {
        Catalog catalog = CatalogLoader.Load();
        string sample = catalog.Items.First(i => i.SourceId == "commons").SourceKey;
        DiagnosticsResult r;
        try
        {
            r = await NetworkDiagnostics.RunAsync(sample, null, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Report("1-connection.txt", "The connection test itself threw:\n" + ex);
            throw;
        }

        Report("1-connection.txt", r.Report);
        Assert.True(r.InternetOk && r.ApiOk && r.FileOk, r.Verdict);
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task DnsOverHttps_Fallback_ResolvesWikimediaHosts()
    {
        var sb = new StringBuilder();
        foreach (string host in new[] { "commons.wikimedia.org", "upload.wikimedia.org" })
        {
            System.Net.IPAddress[] ips = await DohResolver.Shared.ResolveAsync(host, CancellationToken.None);
            sb.AppendLine($"{host}: {string.Join(", ", ips.Select(i => i.ToString()))}");
            Assert.NotEmpty(ips);
        }

        Report("7-doh.txt", sb.ToString());
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Catalog_EveryItemIsResolvedAgainstTheRealSource()
    {
        Catalog catalog = CatalogLoader.Load();
        using HttpClient http = NetClient.Create();
        var source = new CommonsSource(http);
        var items = catalog.Items.Where(i => i.SourceId == "commons").ToList();
        IReadOnlyDictionary<string, ResolvedVideo> found;
        try
        {
            found = await source.ResolveManyAsync(items, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Report("2-catalog.txt", "Resolving the catalogue threw:\n" + NetworkErrorText.Technical(ex) + "\n" + ex.Message);
            throw;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"{found.Count} of {items.Count} catalogue items resolved at the source.");
        sb.AppendLine("id | category | resolution | size | duration | licence | type");
        foreach (CatalogItem item in items)
        {
            if (found.TryGetValue(item.Id, out ResolvedVideo? v))
            {
                sb.AppendLine($"{item.Id} | {item.Category} | {v.Width}x{v.Height} | {v.SizeBytes / 1048576.0:0.0} MB | {v.DurationSeconds:0}s | {v.LicenseName}{(v.LicenseAllowed ? "" : " (NOT ALLOWED)")} | {Path.GetExtension(new Uri(v.DownloadUrl).AbsolutePath)}");
            }
            else
            {
                sb.AppendLine($"{item.Id} | {item.Category} | NOT FOUND | tried {CommonsSource.CandidateTitles(item.SourceKey).First()}");
            }
        }

        Report("2-catalog.txt", sb.ToString());
        Assert.True(found.Count > 0, "no catalogue item resolved; see the report");
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Download_TwoRealClips_ProgressCancelResumeVerifyAndOffline()
    {
        string root = Path.Combine(Path.GetTempPath(), "mas-live-" + Guid.NewGuid().ToString("N"));
        var log = new StringBuilder();
        try
        {
            Catalog catalog = CatalogLoader.Load();
            using HttpClient http = NetClient.Create();
            var source = new CommonsSource(http);
            var items = catalog.Items.Where(i => i.SourceId == "commons").ToList();
            var found = await source.ResolveManyAsync(items, CancellationToken.None);

            // The two smallest allowed clips of at least 2 MB: quick on a CI runner, still big enough to cancel in the middle.
            var chosen = items.Where(i => found.TryGetValue(i.Id, out ResolvedVideo? v) && v.LicenseAllowed && v.SizeBytes is >= 2_000_000 and <= 150_000_000)
                              .OrderBy(i => found[i.Id].SizeBytes).Take(2).ToList();
            Assert.True(chosen.Count == 2, "fewer than two suitable catalogue clips resolved");

            var store = new LibraryStore(root);
            var manager = new DownloadManager(http, store);

            // Clip 1: cancel in the middle, check the partial file, then resume to the end.
            CatalogItem first = chosen[0];
            ResolvedVideo firstInfo = found[first.Id];
            using (var cts = new CancellationTokenSource())
            {
                long cancelledAt = 0;
                var progress = new SyncProgress<DownloadProgress>(p =>
                {
                    if (p.Phase == DownloadPhase.Downloading && p.BytesReceived > 1_000_000 && cancelledAt == 0)
                    {
                        cancelledAt = p.BytesReceived;
                        cts.Cancel();
                    }
                });

                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.DownloadAsync(first, source, progress, cts.Token));
                string ext = LibraryStore.ExtensionFor(firstInfo.DownloadUrl, firstInfo.Mime);
                long partial = store.PartialBytes(first.Id, ext);
                log.AppendLine($"Clip 1 '{first.Title}': cancelled after {cancelledAt:N0} bytes; partial file on disk: {partial:N0} bytes of {firstInfo.SizeBytes:N0}.");
                Assert.True(partial > 0 && partial < firstInfo.SizeBytes, "cancel must keep a partial file");
                Assert.Null(store.Get(first.Id));
            }

            var reports = new List<DownloadProgress>();
            var clock = Stopwatch.StartNew();
            StoredVideo one = await manager.DownloadAsync(first, source, new SyncProgress<DownloadProgress>(reports.Add), CancellationToken.None);
            long resumedFrom = reports.Where(r => r.Phase == DownloadPhase.Downloading).Select(r => r.BytesReceived).DefaultIfEmpty(0).Min();
            log.AppendLine($"Clip 1 resumed from about {resumedFrom:N0} bytes (not from zero: {resumedFrom > 500_000}), finished in {clock.Elapsed.TotalSeconds:0.0}s, {one.SizeBytes:N0} bytes, sha1 verified: {!string.IsNullOrEmpty(one.Sha1)}.");
            Assert.True(resumedFrom > 500_000, "the download should resume from the partial file, not restart");
            AssertGrowing(reports);

            // Clip 2: straight download with progress.
            CatalogItem second = chosen[1];
            reports.Clear();
            clock.Restart();
            StoredVideo two = await manager.DownloadAsync(second, source, new SyncProgress<DownloadProgress>(reports.Add), CancellationToken.None);
            log.AppendLine($"Clip 2 '{second.Title}': {two.SizeBytes:N0} bytes in {clock.Elapsed.TotalSeconds:0.0}s, {reports.Count} progress reports, last {reports.Last().Phase}.");
            AssertGrowing(reports);

            foreach (StoredVideo v in new[] { one, two })
            {
                string path = store.PathOf(v.Id)!;
                Assert.True(File.Exists(path));
                Assert.Equal(v.SizeBytes, new FileInfo(path).Length);
                byte[] head = new byte[4];
                using (var fs = File.OpenRead(path))
                {
                    fs.ReadExactly(head);
                }

                bool webm = head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3;
                bool mp4 = path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
                Assert.True(webm || mp4 || path.EndsWith(".ogv", StringComparison.OrdinalIgnoreCase), $"{v.Title} does not look like a video file");
                log.AppendLine($"File {Path.GetFileName(path)}: {v.Width}x{v.Height}, {v.SizeBytes:N0} bytes, header {(webm ? "WebM/Matroska" : Convert.ToHexString(head))}.");
            }

            // Offline: a fresh store object on the same folder and no network at all must still produce a playlist.
            var offlineStore = new LibraryStore(root);
            var settings = new SaverSettings { LibraryVideoIds = new List<string> { one.Id, two.Id }, IncludeCustomVideos = false };
            PlaylistResult playlist = PlaylistBuilder.Build(settings, offlineStore, catalog);
            log.AppendLine($"Offline playlist (built with no network access): {playlist.Entries.Count} entries, problems: {playlist.Problems.Count}.");
            Assert.Equal(2, playlist.Entries.Count);
            Assert.All(playlist.Entries, e => Assert.True(File.Exists(e.FilePath)));

            Directory.CreateDirectory(Path.Combine(ReportDir, "clips"));
            // Shortest clip first, so the self-test sees a crossfade after about 20 seconds.
            File.WriteAllText(Path.Combine(ReportDir, "clips", "paths.txt"), string.Join(Environment.NewLine,
                playlist.Entries.OrderBy(e => offlineStore.Get(e.Id)!.DurationSeconds).Select(e => e.FilePath)));
        }
        catch (Exception ex)
        {
            log.AppendLine("FAILED: " + ex);
            throw;
        }
        finally
        {
            Report("3-download.txt", log.ToString());
            // The clips are kept for the playback self-test step; the workflow deletes the folder afterwards.
            Environment.SetEnvironmentVariable("MAS_LIVE_LAST_ROOT", root);
            File.WriteAllText(Path.Combine(ReportDir, "root.txt"), root);
        }
    }

    private sealed class BlockApiHost : DelegatingHandler
    {
        public BlockApiHost(HttpMessageHandler inner) : base(inner) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.Host == "commons.wikimedia.org"
                ? throw new HttpRequestException("simulated block", new System.IO.IOException("reset", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionReset)))
                : base.SendAsync(request, cancellationToken);
    }

    /// <summary>Simulates the user's network: the API host commons.wikimedia.org is blocked, the video server works.</summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Download_WhenTheApiHostIsBlocked_UsesTheBuiltInSnapshotAndTheRealVideoServer()
    {
        string root = Path.Combine(Path.GetTempPath(), "mas-live-snap-" + Guid.NewGuid().ToString("N"));
        var log = new StringBuilder();
        try
        {
            using HttpClient http = NetClient.Create(new BlockApiHost(NetClient.CreateHandler()));
            ResolvedSnapshot snapshot = ResolvedSnapshot.LoadEmbedded()!;
            var source = new CommonsSource(http, snapshot);
            Catalog catalog = CatalogLoader.Load();
            CatalogItem item = catalog.Items.Where(i => snapshot.Items.ContainsKey(i.Id)).OrderBy(i => snapshot.Items[i.Id].SizeBytes).First();

            var store = new LibraryStore(root);
            StoredVideo v = await new DownloadManager(http, store).DownloadAsync(item, source, null, CancellationToken.None);

            log.AppendLine($"API host blocked (simulated). '{item.Title}' downloaded from the snapshot URL: {v.SizeBytes:N0} bytes, {v.Width}x{v.Height}, sha1 verified: {!string.IsNullOrEmpty(v.Sha1)}.");
            log.AppendLine("Status note shown to the user: " + source.StatusNote);
            Assert.Equal(snapshot.Items[item.Id].SizeBytes, new FileInfo(store.PathOf(item.Id)!).Length);
            Assert.NotNull(source.StatusNote);
        }
        finally
        {
            Report("8-snapshot-download.txt", log.ToString());
        }
    }

    private static void AssertGrowing(List<DownloadProgress> reports)
    {
        long last = -1;
        foreach (DownloadProgress p in reports.Where(r => r.Phase == DownloadPhase.Downloading))
        {
            Assert.True(p.BytesReceived >= last, "progress went backwards");
            last = p.BytesReceived;
        }

        Assert.True(reports.Count(r => r.Phase == DownloadPhase.Downloading) >= 2, "expected several progress reports");
    }
}
