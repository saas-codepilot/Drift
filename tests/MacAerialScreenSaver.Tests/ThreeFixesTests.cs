using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacAerialScreenSaver.Dynamic;
using Xunit;

namespace MacAerialScreenSaver.Tests;

internal static class ThreeFixes
{
    /// <summary>A small picture with two colours (teal and orange) as PNG bytes.</summary>
    public static byte[] Art(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
    {
        var bmp = new WriteableBitmap(64, 64, 96, 96, PixelFormats.Bgra32, null);
        var px = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                bool second = x + y > 80;
                int i = (y * 64 + x) * 4;
                px[i] = second ? b2 : b1;
                px[i + 1] = second ? g2 : g1;
                px[i + 2] = second ? r2 : r1;
                px[i + 3] = 255;
            }
        }

        bmp.WritePixels(new Int32Rect(0, 0, 64, 64), px, 64 * 4, 0);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public static void MouseClick(UIElement target)
    {
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent, Source = target });
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent, Source = target });
    }
}

[Collection("IslandStore")]
public sealed class ArtworkThemeRuntimeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "island-" + Guid.NewGuid().ToString("N"));

    public ArtworkThemeRuntimeTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void AnOlderFile_WithAHandPickedGradient_NowGetsTheArtworkTheme()
    {
        // What the real PC had: a gradient picked earlier, and the automatic theme written as off by an older build.
        Directory.CreateDirectory(_folder);
        File.WriteAllText(IslandStore.FilePath, "{ \"GradientChosenByUser\": true, \"GradientKey\": \"graphite\", \"AutoArtworkTheme\": false }");
        IslandSettings s = IslandStore.Load();
        Assert.True(s.ArtworkThemeActive);
        Assert.Equal(IslandSettings.CurrentRevision, s.Revision);
    }

    [Fact]
    public void AFileWithoutTheSetting_IsOn_EvenWithAHandPickedGradient()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(IslandStore.FilePath, "{ \"GradientChosenByUser\": true }");
        Assert.True(IslandStore.Load().ArtworkThemeActive);
        Assert.True(new IslandSettings { GradientChosenByUser = true }.ArtworkThemeActive);
    }

    [Fact]
    public void SwitchingItOff_OrPickingAGradient_IsKept_AfterTheMigration()
    {
        IslandSettings s = IslandStore.Load();
        s.AutoArtworkTheme = false;
        IslandStore.Save(s);
        Assert.False(IslandStore.Load().ArtworkThemeActive); // the one-time switch-on happens only once
        s.AutoArtworkTheme = true;
        s.ApplyGradient(IslandGradients.Find("ocean")!, true); // a hand-picked gradient overrides it
        IslandStore.Save(s);
        Assert.False(IslandStore.Load().ArtworkThemeActive);
    }

    private static MediaSessionInfo Track(byte[]? art, string title = "Song") => DynamicFixtures.Session("Chrome.exe", title) with { Art = art };

    private static IslandView View(IslandSettings s) => new(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = true };

    [Fact]
    public void TheIslandColoursFollowTheArtwork_EvenWhenAGradientWasPickedBefore()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings { GradientChosenByUser = true, GradientKey = "graphite" };
            IslandView v = View(s);
            byte[] art = ThreeFixes.Art(0x0E, 0x6E, 0x7E, 0xE8, 0x83, 0x3A);
            MediaSessionInfo t = Track(art);
            v.Update(new[] { t }, t, DateTime.UtcNow, false);
            Assert.NotNull(v.Theme);
            Assert.Equal(v.Theme!.Start, v.AppliedStyle!.Start);
            Assert.NotEqual(IslandStyleResolver.Resolve(new IslandSettings { GradientKey = "graphite", AutoArtworkTheme = false }).Start, v.AppliedStyle.Start);
        });
    }

    [Fact]
    public void ArtworkThatArrivesLate_ChangesTheColours_AndANewTrackChangesThemAgain()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings();
            IslandView v = View(s);
            MediaSessionInfo none = Track(null, "Song A");
            v.Update(new[] { none }, none, DateTime.UtcNow, false);
            Assert.Null(v.Theme); // no artwork yet: the saved gradient

            MediaSessionInfo late = Track(ThreeFixes.Art(0x0E, 0x6E, 0x7E, 0xE8, 0x83, 0x3A), "Song A");
            v.Update(new[] { late }, late, DateTime.UtcNow, false);
            Color first = v.Theme!.Start;

            MediaSessionInfo next = Track(ThreeFixes.Art(0xB0, 0x20, 0x30, 0x30, 0x20, 0x90), "Song B");
            v.Update(new[] { next }, next, DateTime.UtcNow, false);
            Assert.NotEqual(first, v.Theme!.Start);

            MediaSessionInfo bare = Track(null, "Song C");
            v.Update(new[] { bare }, bare, DateTime.UtcNow, false);
            Assert.Null(v.Theme); // a track without artwork goes back to the saved gradient
        });
    }

    [Fact]
    public void AnUnreadablePicture_DoesNotBreakTheIsland()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView v = View(new IslandSettings());
            MediaSessionInfo t = Track(new byte[] { 1, 2, 3, 4, 5 });
            v.Update(new[] { t }, t, DateTime.UtcNow, false);
            Assert.Null(v.Theme);
        });
    }
}

