using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class LrcParserTests
{
    [Fact]
    public void ReadsTimestampsInOrder_AndIgnoresTags()
    {
        IReadOnlyList<LyricLine> lines = LrcParser.Parse("[ar:Someone]\n[ti:Thing]\n[00:05.50] second\n[00:01.00] first\n[01:02.5] third");
        Assert.Equal(3, lines.Count);
        Assert.Equal("first", lines[0].Text);
        Assert.Equal(1000, (int)lines[0].Time.TotalMilliseconds);
        Assert.Equal(5500, (int)lines[1].Time.TotalMilliseconds);
        Assert.Equal(62500, (int)lines[2].Time.TotalMilliseconds);
    }

    [Fact]
    public void ALineWithTwoStamps_AppearsTwice()
    {
        IReadOnlyList<LyricLine> lines = LrcParser.Parse("[00:10.00][00:30.00] again");
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal("again", l.Text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("just plain words\nwithout stamps")]
    public void NoTimestamps_MeansNoSyncedLines(string? text) => Assert.Empty(LrcParser.Parse(text));

    [Fact]
    public void IndexAt_FollowsThePosition()
    {
        IReadOnlyList<LyricLine> lines = LrcParser.Parse("[00:02.00] a\n[00:04.00] b\n[00:06.00] c");
        Assert.Equal(-1, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(1)));
        Assert.Equal(0, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(2)));
        Assert.Equal(1, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(5.9)));
        Assert.Equal(2, LrcParser.IndexAt(lines, TimeSpan.FromSeconds(100)));
    }

    [Fact]
    public void Offset_MakesLinesAppearSooner()
    {
        IReadOnlyList<LyricLine> lines = LrcParser.Parse("[offset:500]\n[00:02.00] a");
        Assert.Equal(1500, (int)lines[0].Time.TotalMilliseconds);
    }
}

public sealed class TrackNamesTests
{
    [Theory]
    [InlineData("Song (feat. Someone)", "song")]
    [InlineData("Song - Remastered 2011", "song")]
    [InlineData("SONG", "song")]
    [InlineData("Café Song [Official Video]", "cafe song")]
    [InlineData("Song - Official Video", "song")]
    public void TitleKey_IgnoresDecorations(string title, string expected) => Assert.Equal(expected, TrackNames.TitleKey(title));

    [Theory]
    [InlineData("Artist - Topic", "Artist", true)]
    [InlineData("ArtistVEVO", "Artist", true)]
    [InlineData("Artist, Other Artist", "Other Artist", true)]
    [InlineData("Artist feat. Guest", "Artist", true)]
    [InlineData("Artist", "Different Person", false)]
    [InlineData("", "Artist", false)]
    public void ArtistsMatch_NeedsARealNameInCommon(string a, string b, bool expected) => Assert.Equal(expected, TrackNames.ArtistsMatch(a, b));

    [Fact]
    public void ABrowserVideoTitle_IsAlsoTriedAsArtistDashSong()
    {
        IReadOnlyList<TrackQuery> list = TrackNames.Candidates(new TrackQuery("Some Band - Some Song (Official Video)", "Some Channel", "", 200));
        Assert.Equal("Some Channel", list[0].Artist);
        Assert.Contains(list, c => c.Artist == "Some Band" && c.Title == "Some Song");
    }

    [Fact]
    public void NoTitle_MeansNothingToLookUp() => Assert.Empty(TrackNames.Candidates(new TrackQuery("", "Artist", "", 100)));

    [Fact]
    public void TrackKey_ChangesWithTheTrack_NotWithDecoration()
    {
        Assert.Equal(TrackNames.TrackKey("Song (Remastered)", "Artist", "Album"), TrackNames.TrackKey("Song", "Artist - Topic", "Album"));
        Assert.NotEqual(TrackNames.TrackKey("Song", "Artist", "Album"), TrackNames.TrackKey("Other", "Artist", "Album"));
        Assert.NotEqual(TrackNames.TrackKey("Song", "Artist", "Album"), TrackNames.TrackKey("Song", "Someone Else", "Album"));
    }
}

