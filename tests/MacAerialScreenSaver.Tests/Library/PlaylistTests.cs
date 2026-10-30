using System.IO;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public sealed class PlaylistTests : IDisposable
{
    private readonly string _root = Helpers.TempFolder();

    public void Dispose() => Helpers.Cleanup(_root);

    [Fact]
    public void Cursor_EmptyPlaylist_ReturnsMinusOne()
    {
        Assert.Equal(-1, new PlaylistCursor(0, true).Next());
    }

    [Fact]
    public void Cursor_NoShuffle_CyclesInOrder()
    {
        var c = new PlaylistCursor(3, false);
        Assert.Equal(new[] { 0, 1, 2, 0, 1, 2, 0 }, Enumerable.Range(0, 7).Select(_ => c.Next()).ToArray());
    }

    [Fact]
    public void Cursor_Shuffle_PlaysEveryVideoOncePerPass_AndNeverRepeatsAcrossPasses()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var c = new PlaylistCursor(4, true, new Random(seed));
            int[] seq = Enumerable.Range(0, 40).Select(_ => c.Next()).ToArray();
            for (int pass = 0; pass < 10; pass++)
            {
                Assert.Equal(new[] { 0, 1, 2, 3 }, seq.Skip(pass * 4).Take(4).OrderBy(x => x).ToArray());
            }

            for (int i = 1; i < seq.Length; i++)
            {
                Assert.True(seq[i] != seq[i - 1], $"seed {seed} repeated at {i}");
            }
        }
    }

    [Fact]
    public void Cursor_SingleVideo_RepeatsItself()
    {
        var c = new PlaylistCursor(1, true);
        Assert.Equal(0, c.Next());
        Assert.Equal(0, c.Next());
    }

    [Fact]
    public void PickPrimary_FindsPrimaryOrFallsBackToFirst()
    {
        Assert.Equal(1, MonitorSelector.PickPrimary(new[] { false, true }));
        Assert.Equal(0, MonitorSelector.PickPrimary(new[] { false, false }));
        Assert.Equal(0, MonitorSelector.PickPrimary(Array.Empty<bool>()));
    }

    [Fact]
    public async Task Builder_UsesDownloadedLibraryVideosAndReportsMissingOnes()
    {
        var store = new LibraryStore(_root);
        byte[] data = Helpers.Bytes(2000);
        await new DownloadManager(new System.Net.Http.HttpClient(FakeHandler.ForFile(data)), store, _ => long.MaxValue)
            .DownloadAsync(Helpers.Item("have"), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None);
        var catalog = Catalog.Parse("""{"sources":[{"id":"s","kind":"x"}],"items":[{"id":"miss","title":"Missing one","sourceId":"s","sourceKey":"k"}]}""");
        var settings = new SaverSettings { LibraryVideoIds = { "have", "miss" }, IncludeCustomVideos = false };

        PlaylistResult r = PlaylistBuilder.Build(settings, store, catalog);

        Assert.Single(r.Entries);
        Assert.True(r.Entries[0].FromLibrary);
        Assert.Contains("Jane", r.Entries[0].Credit);
        Assert.Contains("CC BY 4.0", r.Entries[0].Credit);
        Assert.Contains("Missing one", r.Problems.Single());
    }

    [Fact]
    public async Task Builder_PassesTheCatalogueTrims_SoEndCardsAreNeverShown()
    {
        var store = new LibraryStore(_root);
        byte[] data = Helpers.Bytes(2000);
        await new DownloadManager(new System.Net.Http.HttpClient(FakeHandler.ForFile(data)), store, _ => long.MaxValue)
            .DownloadAsync(Helpers.Item("have"), new FakeSource(_ => Helpers.Video(data)), null, CancellationToken.None);
        var catalog = Catalog.Parse("""{"sources":[{"id":"s","kind":"x"}],"items":[{"id":"have","title":"Has an end card","sourceId":"s","sourceKey":"k","startTrimSeconds":2,"endTrimSeconds":9}]}""");

        PlaylistResult r = PlaylistBuilder.Build(new SaverSettings { LibraryVideoIds = { "have" }, IncludeCustomVideos = false }, store, catalog);

        PlaylistEntry e = Assert.Single(r.Entries);
        Assert.Equal(2, e.TrimStart);
        Assert.Equal(9, e.TrimEnd);
    }

    [Fact]
    public void Builder_CustomFiles_AreIncludedUnlessSwitchedOff_AndWebmIsAccepted()
    {
        Directory.CreateDirectory(_root);
        string webm = Path.Combine(_root, "mine.webm");
        string mp4 = Path.Combine(_root, "mine.mp4");
        File.WriteAllBytes(webm, new byte[] { 1 });
        File.WriteAllBytes(mp4, new byte[] { 1 });
        var store = new LibraryStore(_root);
        var catalog = new Catalog();

        var on = new SaverSettings { VideoPaths = { webm, mp4, Path.Combine(_root, "gone.mp4") } };
        PlaylistResult r = PlaylistBuilder.Build(on, store, catalog);
        Assert.Equal(2, r.Entries.Count);
        Assert.Single(r.Problems);

        var off = new SaverSettings { VideoPaths = { webm }, IncludeCustomVideos = false };
        Assert.Empty(PlaylistBuilder.Build(off, store, catalog).Entries);
    }

    [Fact]
    public void MediaFormats_Problem_ExplainsWhyAFileCannotBeUsed()
    {
        Directory.CreateDirectory(_root);
        string ok = Path.Combine(_root, "a.webm");
        string bad = Path.Combine(_root, "a.txt");
        File.WriteAllBytes(ok, new byte[] { 1 });
        File.WriteAllBytes(bad, new byte[] { 1 });
        Assert.Null(MediaFormats.Problem(ok));
        Assert.Contains("not supported", MediaFormats.Problem(bad));
        Assert.Contains("not found", MediaFormats.Problem(Path.Combine(_root, "none.mp4")));
        Assert.Contains("No file", MediaFormats.Problem(null));
    }

    [Theory]
    [InlineData("a.webm", true)]
    [InlineData("a.OGV", true)]
    [InlineData("a.mp4", false)]
    public void MediaFormats_WebmAndOgvNeedTheWebEngine(string path, bool needs)
    {
        Assert.Equal(needs, MediaFormats.NeedsWebEngine(path));
    }

    [Fact]
    public void Settings_OldFileWithoutNewFields_LoadsWithSensibleDefaults()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<SaverSettings>("""{"VideoPaths":["C:\\a.mp4"],"Muted":false}""")!;
        s.Normalize();
        Assert.Single(s.VideoPaths);
        Assert.False(s.Muted);
        Assert.True(s.IncludeCustomVideos);
        Assert.Equal(2.0, s.FadeSeconds);
        Assert.Empty(s.LibraryVideoIds);
    }

    [Fact]
    public void Settings_Normalize_ClampsFadeAndDropsDuplicateIds()
    {
        var s = new SaverSettings { FadeSeconds = 99, LibraryVideoIds = { "a", "A", "", "b" } };
        s.Normalize();
        Assert.Equal(8.0, s.FadeSeconds);
        Assert.Equal(new[] { "a", "b" }, s.LibraryVideoIds);
        s.FadeSeconds = double.NaN;
        s.Normalize();
        Assert.Equal(2.0, s.FadeSeconds);
    }
}