public sealed class LyricsChipClickTests
{
    private static LyricsState Hindi(string key) =>
        new(LyricsStatus.Found, key, Array.Empty<LyricLine>(), "मेरा दिल तेरे पास है\nतू मेरे साथ रहना", "", "LRCLIB", 98);

    private static IslandWindow Window(out MediaSessionInfo t, out Func<int> asked)
    {
        var s = new IslandSettings { ShowLyrics = true };
        var w = new IslandWindow(new Rect(0, 0, 1920, 1080), s, new MediaSessionService(new FakeBackend()), true);
        t = DynamicFixtures.Session("Chrome.exe", "Song") with { Artist = "Artist" };
        int calls = 0;
        MediaSessionInfo track = t;
        w.View.Expanded = true;
        w.View.LyricsSource = _ => { calls++; return Hindi(LyricsService.KeyFor(track)); };
        w.View.Update(new[] { t }, t, DateTime.UtcNow, false);
        asked = () => calls;
        return w;
    }

    [Fact]
    public void ClickingUrdu_SwitchesTheScript_WithoutCollapsingOrCapturingTheMouse()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandWindow w = Window(out MediaSessionInfo t, out _);
            try
            {
                Assert.True(w.View.Expanded);
                Border chip = w.View.Lyrics!.ScriptChip(LyricsScript.Urdu);
                Assert.Equal(Visibility.Visible, chip.Visibility);
                ThreeFixes.MouseClick(chip);
                Assert.True(w.View.Expanded, "the Island collapsed");
                Assert.False(w.View.IsMouseCaptured, "the Island captured the mouse");
                Assert.Equal("urdu", w.View.Settings.LyricsDisplay);
            }
            finally
            {
                w.Close();
            }
        });
    }

    [Fact]
    public void ClickingRoman_ThenOriginal_WorksRepeatedly_AndNeverRefetches()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandWindow w = Window(out MediaSessionInfo t, out Func<int> asked);
            try
            {
                int before = asked();
                foreach (LyricsScript script in new[] { LyricsScript.Roman, LyricsScript.Urdu, LyricsScript.Original, LyricsScript.Roman })
                {
                    ThreeFixes.MouseClick(w.View.Lyrics!.ScriptChip(script));
                    Assert.True(w.View.Expanded);
                    Assert.Equal(IslandSettings.ScriptKey(script), w.View.Settings.LyricsDisplay);
                }

                Assert.Equal(before, asked());
            }
            finally
            {
                w.Close();
            }
        });
    }

    [Fact]
    public void ClickableThings_AreRecognisedAndPlainBackgroundIsNot()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandWindow w = Window(out _, out _);
            try
            {
                Assert.True(w.IsInteractive(w.View.Lyrics!.ScriptChip(LyricsScript.Urdu)));
                Assert.True(w.IsInteractive(w.View.PlayPauseButton));
                Assert.True(w.IsInteractive(((Border)w.View.Lyrics.ScriptChip(LyricsScript.Roman)).Child));
                Assert.False(w.IsInteractive(w.View));
            }
            finally
            {
                w.Close();
            }
        });
    }
}