internal sealed class FakeHttp : HttpMessageHandler
{
    public Func<Uri, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        return Task.FromResult(Respond(request.RequestUri!));
    }

    public static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    public static string Record(string title, string artist, double duration, string plain = "words one\nwords two", string synced = "[00:01.00] words one\n[00:05.00] words two", bool instrumental = false) =>
        "{\"id\":1,\"trackName\":\"" + title + "\",\"artistName\":\"" + artist + "\",\"duration\":" + duration.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"instrumental\":" + (instrumental ? "true" : "false") + ",\"plainLyrics\":\"" + plain.Replace("\n", "\\n") + "\",\"syncedLyrics\":\"" + synced.Replace("\n", "\\n") + "\"}";
}

public sealed class LrclibProviderTests
{
    private static LrclibProvider Make(FakeHttp http) => new(new HttpClient(http));

    private static readonly TrackQuery Playing = new("Some Song", "Some Artist", "Some Album", 200);

    [Fact]
    public async Task AMatchingTitleAndArtist_GivesSyncedLyrics_WhenTheLengthFits()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(FakeHttp.Record("Some Song", "Some Artist", 201)) };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.True(r.SyncTrusted);
        Assert.Equal(2, r.Synced.Count);
        Assert.Contains("/api/get?", http.Requests[0].AbsoluteUri);
        Assert.Contains("track_name=Some%20Song", http.Requests[0].AbsoluteUri);
        Assert.Contains("artist_name=Some%20Artist", http.Requests[0].AbsoluteUri);
    }

    [Fact]
    public async Task ADifferentLength_ShowsPlainTextOnly_NeverFollowsTheTimestamps()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(FakeHttp.Record("Some Song", "Some Artist", 215)) };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.False(r.SyncTrusted);
        Assert.Empty(r.Synced);
        Assert.Contains("words one", r.Plain);
    }

    [Fact]
    public async Task ADifferentTitle_IsNeverShown()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(FakeHttp.Record("A Different Song", "Some Artist", 200)) };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
        Assert.Equal("", r.Plain);
    }

    [Fact]
    public async Task ADifferentArtist_IsNeverShown_EvenWithTheSameTitle()
    {
        var http = new FakeHttp
        {
            Respond = u => u.AbsolutePath.EndsWith("/search", StringComparison.Ordinal)
                ? FakeHttp.Json("[" + FakeHttp.Record("Some Song", "Someone Else Entirely", 200) + "]")
                : FakeHttp.Json(FakeHttp.Record("Some Song", "Someone Else Entirely", 200)),
        };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
    }

    [Fact]
    public async Task SearchResults_PickTheRecordingClosestInLength()
    {
        string wrong = FakeHttp.Record("Some Song", "Some Artist", 260, plain: "live version words");
        string right = FakeHttp.Record("Some Song", "Some Artist", 200, plain: "studio version words");
        var http = new FakeHttp { Respond = u => u.AbsolutePath.EndsWith("/search", StringComparison.Ordinal) ? FakeHttp.Json("[" + wrong + "," + right + "]") : new HttpResponseMessage(HttpStatusCode.NotFound) };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.Contains("studio version", r.Plain);
    }

    [Fact]
    public async Task ABrowserVideoTitle_FindsTheSongByItsArtistAndName()
    {
        var http = new FakeHttp
        {
            Respond = u => Uri.UnescapeDataString(u.Query).Contains("artist_name=Some Band", StringComparison.Ordinal) && Uri.UnescapeDataString(u.Query).Contains("track_name=Some Song", StringComparison.Ordinal)
                ? FakeHttp.Json(FakeHttp.Record("Some Song", "Some Band", 200))
                : new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        var query = new TrackQuery("Some Band - Some Song (Official Video)", "Some Channel", "", 200);
        LyricsLookup r = await Make(http).FindAsync(query, CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
    }

    [Fact]
    public async Task Nothing_IsNotFound_NotAnError()
    {
        LyricsLookup r = await Make(new FakeHttp()).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
    }

    [Fact]
    public async Task AnInstrumentalRecord_IsReportedAsInstrumental()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(FakeHttp.Record("Some Song", "Some Artist", 200, plain: "", synced: "", instrumental: true)) };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Instrumental, r.Status);
    }

    [Fact]
    public async Task TooManyRequests_HonoursRetryAfter()
    {
        var http = new FakeHttp
        {
            Respond = _ =>
            {
                var response = new HttpResponseMessage((HttpStatusCode)429);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(42));
                return response;
            },
        };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
        Assert.Equal(42, (int)r.RetryAfter.TotalSeconds);
        Assert.Single(http.Requests); // it stops asking
    }

    [Fact]
    public async Task ANetworkFailure_IsAnErrorThatCanBeRetried()
    {
        var client = new HttpClient(new ThrowingHandler());
        LyricsLookup r = await new LrclibProvider(client).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
        Assert.True(r.RetryAfter > TimeSpan.Zero);
    }

    [Fact]
    public async Task BrokenJson_IsAnError_NotACrash()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json("this is not json") };
        LyricsLookup r = await Make(http).FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
    }

    [Fact]
    public void TheClient_IdentifiesAeroScape_AsTheServiceAsks()
    {
        using HttpClient client = LrclibProvider.CreateClient();
        Assert.StartsWith("AeroScape/", client.DefaultRequestHeaders.UserAgent.ToString());
        Assert.StartsWith("https://", LrclibProvider.BaseUrl);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new HttpRequestException("offline");
    }
}

