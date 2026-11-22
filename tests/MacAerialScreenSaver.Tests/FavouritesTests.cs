using System.Net;
using System.Net.Http;
using System.Text;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Favourites;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests;

internal static class FavFixtures
{
    public static string TempFolder()
    {
        string p = Path.Combine(Path.GetTempPath(), "aeroscape-fav-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(p);
        return p;
    }

    public static MediaSessionInfo Song(string title = "Midnight Drive", string artist = "Someone") =>
        DynamicFixtures.Session("Spotify.exe", title) with { Artist = artist, Album = "Roads" };

    public static ResolvedVideo Info(string mime, string url, string license = "CC BY-SA 4.0", long size = 0, string sha1 = "", string author = "Someone") =>
        new(url, size, 0, 0, 200, license, "https://creativecommons.org/licenses/by-sa/4.0/", author, "https://commons.wikimedia.org/wiki/File:x", sha1, mime);

    public static FreeCopy Copy(string format, int score = 95, string license = "CC BY-SA 4.0", string url = "https://upload.wikimedia.org/x.ogg", long size = 0, string sha1 = "") =>
        new("File:Someone - Midnight Drive." + format, format, Info("", url, license, size, sha1), score, "Wikimedia Commons");
}

internal sealed class FakeFreeSource : IFreeCopySource
{
    public string Name => "Fake source";
    public Func<TrackQuery, IReadOnlyList<FreeCopy>> Handler { get; set; } = _ => Array.Empty<FreeCopy>();
    public int Calls;

    public Task<IReadOnlyList<FreeCopy>> SearchAsync(TrackQuery asked, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Calls);
        return Task.FromResult(Handler(asked));
    }
}

public class FavouriteStoreTests
{
    [Fact]
    public void AddRemove_Persist_AndDuplicatesAreNotAdded()
    {
        string dir = FavFixtures.TempFolder();
        string path = Path.Combine(dir, "favourites.json");
        var store = new FavouriteStore(path);
        var (e, added) = store.Add(FavouriteEntry.From(FavFixtures.Song()));
        Assert.True(added);
        var (again, addedAgain) = store.Add(FavouriteEntry.From(FavFixtures.Song("midnight drive!", "SOMEONE")));
        Assert.False(addedAgain);
        Assert.Equal(e.Id, again.Id);
        Assert.Single(store.Items);

        var reopened = new FavouriteStore(path);
        Assert.Single(reopened.Items);
        Assert.Equal("Midnight Drive", reopened.Items[0].Title);
        Assert.Equal("Someone", reopened.Items[0].Artist);
        Assert.Equal("Roads", reopened.Items[0].Album);
        Assert.True(reopened.Remove(e.Id));
        Assert.False(reopened.Remove(e.Id));
        Assert.Empty(new FavouriteStore(path).Items);
    }