public sealed class LocalLrcTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lrc-" + Guid.NewGuid().ToString("N"));

    public LocalLrcTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private LocalLyricsStore Store() => new(() => Path.Combine(_dir, "store"));

    private string File_(string name, byte[] bytes)
    {
        string p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    [Fact]
    public void ASyncedFile_BecomesSyncedLyrics_AndKeepsTheOriginalScript()
    {
        string f = File_("a.lrc", Encoding.UTF8.GetBytes("[ar:Someone]\n[ti:Thing]\n[00:05.00] मेरा दिल\n[00:09.50] तू मेरे साथ"));
        LocalLyricsStore store = Store();
        Assert.True(store.Import("key1", f, out string message), message);
        LyricsState s = store.TryGet("key1")!;
        Assert.Equal(LyricsStatus.Found, s.Status);
        Assert.Equal(2, s.Synced.Count);
        Assert.Equal("मेरा दिल", s.Synced[0].Text);
        Assert.Equal(LocalLyricsStore.SourceName, s.Source);
        Assert.Equal("key1", s.Key);
        Assert.True(store.Has("key1"));
        Assert.False(store.Has("other"));
    }

    [Fact]
    public void APlainFile_IsPlainLyrics_WithoutTagLines()
    {
        string f = File_("b.txt", Encoding.UTF8.GetBytes("[ti:Thing]\nline one\nline two"));
        LocalLyricsStore store = Store();
        Assert.True(store.Import("k", f, out _));
        LyricsState s = store.TryGet("k")!;
        Assert.False(s.HasSynced);
        Assert.Equal("line one\nline two", s.Plain);
    }

    [Fact]
    public void ByteOrderMarks_AndOldEncodings_AreRead()
    {
        Assert.Equal("[00:01.00] ਸਤ ਸ੍ਰੀ", LocalLyricsStore.Decode(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("[00:01.00] ਸਤ ਸ੍ਰੀ")).ToArray()));
        Assert.Equal("اردو", LocalLyricsStore.Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("اردو")).ToArray()));
        Assert.Equal("café", LocalLyricsStore.Decode(new byte[] { 0x63, 0x61, 0x66, 0xE9 })); // Windows Latin text
    }

    [Fact]
    public void NotALyricsFile_IsRefusedWithAReason_AndNothingIsKept()
    {
        LocalLyricsStore store = Store();
        Assert.False(store.Import("k", Path.Combine(_dir, "missing.lrc"), out string m1));
        Assert.Contains("not found", m1);
        Assert.False(store.Import("k", File_("empty.lrc", Array.Empty<byte>()), out string m2));
        Assert.Contains("empty or larger", m2);
        Assert.False(store.Import("k", File_("big.lrc", new byte[(int)LocalLyricsStore.MaxBytes + 1]), out _));
        Assert.False(store.Import("k", File_("tags.lrc", Encoding.UTF8.GetBytes("[ar:A]\n[ti:B]\n")), out string m3));
        Assert.Contains("no lyrics", m3);
        Assert.False(store.Import("", File_("x.lrc", Encoding.UTF8.GetBytes("hello")), out _));
        Assert.False(store.Has("k"));
    }

    [Fact]
    public void Remove_DeletesTheKeptCopy_ButNeverTheUsersOwnFile()
    {
        string f = File_("c.lrc", Encoding.UTF8.GetBytes("[00:01.00] hello"));
        LocalLyricsStore store = Store();
        store.Import("k", f, out _);
        Assert.True(store.Remove("k"));
        Assert.False(store.Has("k"));
        Assert.True(File.Exists(f));
    }

    private static MediaSessionInfo Track(string title) => DynamicFixtures.Session(title: title) with { Artist = "Artist" };

    [Fact]
    public async Task AnImportedFile_WinsOverOnlineSources_AndSurvivesARestartAndRetry()
    {
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(FakeLyricsProvider.Found("online words")) };
        LocalLyricsStore store = Store();
        var service = new LyricsService(provider, null, null, store);
        MediaSessionInfo t = Track("Song A");
        string f = File_("d.lrc", Encoding.UTF8.GetBytes("[00:01.00] my own line"));
        Assert.True(service.ImportLocal(t, f, out _));
        LyricsState s = service.Request(t, true, DateTime.UtcNow);
        Assert.Equal("my own line", s.Synced[0].Text);
        Assert.Empty(provider.Asked);

        var restarted = new LyricsService(provider, null, null, store); // a new run of the app
        Assert.Equal(LocalLyricsStore.SourceName, restarted.Request(t, true, DateTime.UtcNow).Source);
        Assert.Equal(LocalLyricsStore.SourceName, restarted.Retry(t).Source); // "search again" keeps the user's own file
        Assert.Empty(provider.Asked);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RemovingTheImport_GoesBackToOnlineSearch()
    {
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(FakeLyricsProvider.Found("online words")) };
        var service = new LyricsService(provider, null, null, Store());
        MediaSessionInfo t = Track("Song B");
        service.ImportLocal(t, File_("e.lrc", Encoding.UTF8.GetBytes("local words")), out _);
        Assert.True(service.HasLocal(t));
        service.RemoveLocal(t);
        Assert.False(service.HasLocal(t));
        for (int i = 0; i < 200 && service.Request(t, true, DateTime.UtcNow).Plain != "online words"; i++) await Task.Delay(10);
        Assert.Equal("online words", service.Request(t, true, DateTime.UtcNow).Plain);
    }

    [Fact]
    public void ABadFile_DoesNotReplaceWhatWasShown()
    {
        var service = new LyricsService(new FakeLyricsProvider(), null, null, Store());
        MediaSessionInfo t = Track("Song C");
        Assert.False(service.ImportLocal(t, File_("empty2.lrc", Array.Empty<byte>()), out string message));
        Assert.NotEmpty(message);
        Assert.False(service.HasLocal(t));
    }

    [Fact]
    public void ThePanel_OffersImport_OnlyWhenNothingWasFound()
    {
        DynamicFixtures.Sta(() =>
        {
            var p = new LyricsPanel(Brushes.White, Brushes.Gray);
            int asked = 0;
            p.ImportRequested += () => asked++;
            p.Show(LyricsState.Of(LyricsStatus.NotFound, "k"), "k", TimeSpan.Zero);
            Assert.True(p.ImportVisible);
            ThreeFixes.MouseClick(p.ImportChip);
            Assert.Equal(1, asked);
            p.Show(new LyricsState(LyricsStatus.Found, "k", Array.Empty<LyricLine>(), "words", "", "LRCLIB", 90), "k", TimeSpan.Zero);
            Assert.False(p.ImportVisible);
            p.Show(LyricsState.Of(LyricsStatus.Loading, "k"), "k", TimeSpan.Zero);
            Assert.False(p.ImportVisible);
        });
    }
}