internal sealed class FakeLyricsProvider : ILyricsProvider
{
    public string Name => "fake";
    public Func<TrackQuery, CancellationToken, Task<LyricsLookup>> Handler { get; set; } = (_, _) => Task.FromResult(LyricsLookup.NotFound());
    public List<TrackQuery> Asked { get; } = new();

    public Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel)
    {
        lock (Asked) Asked.Add(query);
        return Handler(query, cancel);
    }

    public static LyricsLookup Found(string text) => new(LyricsStatus.Found, text, Array.Empty<LyricLine>(), false, "", TimeSpan.Zero);
}

public sealed class LyricsServiceTests
{
    private static MediaSessionInfo Track(string title, string artist = "Artist") => DynamicFixtures.Session(title: title) with { Artist = artist };

    private static async Task<LyricsState> WaitFor(LyricsService service, MediaSessionInfo s, Func<LyricsState, bool> done, bool enabled = true)
    {
        for (int i = 0; i < 200; i++)
        {
            LyricsState state = service.Request(s, enabled, DateTime.UtcNow);
            if (done(state)) return state;
            await Task.Delay(10);
        }

        return service.Request(s, enabled, DateTime.UtcNow);
    }

    [Fact]
    public async Task FindsLyricsForTheTrack_AndKeysThemToIt()
    {
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(FakeLyricsProvider.Found("placeholder words")) };
        var service = new LyricsService(provider);
        MediaSessionInfo a = Track("Song A");
        LyricsState first = service.Request(a, true, DateTime.UtcNow);
        Assert.Equal(LyricsStatus.Loading, first.Status);
        LyricsState done = await WaitFor(service, a, s => s.Status == LyricsStatus.Found);
        Assert.Equal(LyricsStatus.Found, done.Status);
        Assert.Equal(LyricsService.KeyFor(a), done.Key);
        Assert.Equal("placeholder words", done.Plain);
    }

    [Fact]
    public async Task ALateAnswerForAnEarlierTrack_IsThrownAway()
    {
        var gate = new TaskCompletionSource<LyricsLookup>();
        var provider = new FakeLyricsProvider
        {
            Handler = (q, _) => q.Title == "Song A" ? gate.Task : Task.FromResult(FakeLyricsProvider.Found("words for B")),
        };
        var service = new LyricsService(provider);
        MediaSessionInfo a = Track("Song A"), b = Track("Song B");
        service.Request(a, true, DateTime.UtcNow);
        LyricsState forB = await WaitFor(service, b, s => s.Status == LyricsStatus.Found);
        Assert.Equal("words for B", forB.Plain);
        gate.SetResult(FakeLyricsProvider.Found("words for A")); // A answers late
        await Task.Delay(100);
        LyricsState now = service.Request(b, true, DateTime.UtcNow);
        Assert.Equal(LyricsService.KeyFor(b), now.Key);
        Assert.Equal("words for B", now.Plain);
    }

    [Fact]
    public async Task TheSameTrack_IsAskedAboutOnlyOnce()
    {
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(FakeLyricsProvider.Found("w")) };
        var service = new LyricsService(provider);
        MediaSessionInfo a = Track("Song A");
        await WaitFor(service, a, s => s.Status == LyricsStatus.Found);
        for (int i = 0; i < 5; i++) service.Request(a, true, DateTime.UtcNow);
        MediaSessionInfo other = Track("Song B");
        await WaitFor(service, other, s => s.Status == LyricsStatus.Found);
        await WaitFor(service, a, s => s.Status == LyricsStatus.Found); // back to A: from the cache
        Assert.Equal(2, provider.Asked.Count);
    }

    [Fact]
    public void Disabled_AsksNobody()
    {
        var provider = new FakeLyricsProvider();
        var service = new LyricsService(provider);
        Assert.Equal(LyricsStatus.Disabled, service.Request(Track("Song"), false, DateTime.UtcNow).Status);
        Assert.Empty(provider.Asked);
    }

    [Fact]
    public void NoArtist_IsReportedClearly_AndNothingIsSent()
    {
        var provider = new FakeLyricsProvider();
        var service = new LyricsService(provider);
        LyricsState state = service.Request(Track("Song", artist: ""), true, DateTime.UtcNow);
        Assert.Equal(LyricsStatus.NotFound, state.Status);
        Assert.Contains("artist", state.Message);
        Assert.Empty(provider.Asked);
    }

    [Fact]
    public async Task AnError_IsRetriedLater_NotForever()
    {
        int calls = 0;
        var provider = new FakeLyricsProvider
        {
            Handler = (_, _) => Task.FromResult(++calls == 1 ? LyricsLookup.Error("busy", TimeSpan.FromMilliseconds(1)) : FakeLyricsProvider.Found("later")),
        };
        var service = new LyricsService(provider);
        MediaSessionInfo a = Track("Song A");
        Assert.Equal(LyricsStatus.Loading, service.Request(a, true, DateTime.UtcNow).Status);
        LyricsState ok = await WaitFor(service, a, s => s.Status == LyricsStatus.Found);
        Assert.Equal("later", ok.Plain);
        Assert.Equal(2, provider.Asked.Count); // the failed try, then one retry
    }

    [Fact]
    public async Task AProviderCrash_BecomesAnErrorState()
    {
        var provider = new FakeLyricsProvider { Handler = (_, _) => throw new InvalidOperationException("boom") };
        var service = new LyricsService(provider);
        LyricsState state = await WaitFor(service, Track("Song A"), s => s.Status == LyricsStatus.Error);
        Assert.Equal(LyricsStatus.Error, state.Status);
    }
}

