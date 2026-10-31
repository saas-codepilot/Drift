using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public class SelectionAndFilterTests
{
    private static ResolvedVideo Info(int w = 3840, int h = 2160, long size = 100_000_000, double dur = 120, string lic = "CC BY 3.0", string preview = "https://upload.wikimedia.org/transcoded/x.360p.webm") =>
        new("https://upload.wikimedia.org/a/b.webm", size, w, h, dur, lic, "", "Author", "https://commons.wikimedia.org/wiki/File:b.webm", new string('a', 40), "video/webm", preview, 640, 360, 5_000_000, 20);

    private static LibraryItemViewModel Vm(string id, string category = "Mountains", ResolvedVideo? info = null, ItemState state = ItemState.NotDownloaded, string title = "")
    {
        var vm = new LibraryItemViewModel(new CatalogItem { Id = id, Title = title.Length > 0 ? title : "Video " + id, Category = category, SourceId = "commons", SourceKey = "File:" + id + ".webm", Description = "A test clip" }, null)
        {
            Info = info ?? Info(),
            State = state,
        };
        return vm;
    }

    [Fact]
    public void Summary_CountsAndSizesOnlyTheTickedDownloadableVideos()
    {
        var a = Vm("a", info: Info(size: 100_000_000)); a.MarkedForDownload = true;
        var b = Vm("b", info: Info(size: 250_000_000)); b.MarkedForDownload = true;
        var c = Vm("c"); // not ticked
        SelectionSummary s = DownloadSelection.Summarize(new[] { a, b, c });
        Assert.Equal(2, s.Count);
        Assert.Equal(350_000_000, s.TotalBytes);
        Assert.Equal(350_000_000, s.RemainingBytes);
        Assert.Empty(s.Skipped);
    }

    [Fact]
    public void Summary_ResumesPartialFiles_AndSubtractsThemFromTheRemainingSize()
    {
        var a = Vm("a", info: Info(size: 100_000_000)); a.MarkedForDownload = true; a.PartialBytes = 40_000_000;
        SelectionSummary s = DownloadSelection.Summarize(new[] { a });
        Assert.Equal(100_000_000, s.TotalBytes);
        Assert.Equal(60_000_000, s.RemainingBytes);
        Assert.Contains("still to fetch", DownloadSelection.ConfirmText(s));
    }

    [Fact]
    public void Summary_NeverIncludesVideosWithoutAVerifiedSource_OrAlreadyDownloaded_OrRunning_OrGone()
    {
        var ready = Vm("ready", state: ItemState.Ready); ready.MarkedForDownload = true;
        var busy = Vm("busy", state: ItemState.Downloading); busy.MarkedForDownload = true;
        var gone = Vm("gone"); gone.Unavailable = true; gone.MarkedForDownload = true;
        var badLicence = Vm("lic", info: Info(lic: "All rights reserved")); badLicence.MarkedForDownload = true;
        var noInfo = new LibraryItemViewModel(new CatalogItem { Id = "n", Title = "No info", Category = "Mountains", SourceId = "commons", SourceKey = "File:n.webm" }, null) { MarkedForDownload = true };
        var good = Vm("good"); good.MarkedForDownload = true;

        SelectionSummary s = DownloadSelection.Summarize(new[] { ready, busy, gone, badLicence, noInfo, good });

        Assert.Equal(new[] { "good" }, s.ToDownload.Select(i => i.Id));
        Assert.Equal(5, s.Skipped.Count);
        Assert.Contains(s.Skipped, t => t.Contains("already downloaded"));
        Assert.Contains(s.Skipped, t => t.Contains("already downloading"));
        Assert.Contains(s.Skipped, t => t.Contains("no longer available"));
        Assert.Contains(s.Skipped, t => t.Contains("not verified"));
        Assert.False(badLicence.HasVerifiedSource);
        Assert.False(noInfo.CanMark);
    }

    [Fact]
    public void Summary_NeverListsTheSameVideoTwice()
    {
        var a = Vm("a"); a.MarkedForDownload = true;
        var dup = Vm("a"); dup.MarkedForDownload = true;
        SelectionSummary s = DownloadSelection.Summarize(new[] { a, dup });
        Assert.Single(s.ToDownload);
        Assert.Contains(s.Skipped, t => t.Contains("listed twice"));
    }

    [Fact]
    public void ConfirmText_ShowsCountSizeAndWhatIsSkipped()
    {
        var a = Vm("a", info: Info(size: 123_456_789)); a.MarkedForDownload = true;
        var ready = Vm("r", state: ItemState.Ready, title: "Already here"); ready.MarkedForDownload = true;
        string text = DownloadSelection.ConfirmText(DownloadSelection.Summarize(new[] { a, ready }));
        Assert.StartsWith("Download 1 video?", text);
        Assert.Contains("MB", text);
        Assert.Contains("Already here: already downloaded", text);
    }

    [Fact]
    public void Filter_ByCategorySearchResolutionDurationAndStatus()
    {
        var uhdShort = Vm("1", "Cityscapes", Info(3840, 2160, dur: 30), title: "Hong Kong harbour");
        var hdMedium = Vm("2", "Mountains", Info(1920, 1080, dur: 120), title: "Swiss peak");
        var uhdLong = Vm("3", "Mountains", Info(3840, 2160, dur: 400), ItemState.Ready, "Alpine ridge");
        var all = new[] { uhdShort, hdMedium, uhdLong };

        Assert.Equal(3, new LibraryFilter().Apply(all).Count);
        Assert.Equal(2, new LibraryFilter { Category = "Mountains" }.Apply(all).Count);
        Assert.Equal(new[] { "1" }, new LibraryFilter { Search = "hong kong" }.Apply(all).Select(i => i.Id));
        Assert.Equal(new[] { "1", "3" }, new LibraryFilter { Resolution = ResolutionFilter.UhdOnly }.Apply(all).Select(i => i.Id));
        Assert.Equal(3, new LibraryFilter { Resolution = ResolutionFilter.FullHdOrBetter }.Apply(all).Count);
        Assert.Equal(new[] { "1" }, new LibraryFilter { Duration = DurationFilter.UnderOneMinute }.Apply(all).Select(i => i.Id));
        Assert.Equal(new[] { "2" }, new LibraryFilter { Duration = DurationFilter.OneToThreeMinutes }.Apply(all).Select(i => i.Id));
        Assert.Equal(new[] { "3" }, new LibraryFilter { Duration = DurationFilter.OverThreeMinutes }.Apply(all).Select(i => i.Id));
        Assert.Equal(new[] { "3" }, new LibraryFilter { Status = StatusFilter.Downloaded }.Apply(all).Select(i => i.Id));
        Assert.Equal(new[] { "1", "2" }, new LibraryFilter { Status = StatusFilter.NotDownloaded }.Apply(all).Select(i => i.Id));
    }

    [Fact]
    public void Preview_IsOfferedOnlyWhenSomethingRealCanBePlayed()
    {
        var streamable = Vm("s");
        Assert.True(streamable.CanPreview);
        var noStream = Vm("n", info: Info(preview: ""));
        Assert.False(noStream.HasPreviewStream);
        Assert.False(noStream.CanPreview);
        noStream.State = ItemState.Ready;   // a downloaded file can always be played locally
        Assert.True(noStream.CanPreview);
    }

    [Fact]
    public void Quality_BadgeAndDetails_ComeFromTheRealResolution()
    {
        Assert.Equal("4K", Vm("a", info: Info(3840, 2160)).QualityBadge);
        Assert.Equal("1080p", Vm("b", info: Info(1920, 1080)).QualityBadge);
        Assert.Equal("Low resolution", Vm("c", info: Info(960, 540)).QualityBadge);
        Assert.Contains("3840x2160", Vm("d").DetailsText);
    }

    [Fact]
    public void Quality_ParsesVerdicts_AndRejectedClipsAreHiddenUnlessAsked_OrAlreadyDownloaded()
    {
        CatalogQuality q = CatalogQuality.Parse("""{"generatedUtc":"2026-10-31T00:00:00Z","items":{"slow":{"status":"Approved","reason":"ok","speedPctPerSec":1.2,"cuts":0,"codec":"vp9","fps":30},"fast":{"status":"Rejected","reason":"too fast","speedPctPerSec":9.5,"cuts":3,"codec":"vp9","fps":30},"mid":{"status":"Review","reason":"hmm"}}}""");
        Assert.Equal(3, q.Count);
        Assert.Equal("Rejected", q.Find("fast")!.Status);
        Assert.Null(q.Find("missing"));

        LibraryItemViewModel slow = Vm("slow"); slow.Quality = q.Find("slow");
        LibraryItemViewModel fast = Vm("fast"); fast.Quality = q.Find("fast");
        LibraryItemViewModel mid = Vm("mid"); mid.Quality = q.Find("mid");
        LibraryItemViewModel unknown = Vm("unknown");
        var f = new LibraryFilter();
        Assert.Equal(new[] { "slow", "mid", "unknown" }, f.Apply(new[] { slow, fast, mid, unknown }).Select(i => i.Id));
        Assert.Equal("", slow.CurationBadge);
        Assert.Equal("Under review", mid.CurationBadge);
        Assert.Equal("VP9 - 30 fps", slow.CodecText);

        f.ShowRejected = true;
        Assert.Contains(fast, f.Apply(new[] { fast }));
        f.ShowRejected = false;
        fast.State = ItemState.Ready; // you already have it, so it stays visible
        Assert.Contains(fast, f.Apply(new[] { fast }));
    }

    [Fact]
    public void Curation_OverridesTheMeasuredVerdict_ButKeepsTheMeasuredNumbers()
    {
        string measured = """{"items":{"a":{"status":"Rejected","reason":"fast","speedPctPerSec":4.2,"cuts":0,"codec":"vp9","fps":30},"b":{"status":"Approved","reason":"ok","speedPctPerSec":0.1,"cuts":0,"codec":"vp8","fps":30}}}""";
        string curation = """{"items":{"a":{"status":"Review","reason":"calm and beautiful"},"b":{"status":"Rejected","reason":"timestamp burned in"},"c":{"status":"Bogus","reason":"x"}}}""";
        CatalogQuality q = CatalogQuality.Parse(measured, curation);
        ClipQuality a = q.Find("a")!;
        Assert.Equal("Review", a.Status);
        Assert.Equal("Rejected", a.MeasuredStatus);
        Assert.True(a.Reviewed);
        Assert.Equal(4.2, a.SpeedPctPerSec);
        Assert.Contains("calm and beautiful", a.Reason);
        Assert.Equal("Rejected", q.Find("b")!.Status);
        Assert.Null(q.Find("c")); // an invalid status is ignored
    }
}