public sealed class NativeTitleVariantTests
{
    [Fact]
    public void ATitleWithTheSongNamedInItsOwnScript_AlsoSearchesThatName()
    {
        IReadOnlyList<TrackQuery> list = TrackNames.Candidates(new TrackQuery("GUZARISH (गुज़ारिश) (Lyrical)", "T-Series", "", 297));
        Assert.Contains(list, c => c.Title == "गुज़ारिश");
        Assert.Contains(list, c => c.Title == "GUZARISH");
    }
}

public sealed class ChartLyricsProviderTests
{
    private const string Answer = "<?xml version=\"1.0\" encoding=\"utf-8\"?><GetLyricResult xmlns=\"http://api.chartlyrics.com/\"><TrackId>0</TrackId><LyricChecksum>abc</LyricChecksum><LyricId>1</LyricId>"
        + "<LyricSong>Some Song</LyricSong><LyricArtist>Some Artist</LyricArtist><LyricUrl>http://www.chartlyrics.com/x</LyricUrl><Lyric>placeholder one\r\nplaceholder two</Lyric></GetLyricResult>";

    private const string Empty = "<?xml version=\"1.0\" encoding=\"utf-8\"?><GetLyricResult xmlns=\"http://api.chartlyrics.com/\"><TrackId>0</TrackId><LyricSong /><LyricArtist /><Lyric /></GetLyricResult>";