public sealed class LyricsPanelTests
{
    private static LyricsPanel Make() => new(Brushes.White, Brushes.Gray);

    [Fact]
    public void LyricsOfAnotherTrack_NeverAppear()
    {
        DynamicFixtures.Sta(() =>
        {
            LyricsPanel p = Make();
            var other = new LyricsState(LyricsStatus.Found, "other|track|", Array.Empty<LyricLine>(), "somebody else's words", "");
            p.Show(other, "this|track|", TimeSpan.Zero);
            Assert.Equal("message", p.Mode);
            Assert.DoesNotContain("somebody else's", p.PlainText + p.MessageText + p.CurrentLine);
        });
    }

    [Fact]
    public void SyncedLyrics_FollowThePosition()
    {
        DynamicFixtures.Sta(() =>
        {
            LyricsPanel p = Make();
            var state = new LyricsState(LyricsStatus.Found, "k", LrcParser.Parse("[00:02.00] first line\n[00:06.00] second line"), "x", "");
            p.Show(state, "k", TimeSpan.FromSeconds(3));
            Assert.Equal("synced", p.Mode);
            Assert.Equal("first line", p.CurrentLine);
            p.Show(state, "k", TimeSpan.FromSeconds(7));
            Assert.Equal("second line", p.CurrentLine);
        });
    }

    [Fact]
    public void PlainLyrics_ShowInTheScrollingPanel()
    {
        DynamicFixtures.Sta(() =>
        {
            LyricsPanel p = Make();
            p.Show(new LyricsState(LyricsStatus.Found, "k", Array.Empty<LyricLine>(), "line one\nline two", ""), "k", TimeSpan.Zero);
            Assert.Equal("plain", p.Mode);
            Assert.Contains("line two", p.PlainText);
        });
    }

