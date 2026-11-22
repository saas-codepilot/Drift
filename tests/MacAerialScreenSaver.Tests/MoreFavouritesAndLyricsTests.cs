using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Favourites;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class InternetArchiveSourceTests
{
    private const string Search = "{\"response\":{\"docs\":[{\"identifier\":\"song1\",\"title\":\"Midnight Drive\",\"creator\":\"Someone\",\"licenseurl\":\"http://creativecommons.org/licenses/by-sa/4.0/\"},"
        + "{\"identifier\":\"song2\",\"title\":\"Midnight Drive\",\"creator\":\"Someone\",\"licenseurl\":\"http://creativecommons.org/licenses/by-nc/4.0/\"},"
        + "{\"identifier\":\"song3\",\"title\":\"Midnight Drive\",\"creator\":[\"Someone\"]},"
        + "{\"identifier\":\"song4\",\"title\":\"Another Tune\",\"creator\":\"Other\",\"licenseurl\":\"http://creativecommons.org/publicdomain/zero/1.0/\"}]}}";

    private const string Meta = "{\"files\":[{\"name\":\"Midnight Drive.mp3\",\"size\":\"1234\",\"sha1\":\"abc\",\"length\":\"201.5\"},"
        + "{\"name\":\"Midnight Drive.ogg\",\"size\":\"999\"},{\"name\":\"cover.jpg\"},{\"name\":\"Midnight Drive_sample.mp3\"},{\"name\":\"../evil.mp3\"},{\"name\":\"folder/Take 2.flac\"}]}";

    [Theory]
    [InlineData("http://creativecommons.org/licenses/by/3.0/", "CC BY 3.0")]
    [InlineData("https://creativecommons.org/licenses/by-sa/4.0/", "CC BY-SA 4.0")]
    [InlineData("http://creativecommons.org/publicdomain/zero/1.0/", "CC0 1.0")]
    [InlineData("https://creativecommons.org/publicdomain/mark/1.0/", "Public domain")]
    [InlineData("", "")]
    [InlineData("https://example.com/my-licence", "")]
    public void LicenseName_IsReadFromTheAddress(string url, string expected) => Assert.Equal(expected, InternetArchiveFreeCopySource.LicenseName(url));

    [Fact]
    public void RestrictedOrUnknownLicences_AreNotFree()
    {
        Assert.False(LicensePolicy.IsAllowed(InternetArchiveFreeCopySource.LicenseName("http://creativecommons.org/licenses/by-nc/4.0/")));
        Assert.False(LicensePolicy.IsAllowed(InternetArchiveFreeCopySource.LicenseName("http://creativecommons.org/licenses/by-nd/4.0/")));
        Assert.True(LicensePolicy.IsAllowed(InternetArchiveFreeCopySource.LicenseName("http://creativecommons.org/licenses/by/4.0/")));
    }

    [Fact]
    public async Task OnlyAStrictlyMatchingFreelyLicensedItem_IsOffered_WithItsSafeAudioFiles()
    {
        var http = new FakeHttp();
        http.Respond = uri => uri.AbsolutePath.StartsWith("/metadata/") ? FakeHttp.Json(Meta) : FakeHttp.Json(Search);
        var src = new InternetArchiveFreeCopySource(new HttpClient(http));
        IReadOnlyList<FreeCopy> found = await src.SearchAsync(new TrackQuery("Midnight Drive", "Someone", "", 200), CancellationToken.None);
        Assert.Equal(3, found.Count); // mp3, ogg, flac; no cover, no sample, no path trick
        Assert.All(found, f => Assert.StartsWith("https://archive.org/download/song1/", f.Info.DownloadUrl));
        Assert.All(found, f => Assert.Equal("CC BY-SA 4.0", f.Info.LicenseName));
        Assert.DoesNotContain(found, f => f.Info.DownloadUrl.Contains(".."));
        Assert.Single(http.Requests, r => r.AbsolutePath.StartsWith("/metadata/")); // the NC item, the unlicensed item and the other song were never fetched
        Assert.Contains(found, f => f.Format == "mp3" && f.Info.SizeBytes == 1234 && f.Info.Sha1 == "abc");
        Assert.Contains(found, f => f.Info.DownloadUrl.EndsWith("folder/Take%202.flac"));
    }

    [Fact]
    public async Task NothingFound_GivesAnEmptyList()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json("{\"response\":{\"docs\":[]}}") };
        var src = new InternetArchiveFreeCopySource(new HttpClient(http));
        Assert.Empty(await src.SearchAsync(new TrackQuery("Obscure", "Famous", "", 200), CancellationToken.None));
        Assert.Empty(InternetArchiveFreeCopySource.ParseSearch("garbage"));
    }
}