    [Fact]
    public void ADamagedFile_IsKept_AndTheStoreStartsEmpty()
    {
        string dir = FavFixtures.TempFolder();
        string path = Path.Combine(dir, "favourites.json");
        File.WriteAllText(path, "{ not json");
        var store = new FavouriteStore(path);
        Assert.Empty(store.Items);
        Assert.True(store.Settings.AutoDownload);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void AnInterruptedDownload_IsResetToSaved_OnLoad()
    {
        string dir = FavFixtures.TempFolder();
        string path = Path.Combine(dir, "favourites.json");
        var store = new FavouriteStore(path);
        var (e, _) = store.Add(FavouriteEntry.From(FavFixtures.Song()));
        store.Update(e.Id, x => x.Status = FavouriteStatus.Downloading);
        Assert.Equal(FavouriteStatus.Saved, new FavouriteStore(path).Items[0].Status);
    }

    [Fact]
    public void Settings_HaveSafeDefaults_AndNormalizeBadValues()
    {
        var s = new FavouriteSettings();
        Assert.True(s.AutoDownload);
        Assert.Equal("any", s.Format);
        Assert.True(s.FallbackToAnyFormat);
        s.Format = "exe";
        s.Normalize();
        Assert.Equal("any", s.Format);
        s.Format = "FLAC";
        s.Normalize();
        Assert.Equal("flac", s.Format);
    }

    [Fact]
    public void Settings_SurviveARoundTrip()
    {
        string path = Path.Combine(FavFixtures.TempFolder(), "favourites.json");
        var store = new FavouriteStore(path);
        store.Settings.Format = "mp3";
        store.Settings.AutoDownload = false;
        store.Settings.FallbackToAnyFormat = false;
        store.SaveSettings();
        FavouriteSettings back = new FavouriteStore(path).Settings;
        Assert.Equal("mp3", back.Format);
        Assert.False(back.AutoDownload);
        Assert.False(back.FallbackToAnyFormat);
    }

    [Fact]
    public void TheKey_IgnoresCaseAndPunctuation()
    {
        Assert.Equal(FavouriteKey.For("Midnight Drive", "Someone"), FavouriteKey.For("  midnight DRIVE ", "someone"));
        Assert.NotEqual(FavouriteKey.For("Midnight Drive", "Someone"), FavouriteKey.For("Midnight Drive", "Other"));
    }
}

public class FormatPickerTests
{
    [Theory]
    [InlineData("audio/ogg", "", "ogg")]
    [InlineData("audio/mpeg", "", "mp3")]
    [InlineData("audio/flac", "", "flac")]
    [InlineData("audio/wav", "", "wav")]
    [InlineData("video/webm", "", "webm")]
    [InlineData("video/mp4", "", "mp4")]
    [InlineData("", "https://x/y/z.opus?x=1", "opus")]
    [InlineData("", "https://x/y/z.oga", "ogg")]
    [InlineData("text/html", "https://x/y/z.html", "")]
    public void FormatOf_ReadsTheMimeOrTheExtension(string mime, string url, string expected) =>
        Assert.Equal(expected, FormatPicker.FormatOf(mime, url));

    [Fact]
    public void TheChosenFormat_IsUsed_WhenItExists()
    {
        var copies = new[] { FavFixtures.Copy("ogg", 99), FavFixtures.Copy("mp3", 90) };
        var (pick, note) = FormatPicker.Choose(copies, new FavouriteSettings { Format = "mp3" });
        Assert.Equal("mp3", pick!.Format);
        Assert.Equal("", note);
    }

    [Fact]
    public void AMissingFormat_FallsBack_OnlyWhenAllowed()
    {
        var copies = new[] { FavFixtures.Copy("ogg", 90) };
        var (pick, note) = FormatPicker.Choose(copies, new FavouriteSettings { Format = "mp3", FallbackToAnyFormat = true });
        Assert.Equal("ogg", pick!.Format);
        Assert.Contains("mp3", note);

        var (none, why) = FormatPicker.Choose(copies, new FavouriteSettings { Format = "mp3", FallbackToAnyFormat = false });
        Assert.Null(none);
        Assert.Contains("ogg", why);
    }

    [Fact]
    public void Any_PrefersTheBestMatch_ThenOpenAudioFormats()
    {
        var copies = new[] { FavFixtures.Copy("mp4", 90), FavFixtures.Copy("ogg", 90), FavFixtures.Copy("webm", 99) };
        Assert.Equal("webm", FormatPicker.Choose(copies, new FavouriteSettings()).Pick!.Format);
        var same = new[] { FavFixtures.Copy("mp4", 90), FavFixtures.Copy("ogg", 90) };
        Assert.Equal("ogg", FormatPicker.Choose(same, new FavouriteSettings()).Pick!.Format);
    }

    [Fact]
    public void NoCopies_GivesNoPick_AndAReason()
    {
        var (pick, note) = FormatPicker.Choose(Array.Empty<FreeCopy>(), new FavouriteSettings());
        Assert.Null(pick);
        Assert.NotEmpty(note);
    }
}

public class CommonsFreeCopyTests
{
    private static string Page(string title, string url, string mime, string license, string artist = "Someone", int size = 10) =>
        "{\"title\":\"" + title + "\",\"imageinfo\":[{\"url\":\"" + url + "\",\"size\":" + size + ",\"duration\":200,\"mime\":\"" + mime
        + "\",\"descriptionurl\":\"https://commons.wikimedia.org/wiki/" + title + "\",\"extmetadata\":{\"LicenseShortName\":{\"value\":\"" + license
        + "\"},\"Artist\":{\"value\":\"" + artist + "\"}}}]}";