    [Theory]
    [InlineData("NotFound", "No lyrics found")]
    [InlineData("Instrumental", "Instrumental")]
    [InlineData("Loading", "Looking for lyrics")]
    [InlineData("Error", "will try again")]
    public void EveryOtherState_SaysSomethingClear(string status, string expected)
    {
        DynamicFixtures.Sta(() =>
        {
            LyricsPanel p = Make();
            p.Show(LyricsState.Of(Enum.Parse<LyricsStatus>(status), "k"), "k", TimeSpan.Zero);
            Assert.Equal("message", p.Mode);
            Assert.Contains(expected, p.MessageText);
        });
    }
}

public sealed class ShortcutSpecTests
{
    [Fact]
    public void TheDefault_IsCtrlAltSpace()
    {
        Assert.Equal("Ctrl+Alt+Space", ShortcutSpec.Default.ToString());
        Assert.Equal("Ctrl+Alt+Space", ShortcutSpec.DefaultText);
        Assert.Null(ShortcutSpec.Default.Validate());
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space")]
    [InlineData("Ctrl+Shift+F5")]
    [InlineData("Alt+Win+I")]
    [InlineData("Alt+Home")]
    public void Text_RoundTrips(string text) => Assert.Equal(text, ShortcutSpec.Parse(text)!.ToString());

    [Fact]
    public void Parse_AcceptsAnyOrderAndCase() => Assert.Equal("Ctrl+Alt+Space", ShortcutSpec.Parse("space + ALT + control")!.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Banana")]
    public void Parse_RejectsNonsense(string text) => Assert.Null(ShortcutSpec.Parse(text));

    [Fact]
    public void ABareKeyOrShiftOnly_IsRefused_SoTypingIsNotBroken()
    {
        Assert.NotNull(new ShortcutSpec(ShortcutMods.None, 'A').Validate());
        Assert.NotNull(new ShortcutSpec(ShortcutMods.Shift, 'A').Validate());
        Assert.NotNull(new ShortcutSpec(ShortcutMods.Ctrl | ShortcutMods.Alt, 0x2E).Validate());
        Assert.Null(new ShortcutSpec(ShortcutMods.Ctrl, 'A').Validate());
    }

    [Fact]
    public void FromKey_BuildsTheSpecFromAKeyPress()
    {
        ShortcutSpec? spec = ShortcutSpec.FromKey(Key.Space, ModifierKeys.Control | ModifierKeys.Alt);
        Assert.Equal("Ctrl+Alt+Space", spec!.ToString());
        Assert.Null(ShortcutSpec.FromKey(Key.LeftCtrl, ModifierKeys.Control)); // modifiers alone are not a shortcut yet
    }
}

internal sealed class FakeHotkeys : IHotkeyNative
{
    public HashSet<string> TakenByOthers { get; } = new();
    public (ShortcutMods Mods, int Vk)? Registered { get; private set; }
    public int Disposed { get; private set; }
    public event Action<int>? Pressed;

    public bool Register(int id, ShortcutMods mods, int virtualKey, out int error)
    {
        if (TakenByOthers.Contains(new ShortcutSpec(mods, virtualKey).ToString())) { error = 1409; return false; }
        Registered = (mods, virtualKey);
        error = 0;
        return true;
    }

    public void Unregister(int id) => Registered = null;

    public void Press() => Pressed?.Invoke(ShortcutManager.HotkeyId);

    public void Dispose() => Disposed++;
}

public sealed class ShortcutManagerTests
{
    [Fact]
    public void Registering_Works_AndPressingRaisesTheEventOnce()
    {
        var native = new FakeHotkeys();
        var manager = new ShortcutManager(native);
        int presses = 0;
        manager.Pressed += () => presses++;
        ShortcutResult r = manager.Register(ShortcutSpec.Default);
        Assert.True(r.Ok);
        Assert.Equal("Ctrl+Alt+Space", manager.Active!.ToString());
        native.Press();
        Assert.Equal(1, presses);
    }

    [Fact]
    public void AConflict_IsReportedClearly_AndTheOldShortcutKeepsWorking()
    {
        var native = new FakeHotkeys();
        var manager = new ShortcutManager(native);
        manager.Register(ShortcutSpec.Default);
        native.TakenByOthers.Add("Ctrl+Alt+K");
        ShortcutResult r = manager.Register(ShortcutSpec.Parse("Ctrl+Alt+K")!);
        Assert.False(r.Ok);
        Assert.Contains("already used by another program", r.Message);
        Assert.Contains("Ctrl+Alt+K", r.Message);
        Assert.Equal("Ctrl+Alt+Space", manager.Active!.ToString());
        Assert.NotNull(native.Registered);
    }

    [Fact]
    public void AConflictOnTheFirstTry_LeavesNothingRegistered_AndSaysSo()
    {
        var native = new FakeHotkeys();
        native.TakenByOthers.Add("Ctrl+Alt+Space");
        var manager = new ShortcutManager(native);
        ShortcutResult r = manager.Register(ShortcutSpec.Default);
        Assert.False(r.Ok);
        Assert.Null(manager.Active);
    }

    [Fact]
    public void AnInvalidShortcut_IsRefusedBeforeWindowsIsAsked()
    {
        var native = new FakeHotkeys();
        var manager = new ShortcutManager(native);
        ShortcutResult r = manager.Register(new ShortcutSpec(ShortcutMods.None, 'A'));
        Assert.False(r.Ok);
        Assert.Null(native.Registered);
    }

    [Fact]
    public void Dispose_ReleasesTheShortcut()
    {
        var native = new FakeHotkeys();
        var manager = new ShortcutManager(native);
        manager.Register(ShortcutSpec.Default);
        manager.Dispose();
        Assert.Null(native.Registered);
        Assert.Equal(1, native.Disposed);
    }

    [Fact]
    public void TheWindowsPart_UsesAMessageOnlyWindow_SoItCannotTakeFocus()
    {
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "IslandShortcut.cs"));
        Assert.Contains("HWND_MESSAGE", code);
        Assert.Contains("RegisterHotKey", code);
        Assert.Contains("ModNoRepeat", code);
    }
}