public class AttachOwnFileTests
{
    [Fact]
    public void AnOwnFile_IsCopiedIn_AndLinkedToTheFavourite()
    {
        string dir = FavFixtures.TempFolder();
        var store = new FavouriteStore(Path.Combine(dir, "favourites.json"));
        store.Settings.Folder = Path.Combine(dir, "music");
        store.Settings.AutoDownload = false;
        var svc = new FavouriteService(store, Array.Empty<IFreeCopySource>(), new FavouriteDownloader(new HttpClient(new FakeHttp())));
        svc.Toggle(FavFixtures.Song());
        string mine = Path.Combine(dir, "mine.mp3");
        File.WriteAllBytes(mine, new byte[] { 1, 2, 3 });
        FavouriteEntry e = store.Items.Single();
        Assert.True(svc.AttachFile(e.Id, mine));
        e = store.Items.Single();
        Assert.Equal(FavouriteStatus.Downloaded, e.Status);
        Assert.Equal("mp3", e.Format);
        Assert.True(File.Exists(e.FilePath));
        Assert.True(File.Exists(mine));
        Assert.False(svc.AttachFile(e.Id, Path.Combine(dir, "missing.mp3")));
        Assert.Contains("Your own file", svc.StatusFor(FavFixtures.Song()));
        Assert.Equal("", svc.StatusFor(FavFixtures.Song("Other", "Else")));
    }
}

[Collection("LyricsTiming")]
public class CompactLyricsStyleTests
{
    private static MediaSessionInfo Track() => FavFixtures.Song();

    private static LyricsState Synced(MediaSessionInfo t) =>
        new(LyricsStatus.Found, LyricsService.KeyFor(t), new List<LyricLine> { new(TimeSpan.Zero, "the line being sung") }, "", "", "LRCLIB");

    private static IslandView Build(IslandSettings s, Func<MediaSessionInfo, LyricsState> src, bool expanded = false) =>
        new(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded, LyricsSource = src };