    private static ChartLyricsProvider Make(FakeHttp http) => new(new System.Net.Http.HttpClient(http));

    [Fact]
    public async Task AMatchingAnswer_IsFound_AsPlainLyrics_WithItsAttribution()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(Answer) };
        LyricsLookup r = await Make(http).FindAsync(new TrackQuery("Some Song", "Some Artist", "", 0), CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.Equal("ChartLyrics", r.Source);
        Assert.Empty(r.Synced);
        Assert.Contains("placeholder two", r.Plain);
        Assert.DoesNotContain("\r", r.Plain);
        Assert.Contains("chartlyrics.com", r.Copyright);
        Assert.Contains("artist=Some%20Artist", http.Requests[0].AbsoluteUri);
        Assert.Contains("song=Some%20Song", http.Requests[0].AbsoluteUri);
    }

    [Fact]
    public async Task ADifferentSong_IsNeverShown()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(Answer) };
        LyricsLookup r = await Make(http).FindAsync(new TrackQuery("A Completely Different Title", "Some Artist", "", 0), CancellationToken.None);
        Assert.NotEqual(LyricsStatus.Found, r.Status);
        r = await Make(http).FindAsync(new TrackQuery("Some Song", "Another Singer", "", 0), CancellationToken.None);
        Assert.NotEqual(LyricsStatus.Found, r.Status);
    }

    [Fact]
    public async Task AnEmptyAnswer_MeansNotFound_AndBadXmlIsHarmless()
    {
        Assert.Equal(LyricsStatus.NotFound, (await Make(new FakeHttp { Respond = _ => FakeHttp.Json(Empty) }).FindAsync(new TrackQuery("Some Song", "Some Artist", "", 0), CancellationToken.None)).Status);
        Assert.Equal(LyricsStatus.NotFound, (await Make(new FakeHttp { Respond = _ => FakeHttp.Json("<not xml") }).FindAsync(new TrackQuery("Some Song", "Some Artist", "", 0), CancellationToken.None)).Status);
    }

    [Fact]
    public async Task NoArtist_MeansNoRequest()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(Answer) };
        await Make(http).FindAsync(new TrackQuery("Some Song", "", "", 0), CancellationToken.None);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task ABusyService_IsARetryableError()
    {
        var http = new FakeHttp { Respond = _ => new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)503) };
        LyricsLookup r = await Make(http).FindAsync(new TrackQuery("Some Song", "Some Artist", "", 0), CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
    }

    [Fact]
    public void ExternalEntities_AreNotLoaded()
    {
        string evil = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><r><LyricSong>a</LyricSong><LyricArtist>b</LyricArtist><Lyric>&e;</Lyric></r>";
        Assert.False(ChartLyricsProvider.TryParse(evil, out _, out _, out _));
    }

    [Fact]
    public void ItIsOnByDefault_NeedsNoKey_AndComesAfterLrclibAndBeforeMusixmatch()
    {
        var s = new IslandSettings { LyricsMusixmatch = true };
        string[] names = LyricsProviders.Build(s).Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "LRCLIB", "ChartLyrics", "Musixmatch" }, names);
        Assert.True(((ILyricsProvider)new ChartLyricsProvider(new System.Net.Http.HttpClient())).IsConfigured);
        s.LyricsChartLyrics = false;
        Assert.DoesNotContain("ChartLyrics", LyricsProviders.Build(s).Select(p => p.Name));
    }

    [Fact]
    public async Task TheChain_FallsBackToChartLyrics_WhenLrclibHasNothing()
    {
        var lrclib = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(LyricsLookup.NotFound()) };
        var chart = new ChartLyricsProvider(new System.Net.Http.HttpClient(new FakeHttp { Respond = _ => FakeHttp.Json(Answer) }));
        var chain = new ChainProvider(() => new ILyricsProvider[] { lrclib, chart });
        LyricsLookup r = await chain.FindAsync(new TrackQuery("Some Song", "Some Artist", "", 0), CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.Equal("ChartLyrics", r.Source);
    }
}