    private static string Pages(params string[] pages) => "{\"query\":{\"pages\":[" + string.Join(",", pages) + "]}}";

    [Fact]
    public void ParseSearch_ReadsTitles_AndToleratesGarbage()
    {
        Assert.Equal(new[] { "File:A.ogg", "File:B.mp3" }, CommonsFreeCopySource.ParseSearch("{\"query\":{\"search\":[{\"title\":\"File:A.ogg\"},{\"title\":\"File:B.mp3\"}]}}"));
        Assert.Empty(CommonsFreeCopySource.ParseSearch("not json"));
        Assert.Empty(CommonsFreeCopySource.ParseSearch("{}"));
    }

    [Fact]
    public void SearchUrl_QuotesTheTitle_AndSearchesFiles()
    {
        string u = CommonsFreeCopySource.SearchUrl("Midnight Drive", "Someone", "audio");
        Assert.StartsWith("https://commons.wikimedia.org/", u);
        Assert.Contains("srnamespace=6", u);
        Assert.Contains("filetype%3Aaudio", u);
    }

    [Fact]
    public void Rank_KeepsOnlyAllowedLicences_KnownFormats_AndStrictMatches()
    {
        var asked = new TrackQuery("Midnight Drive", "Someone", "", 200);
        var files = new Dictionary<string, ResolvedVideo>
        {
            ["File:Someone - Midnight Drive.ogg"] = FavFixtures.Info("audio/ogg", "https://upload.wikimedia.org/a.ogg"),
            ["File:Someone - Midnight Drive (NC).mp3"] = FavFixtures.Info("audio/mpeg", "https://upload.wikimedia.org/b.mp3", "CC BY-NC 4.0"),
            ["File:Someone - Midnight Drive.pdf"] = FavFixtures.Info("application/pdf", "https://upload.wikimedia.org/c.pdf"),
            ["File:Totally Different Song.ogg"] = FavFixtures.Info("audio/ogg", "https://upload.wikimedia.org/d.ogg", author: "Nobody"),
        };
        IReadOnlyList<FreeCopy> ranked = CommonsFreeCopySource.Rank(asked, files, "Wikimedia Commons");
        Assert.Single(ranked);
        Assert.Equal("ogg", ranked[0].Format);
        Assert.True(ranked[0].Score >= MatchScorer.AcceptScore);
    }

    [Fact]
    public async Task SearchAsync_FindsAFreeCopy_ThroughTheFakeApi()
    {
        var http = new FakeHttp();
        http.Respond = uri =>
        {
            string q = uri.Query;
            if (q.Contains("list=search")) return q.Contains("filetype%3Aaudio")
                ? FakeHttp.Json("{\"query\":{\"search\":[{\"title\":\"File:Someone - Midnight Drive.ogg\"}]}}")
                : FakeHttp.Json("{\"query\":{\"search\":[]}}");
            return FakeHttp.Json(Pages(Page("File:Someone - Midnight Drive.ogg", "https://upload.wikimedia.org/a.ogg", "audio/ogg", "CC BY-SA 4.0")));
        };
        var source = new CommonsFreeCopySource(new HttpClient(http));
        IReadOnlyList<FreeCopy> found = await source.SearchAsync(new TrackQuery("Midnight Drive", "Someone", "", 200), CancellationToken.None);
        Assert.Single(found);
        Assert.Equal("ogg", found[0].Format);
    }

    [Fact]
    public async Task SearchAsync_ReturnsNothing_WhenTheSearchIsEmpty()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json("{\"query\":{\"search\":[]}}") };
        var source = new CommonsFreeCopySource(new HttpClient(http));
        Assert.Empty(await source.SearchAsync(new TrackQuery("Obscure Hit", "Famous Band", "", 200), CancellationToken.None));
    }
}