[Collection("IslandStore")]
public sealed class ShortcutSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "island-" + Guid.NewGuid().ToString("N"));

    public ShortcutSettingsTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void Defaults_AreTheRequestedOnes()
    {
        IslandSettings s = IslandStore.Load();
        Assert.Equal("Ctrl+Alt+Space", s.ToggleShortcut);
        Assert.True(s.ToggleShortcutEnabled);
        Assert.True(s.ShowLyrics);
    }

    [Fact]
    public void AChangedShortcut_SurvivesARestart()
    {
        IslandSettings s = IslandStore.Load();
        ShortcutResult r = IslandShortcut.Change(s, ShortcutSpec.Parse("Ctrl+Shift+F9")!);
        Assert.True(r.Ok);
        Assert.Equal("Ctrl+Shift+F9", IslandStore.Load().ToggleShortcut);
        Assert.Equal("Ctrl+Shift+F9", IslandShortcut.SpecOf(IslandStore.Load()).ToString());
    }

    [Fact]
    public void ABrokenSavedShortcut_FallsBackToTheDefault()
    {
        var s = new IslandSettings { ToggleShortcut = "Banana" };
        s.Normalize();
        Assert.Equal("Ctrl+Alt+Space", s.ToggleShortcut);
        var bare = new IslandSettings { ToggleShortcut = "A" };
        bare.Normalize();
        Assert.Equal("Ctrl+Alt+Space", bare.ToggleShortcut);
    }

    [Fact]
    public void AnInvalidChange_IsRefused_AndNothingIsSaved()
    {
        IslandSettings s = IslandStore.Load();
        ShortcutResult r = IslandShortcut.Change(s, new ShortcutSpec(ShortcutMods.None, 'A'));
        Assert.False(r.Ok);
        Assert.Equal("Ctrl+Alt+Space", IslandStore.Load().ToggleShortcut);
    }

    [Fact]
    public void Switching_LyricsOff_IsSaved()
    {
        IslandSettings s = IslandStore.Load();
        s.ShowLyrics = false;
        IslandStore.Save(s);
        Assert.False(IslandStore.Load().ShowLyrics);
    }
}

public sealed class ShortcutBehaviourTests
{
    [Fact]
    public void Forced_Shown_ShowsEvenWithNothingPlaying_AfterAutoHide_ButNeverBehindAScreensaver()
    {
        var s = new IslandSettings { AutoHide = true, AutoHideSeconds = 3, HideWhenNoMedia = true };
        Assert.False(IslandVisibility.Visible(s, false, false, 100));
        Assert.True(IslandVisibility.Visible(s, false, false, 100, forced: IslandForce.Shown));
        Assert.True(IslandVisibility.Visible(s, true, true, 0, forced: IslandForce.Shown)); // also after the user pressed X
        Assert.False(IslandVisibility.Visible(s, true, false, 0, suppressed: true, forced: IslandForce.Shown));
    }