    [Fact]
    public void TheCollapsedLyricLine_UsesItsOwnSizeWeightStyleAndColour()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings { CompactLyricsSize = 22, CompactLyricsWeight = "bold", CompactLyricsItalic = true, CompactLyricsColor = "#FFD166" };
            MediaSessionInfo t = Track();
            var v = Build(s, Synced);
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("the line being sung", v.TitleText);
            TextBlock title = v.CompactTitle;
            Assert.Equal(22, title.FontSize);
            Assert.Equal(FontWeights.Bold, title.FontWeight);
            Assert.Equal(FontStyles.Italic, title.FontStyle);
            Assert.Equal(Color.FromRgb(0xFF, 0xD1, 0x66), ((SolidColorBrush)title.Foreground).Color);
        });
    }

    [Fact]
    public void TheTitle_KeepsItsNormalLook_AndTheLyricLineIsBiggerByDefault()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            var plain = Build(new IslandSettings { LyricsInCompact = false }, Synced);
            plain.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal(13, plain.CompactTitle.FontSize);
            Assert.Equal(FontStyles.Normal, plain.CompactTitle.FontStyle);
            var lyric = Build(new IslandSettings(), Synced);
            lyric.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.True(lyric.CompactTitle.FontSize > 13);
            // and back to the title when the line goes away
            lyric.LyricsSource = k => LyricsState.Of(LyricsStatus.NotFound, LyricsService.KeyFor(k));
            lyric.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal(13, lyric.CompactTitle.FontSize);
        });
    }

    [Fact]
    public void TheNewSettings_AreClamped_AndRoundTrip()
    {
        var s = new IslandSettings { CompactLyricsSize = 400, CompactLyricsWeight = "heavy", CompactLyricsColor = "nonsense", CompactLyricsFont = "  Segoe UI  " };
        s.Normalize();
        Assert.Equal(IslandSettings.MaxCompactLyricsSize, s.CompactLyricsSize);
        Assert.Equal("semibold", s.CompactLyricsWeight);
        Assert.Equal("", s.CompactLyricsColor);
        Assert.Equal("Segoe UI", s.CompactLyricsFont);
        s.CompactLyricsSize = 2;
        s.Normalize();
        Assert.Equal(IslandSettings.MinCompactLyricsSize, s.CompactLyricsSize);
        IslandSettings c = new IslandSettings { CompactLyricsSize = 24, CompactLyricsItalic = true, AutoHideEmptyLyrics = false }.Clone();
        Assert.Equal(24, c.CompactLyricsSize);
        Assert.True(c.CompactLyricsItalic);
        Assert.False(c.AutoHideEmptyLyrics);
        Assert.True(new IslandSettings().AutoHideEmptyLyrics);
    }

    [Fact]
    public void TheLyricsArea_Closes_OnASongWithoutLyrics_AndReopensOnTheNext()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo none = Track(), has = FavFixtures.Song("Has Words", "Singer");
            var v = Build(new IslandSettings(), k => k.Title == "Has Words"
                ? new LyricsState(LyricsStatus.Found, LyricsService.KeyFor(k), new List<LyricLine> { new(TimeSpan.Zero, "words") }, "", "", "LRCLIB")
                : LyricsState.Of(LyricsStatus.NotFound, LyricsService.KeyFor(k)), expanded: true);
            v.Update(new[] { none }, none, none.PositionAtUtc, false);
            Assert.Equal(Visibility.Collapsed, v.Lyrics!.Visibility);
            v.Update(new[] { has }, has, has.PositionAtUtc, false);
            Assert.Equal(Visibility.Visible, v.Lyrics!.Visibility);
        });
    }

    [Fact]
    public void TheAutoClose_CanBeSwitchedOff_AndNeverClosesWhileSearching()
    {
        DynamicFixtures.Sta(() =>
        {
            MediaSessionInfo t = Track();
            var off = Build(new IslandSettings { AutoHideEmptyLyrics = false }, k => LyricsState.Of(LyricsStatus.NotFound, LyricsService.KeyFor(k)), expanded: true);
            off.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal(Visibility.Visible, off.Lyrics!.Visibility);
            var searching = Build(new IslandSettings(), k => LyricsState.Of(LyricsStatus.Loading, LyricsService.KeyFor(k)), expanded: true);
            searching.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal(Visibility.Visible, searching.Lyrics!.Visibility);
            var error = Build(new IslandSettings(), k => LyricsState.Of(LyricsStatus.Error, LyricsService.KeyFor(k)), expanded: true);
            error.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal(Visibility.Visible, error.Lyrics!.Visibility); // an error keeps its Retry button
        });
    }

    [Fact]
    public void TheHeart_IsBigEnoughToHit()
    {
        DynamicFixtures.Sta(() =>
        {
            foreach (bool expanded in new[] { false, true })
            {
                var v = Build(new IslandSettings(), Synced, expanded);
                Assert.True(v.FavouriteButton.Width >= 34, "box " + v.FavouriteButton.Width);
                Assert.True(((TextBlock)v.FavouriteButton.Content).FontSize >= 21);
            }
        });
    }
}