public class FavouriteDownloaderTests
{
    private static HttpClient Client(byte[] body, Action<Uri>? seen = null) =>
        new(new FakeHttp { Respond = u => { seen?.Invoke(u); return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }; } });

    private static string Sha1(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(b));

    [Fact]
    public async Task Downloads_WritesTheFile_AndADetailsFile()
    {
        byte[] data = Encoding.ASCII.GetBytes("OggS-fake-audio");
        string dir = FavFixtures.TempFolder();
        var entry = FavouriteEntry.From(FavFixtures.Song());
        var copy = FavFixtures.Copy("ogg", size: data.Length, sha1: Sha1(data));
        string path = await new FavouriteDownloader(Client(data)).DownloadAsync(entry, copy, dir, CancellationToken.None);
        Assert.EndsWith(".ogg", path);
        Assert.Equal(data, File.ReadAllBytes(path));
        string details = Path.ChangeExtension(path, ".details.json");
        Assert.True(File.Exists(details));
        string text = File.ReadAllText(details);
        Assert.Contains("Midnight Drive", text);
        Assert.Contains("Someone", text);
        Assert.Contains("CC BY-SA 4.0", text);
        Assert.Empty(Directory.GetFiles(dir, "*.part"));
    }

    [Fact]
    public async Task ASecondDownload_NeverOverwritesTheFirst()
    {
        byte[] data = { 1, 2, 3 };
        string dir = FavFixtures.TempFolder();
        var d = new FavouriteDownloader(Client(data));
        var entry = FavouriteEntry.From(FavFixtures.Song());
        string a = await d.DownloadAsync(entry, FavFixtures.Copy("ogg"), dir, CancellationToken.None);
        string b = await d.DownloadAsync(entry, FavFixtures.Copy("ogg"), dir, CancellationToken.None);
        Assert.NotEqual(a, b);
        Assert.True(File.Exists(a) && File.Exists(b));
    }

    [Fact]
    public async Task AWrongChecksumOrSize_IsRefused_AndLeavesNothingBehind()
    {
        string dir = FavFixtures.TempFolder();
        var entry = FavouriteEntry.From(FavFixtures.Song());
        var d = new FavouriteDownloader(Client(new byte[] { 1, 2, 3 }));
        await Assert.ThrowsAsync<IOException>(() => d.DownloadAsync(entry, FavFixtures.Copy("ogg", sha1: "ABCDEF"), dir, CancellationToken.None));
        await Assert.ThrowsAsync<IOException>(() => d.DownloadAsync(entry, FavFixtures.Copy("ogg", size: 99), dir, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task ARestrictedLicenceOrInsecureAddress_IsRefusedBeforeAnyRequest()
    {
        string dir = FavFixtures.TempFolder();
        int requests = 0;
        var d = new FavouriteDownloader(Client(new byte[] { 1 }, _ => requests++));
        var entry = FavouriteEntry.From(FavFixtures.Song());
        await Assert.ThrowsAsync<InvalidOperationException>(() => d.DownloadAsync(entry, FavFixtures.Copy("ogg", license: "CC BY-NC 4.0"), dir, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => d.DownloadAsync(entry, FavFixtures.Copy("ogg", url: "http://upload.wikimedia.org/x.ogg"), dir, CancellationToken.None));
        Assert.Equal(0, requests);
    }

    [Fact]
    public void SafeName_RemovesCharactersWindowsRejects()
    {
        string n = FavouriteDownloader.SafeName("AC/DC: Back <In> Black?*|\"");
        Assert.DoesNotContain(n, c => "\\/:*?\"<>|".Contains(c));
        Assert.NotEmpty(n);
    }
}

public class FavouriteServiceTests
{
    private static (FavouriteService Svc, FakeFreeSource Source, string Dir) Make(Func<TrackQuery, IReadOnlyList<FreeCopy>>? find = null, byte[]? data = null, Func<Uri, HttpResponseMessage>? respond = null, Action<FavouriteSettings>? settings = null)
    {
        string dir = FavFixtures.TempFolder();
        var store = new FavouriteStore(Path.Combine(dir, "favourites.json"));
        store.Settings.Folder = Path.Combine(dir, "music");
        settings?.Invoke(store.Settings);
        var source = new FakeFreeSource();
        if (find is not null) source.Handler = find;
        var http = new FakeHttp { Respond = respond ?? (_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data ?? new byte[] { 1, 2, 3 }) }) };
        return (new FavouriteService(store, new IFreeCopySource[] { source }, new FavouriteDownloader(new HttpClient(http))), source, dir);
    }

    [Fact]
    public async Task TheHeart_SavesTheSong_AndDownloadsTheChosenFormat()
    {
        var (svc, _, dir) = Make(_ => new[] { FavFixtures.Copy("ogg", 90), FavFixtures.Copy("mp3", 90) }, settings: s => s.Format = "mp3");
        var song = FavFixtures.Song();
        Assert.False(svc.IsFavourite(song));
        Assert.True(svc.Toggle(song));
        Assert.True(svc.IsFavourite(song));
        await svc.WhenIdleAsync();
        FavouriteEntry e = svc.Store.Items.Single();
        Assert.Equal(FavouriteStatus.Downloaded, e.Status);
        Assert.Equal("mp3", e.Format);
        Assert.EndsWith(".mp3", e.FilePath);
        Assert.True(File.Exists(e.FilePath));
        Assert.Equal("CC BY-SA 4.0", e.LicenseName);
        Assert.True(File.Exists(Path.ChangeExtension(e.FilePath, ".details.json")));
        Assert.StartsWith(Path.Combine(dir, "music"), e.FilePath);
    }

    [Fact]
    public async Task NoFreeCopy_StaysASavedFavourite_WithAReason()
    {
        var (svc, source, _) = Make();
        svc.Toggle(FavFixtures.Song());
        await svc.WhenIdleAsync();
        FavouriteEntry e = svc.Store.Items.Single();
        Assert.Equal(FavouriteStatus.NoFreeCopy, e.Status);
        Assert.Contains("stays in your favourites", e.Note);
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task AutoDownloadOff_OnlySaves()
    {
        var (svc, source, _) = Make(_ => new[] { FavFixtures.Copy("ogg") }, settings: s => s.AutoDownload = false);
        svc.Toggle(FavFixtures.Song());
        await svc.WhenIdleAsync();
        Assert.Equal(0, source.Calls);
        Assert.Equal(FavouriteStatus.Saved, svc.Store.Items.Single().Status);
    }

    [Fact]
    public async Task ClickingTheHeartAgain_RemovesIt_ButKeepsTheDownloadedFile()
    {
        var (svc, _, _) = Make(_ => new[] { FavFixtures.Copy("ogg") });
        var song = FavFixtures.Song();
        svc.Toggle(song);
        await svc.WhenIdleAsync();
        string file = svc.Store.Items.Single().FilePath;
        Assert.False(svc.Toggle(song));
        Assert.Empty(svc.Store.Items);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task ADownloadFailure_BecomesARetryableError_AndRetrySucceeds()
    {
        bool fail = true;
        var (svc, _, _) = Make(_ => new[] { FavFixtures.Copy("ogg") }, respond: _ => fail
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 9 }) });
        svc.Toggle(FavFixtures.Song());
        await svc.WhenIdleAsync();
        FavouriteEntry e = svc.Store.Items.Single();
        Assert.Equal(FavouriteStatus.Error, e.Status);
        Assert.Contains("Try again", e.Note);
        fail = false;
        svc.Retry(e.Id);
        await svc.WhenIdleAsync();
        Assert.Equal(FavouriteStatus.Downloaded, svc.Store.Items.Single().Status);
        Assert.Equal(2, svc.Store.Items.Single().Attempts);
    }

    [Fact]
    public async Task ARestrictedLicenceCopy_IsNeverDownloaded()
    {
        int downloads = 0;
        var (svc, _, _) = Make(_ => new[] { FavFixtures.Copy("ogg", license: "CC BY-NC 4.0") }, respond: _ => { downloads++; return new HttpResponseMessage(HttpStatusCode.OK); });
        svc.Toggle(FavFixtures.Song());
        await svc.WhenIdleAsync();
        Assert.Equal(0, downloads);
        Assert.Equal(FavouriteStatus.Error, svc.Store.Items.Single().Status);
    }

    [Fact]
    public void ASongWithoutATitle_CannotBeSaved()
    {
        var (svc, _, _) = Make();
        Assert.False(svc.Toggle(FavFixtures.Song("", "x")));
        Assert.Empty(svc.Store.Items);
        Assert.False(svc.IsFavourite(null));
    }
}
