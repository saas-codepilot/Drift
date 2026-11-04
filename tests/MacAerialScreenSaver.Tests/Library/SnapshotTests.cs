using System.Net;
using System.Net.Http;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public class SnapshotTests
{
    private const string Json = "{\"generatedUtc\":\"2026-10-29\",\"items\":{\"a\":{\"downloadUrl\":\"https://upload.wikimedia.org/x/A.webm\",\"sizeBytes\":123,\"width\":1920,\"height\":1080,\"durationSeconds\":20.5,\"licenseName\":\"CC BY 3.0\",\"licenseUrl\":\"\",\"author\":\"Jane\",\"pageUrl\":\"https://commons.wikimedia.org/wiki/File:A.webm\",\"sha1\":\"abc\",\"mime\":\"video/webm\"},\"bad\":{\"downloadUrl\":\"http://insecure/x.webm\",\"sizeBytes\":1,\"width\":1,\"height\":1,\"durationSeconds\":1,\"licenseName\":\"CC0\",\"licenseUrl\":\"\",\"author\":\"\",\"pageUrl\":\"\",\"sha1\":\"\",\"mime\":\"\"}}}";

    private static CatalogItem Item(string id) => new() { Id = id, Title = id, SourceId = "commons", SourceKey = "File:" + id + ".webm" };

    [Fact]
    public void Parse_ReadsItemsAndDropsNonHttps()
    {
        ResolvedSnapshot s = ResolvedSnapshot.Parse(Json);
        Assert.Equal("2026-10-29", s.GeneratedUtc);
        Assert.Single(s.Items);
        ResolvedVideo v = s.Items["a"];
        Assert.Equal(123, v.SizeBytes);
        Assert.Equal(1080, v.Height);
        Assert.Equal("Jane", v.Author);
        Assert.True(v.LicenseAllowed);
    }

    [Fact]
    public void TheEmbeddedSnapshot_CoversEveryCatalogItem_WithRealValues()
    {
        ResolvedSnapshot? s = ResolvedSnapshot.LoadEmbedded();
        Assert.NotNull(s);
        Catalog c = CatalogLoader.Load();
        foreach (CatalogItem item in c.Items.Where(i => i.SourceId == "commons"))
        {
            Assert.True(s!.Items.ContainsKey(item.Id), "no snapshot entry for " + item.Id);
            ResolvedVideo v = s.Items[item.Id];
            Assert.StartsWith("https://upload.wikimedia.org/", v.DownloadUrl);
            Assert.True(v.SizeBytes > 100_000, item.Id + " has no size");
            Assert.True(Math.Max(v.Width, v.Height) >= 1900, item.Id + " is below 1080p in the snapshot");
            Assert.Equal(40, v.Sha1.Length);
            Assert.True(v.LicenseAllowed, item.Id + " licence " + v.LicenseName);
        }
    }

    [Fact]
    public async Task WhenTheApiHostIsBlocked_TheSnapshotAnswers_AndSaysSo()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("reset", new System.IO.IOException("x", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionReset))));
        var source = new CommonsSource(new HttpClient(handler), ResolvedSnapshot.Parse(Json));

        var found = await source.ResolveManyAsync(new[] { Item("a"), Item("zzz") }, CancellationToken.None);

        Assert.Single(found);
        Assert.Equal("https://upload.wikimedia.org/x/A.webm", found["a"].DownloadUrl);
        Assert.Contains("saved in this program", source.StatusNote);
        Assert.Contains("2026-10-29", source.StatusNote);

        // The API is not tried again right away for the next item.
        int before = handler.Requests.Count;
        ResolvedVideo again = await source.ResolveAsync(Item("a"), CancellationToken.None);
        Assert.Equal(before, handler.Requests.Count);
        Assert.Equal(123, again.SizeBytes);
    }

    [Fact]
    public async Task WithoutASnapshot_ABlockedApiStillGivesTheRealError()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("reset"));
        var source = new CommonsSource(new HttpClient(handler));
        LibraryException ex = await Assert.ThrowsAsync<LibraryException>(() => source.ResolveAsync(Item("a"), CancellationToken.None));
        Assert.Equal(LibraryErrorKind.Network, ex.Kind);
    }

    [Fact]
    public async Task WhenTheApiWorks_TheLiveAnswerIsUsed_NotTheSnapshot()
    {
        string api = "{\"query\":{\"pages\":[{\"title\":\"File:A.webm\",\"imageinfo\":[{\"url\":\"https://upload.wikimedia.org/live/A.webm\",\"size\":999,\"width\":3840,\"height\":2160,\"duration\":5,\"sha1\":\"s\",\"mime\":\"video/webm\",\"extmetadata\":{\"LicenseShortName\":{\"value\":\"CC0\"}}}]}]}}";
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(api) });
        var source = new CommonsSource(new HttpClient(handler), ResolvedSnapshot.Parse(Json));

        ResolvedVideo v = await source.ResolveAsync(Item("a"), CancellationToken.None);

        Assert.Equal(999, v.SizeBytes);
        Assert.Null(source.StatusNote);
    }

    [Fact]
    public void TheEmbeddedQualityReport_CoversEveryCatalogItem_AndApprovedClipsReallyAreSlowAndHd()
    {
        CatalogQuality q = CatalogQuality.LoadEmbedded();
        Catalog catalog = CatalogLoader.Load();
        Assert.True(q.Count >= catalog.Items.Count, "the CI motion measurement is missing for some clips");
        foreach (CatalogItem item in catalog.Items)
        {
            ClipQuality? c = q.Find(item.Id);
            Assert.True(c is not null, item.Id + ": not measured");
            Assert.Contains(c!.Status, new[] { ClipQuality.Approved, ClipQuality.Review, ClipQuality.Rejected });
            Assert.False(string.IsNullOrWhiteSpace(c.Reason), item.Id + ": no reason recorded");
            Assert.True(c.Reviewed, item.Id + ": has no visual verdict (catalog.curation.json)");
            if (c.Status == ClipQuality.Approved)
            {
                // The CI measurement is not exactly repeatable: the same clip moved by up to about 2 points between two runs (Cape Kiwanda 1.05, then 3.03), so the limit leaves room for that. The visual verdict is what approves a clip.
                Assert.True(c.SpeedPctPerSec >= 0 && c.SpeedPctPerSec <= 4.0, item.Id + ": approved but measured speed " + c.SpeedPctPerSec);
                Assert.True(c.Cuts <= 1, item.Id + ": approved but has several cuts");
                Assert.True(c.Reviewed, item.Id + ": approved without a visual review");
            }
        }

        Assert.True(catalog.Items.Count(i => q.Find(i.Id)!.Status == ClipQuality.Approved) >= 15, "too few approved clips");
    }
}