    [Fact]
    public void Forced_Hidden_HidesEvenWhilePlaying()
    {
        var s = new IslandSettings();
        Assert.True(IslandVisibility.Visible(s, true, false, 0));
        Assert.False(IslandVisibility.Visible(s, true, false, 0, forced: IslandForce.Hidden));
    }

    [Fact]
    public void TheShortcutsModifierKeys_DoNotEndTheSaver_ButOtherKeysStillDo()
    {
        try
        {
            InputRules.ExemptShortcutModifiers(ShortcutMods.Ctrl | ShortcutMods.Alt);
            Assert.False(InputRules.KeyEndsSaver(Key.LeftCtrl));
            Assert.False(InputRules.KeyEndsSaver(Key.RightAlt));
            Assert.True(InputRules.KeyEndsSaver(Key.LeftShift)); // not part of this shortcut
            Assert.True(InputRules.KeyEndsSaver(Key.Space));     // Space alone still ends the saver; Ctrl+Alt+Space is taken by Windows
            Assert.True(InputRules.KeyEndsSaver(Key.Escape));
            Assert.False(InputRules.PageInputEndsSaver("keydown:Control"));
            Assert.False(InputRules.PageInputEndsSaver("keydown:Alt"));
            Assert.True(InputRules.PageInputEndsSaver("keydown:Shift"));
        }
        finally
        {
            InputRules.ExemptShortcutModifiers(ShortcutMods.None);
        }

        Assert.True(InputRules.KeyEndsSaver(Key.LeftCtrl));
    }

    [Fact]
    public void ToggleForced_NeverClosesTheSaver_ItOnlyTouchesTheIsland()
    {
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "IslandShortcut.cs"));
        Assert.DoesNotContain("RequestExit", code);
        Assert.DoesNotContain("Shutdown", code);
        Assert.DoesNotContain("MediaCommand", code);
        Assert.Contains("ToggleForced", code);
    }

    [Fact]
    public void ThePressFromTheTray_ReachesARunningSaver()
    {
        string name = @"Local\AeroScape.Test." + Guid.NewGuid().ToString("N");
        int hits = 0;
        using var got = new ManualResetEventSlim();
        IDisposable? listener = IslandSignal.Listen(() => { Interlocked.Increment(ref hits); got.Set(); }, name);
        Assert.NotNull(listener);
        try
        {
            IslandSignal.Raise(name);
            Assert.True(got.Wait(TimeSpan.FromSeconds(20))); // wait for the callback before disposing: disposing at once would cancel it
            Assert.Equal(1, hits);
        }
        finally
        {
            listener!.Dispose();
        }
    }

    [Fact]
    public void RaisingWithNobodyListening_IsHarmless() => IslandSignal.Raise(@"Local\AeroScape.Test.NobodyHome." + Guid.NewGuid().ToString("N"));
}

public sealed class IslandRedesignTests
{
    private static MediaSessionInfo Track() => DynamicFixtures.Session("Spotify.exe", "Midnight Drive") with { Volume = 0.6 };

    private static IslandView Build(string preset, bool expanded, double scale, string gradient)
    {
        var s = new IslandSettings { ShowLyrics = true };
        s.ApplyPreset(IslandPresets.Find(preset));
        s.ApplyGradient(IslandGradients.Find(gradient)!, true);
        s.Scale = scale;
        var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded };
        MediaSessionInfo t = Track();
        v.Update(new[] { t }, t, DateTime.UtcNow, false);
        v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        v.Arrange(new Rect(new Point(0, 0), v.DesiredSize));
        v.UpdateLayout();
        return v;
    }

    [Fact]
    public void TheCompactPill_IsGenuinelySmall()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView v = Build("classic", false, 1.0, "midnight");
            Assert.True(v.DesiredSize.Height <= 62, "pill is " + v.DesiredSize.Height);
            Assert.True(v.DesiredSize.Width <= 300, "pill is " + v.DesiredSize.Width);
        });
    }

    [Fact]
    public void TheExpandedPanel_ShowsLyricsAndAllControls()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView v = Build("classic", true, 1.0, "midnight");
            Assert.NotNull(v.Lyrics);
            Assert.True(v.Parts().ContainsKey("lyrics"));
            Assert.True(v.Parts().ContainsKey("seek"));
            Assert.True(v.Parts().ContainsKey("volume"));
        });
    }

    [Fact]
    public void SwitchingLyricsOff_RemovesThePanel_AndSaysSoToTheHost()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView v = Build("classic", true, 1.0, "midnight");
            bool edited = false;
            v.SettingsEdited += () => edited = true;
            v.LyricsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(edited);
            Assert.Null(v.Lyrics);
        });
    }

    [Fact]
    public void LyricsAreNeverAskedForInTheCompactPill()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings();
            int asked = 0;
            var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { LyricsSource = _ => { asked++; return LyricsState.None; } };
            MediaSessionInfo t = Track();
            v.Update(new[] { t }, t, DateTime.UtcNow, false);
            Assert.Equal(0, asked);
        });
    }

    [Fact]
    public void ASampleTrack_NeverGetsFakeLyrics()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings { ShowLyrics = true };
            int asked = 0;
            var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = true, LyricsSource = _ => { asked++; return LyricsState.None; } };
            MediaSessionInfo sample = IslandSample.Create(DateTime.UtcNow);
            v.Update(new[] { sample }, sample, DateTime.UtcNow, true);
            Assert.Equal(0, asked);
            Assert.Contains("Sample", v.Lyrics!.MessageText);
        });
    }

    [Theory]
    [InlineData("classic", "midnight")]
    [InlineData("glass", "aurora")]
    [InlineData("artwork", "ocean")]
    [InlineData("minimal", "graphite")]
    [InlineData("bar", "sunset")]
    [InlineData("light", "mist")]
    public void EveryPreset_ScalesItsLyricsAndControlsTogether(string preset, string gradient)
    {
        DynamicFixtures.Sta(() =>
        {
            double h1 = Build(preset, true, 1.0, gradient).DesiredSize.Height;
            double h2 = Build(preset, true, 2.0, gradient).DesiredSize.Height;
            Assert.True(Math.Abs(h2 / h1 - 2.0) < 0.02, $"{preset}: {h1} -> {h2}");
        });
    }

    /// <summary>
    /// Writes pictures of the Island (every preset, compact and expanded) to TestResults/island-previews so the design can be looked at.
    /// This also proves each state really renders. It asserts only that the pictures are not blank.
    /// </summary>
    [Fact]
    public void RendersPreviewPictures()
    {
        DynamicFixtures.Sta(() =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "island-previews");
            Directory.CreateDirectory(dir);
            var cases = new (string Preset, string Gradient)[] { ("classic", "midnight"), ("glass", "aurora"), ("artwork", "ocean"), ("minimal", "graphite"), ("bar", "sunset"), ("light", "mist") };
            foreach ((string preset, string gradient) in cases)
            {
                foreach (bool expanded in new[] { false, true })
                {
                    IslandView v = Build(preset, expanded, 1.0, gradient);
                    if (expanded && v.Lyrics is { } lyrics)
                    {
                        lyrics.Show(new LyricsState(LyricsStatus.Found, LyricsService.KeyFor(Track()), LrcParser.Parse("[00:20.00] placeholder line one\n[00:30.00] placeholder line two\n[00:40.00] placeholder line three"), "x", ""), LyricsService.KeyFor(Track()), TimeSpan.FromSeconds(31));
                        v.UpdateLayout();
                    }

                    var wrapper = new System.Windows.Controls.Grid { Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x24)) };
                    wrapper.Children.Add(new System.Windows.Controls.Border { Padding = new Thickness(24), Child = v });
                    wrapper.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    wrapper.Arrange(new Rect(new Point(0, 0), wrapper.DesiredSize));
                    wrapper.UpdateLayout();
                    int w = (int)Math.Ceiling(wrapper.ActualWidth), h = (int)Math.Ceiling(wrapper.ActualHeight);
                    var bitmap = new RenderTargetBitmap(w * 2, h * 2, 192, 192, PixelFormats.Pbgra32);
                    bitmap.Render(wrapper);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    string file = Path.Combine(dir, $"{preset}-{(expanded ? "expanded" : "compact")}.png");
                    using (FileStream fs = File.Create(file)) encoder.Save(fs);
                    Assert.True(new FileInfo(file).Length > 2000, file + " looks blank");
                }
            }
        });
    }
}
