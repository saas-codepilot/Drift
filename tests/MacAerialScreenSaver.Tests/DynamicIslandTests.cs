using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

internal static class DynamicFixtures
{
    public static MediaSessionInfo Session(string id = "Spotify.exe", string title = "Song", MediaStatus status = MediaStatus.Playing,
        bool play = true, bool pause = true, bool next = true, bool prev = true, bool seek = true, bool current = false, double durationSeconds = 200) =>
        new(id, SourceNames.Friendly(id), title, "Artist", "Album", status, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(durationSeconds), DateTime.UtcNow,
            new SessionCaps(play, pause, next, prev, seek), null, current);

    public static void Sta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Exception("STA test failed: " + error, error);
    }
}

internal sealed class FakeBackend : IMediaSessionBackend
{
    public List<MediaSessionInfo> Sessions { get; set; } = new();
    public bool ThrowOnList { get; set; }
    public bool ThrowOnSend { get; set; }
    public Action<MediaCommand>? OnSend { get; set; }
    public List<(string Id, MediaCommand Command, TimeSpan Position)> Sent { get; } = new();

    public Task<IReadOnlyList<MediaSessionInfo>> ListAsync() =>
        ThrowOnList ? throw new InvalidOperationException("boom") : Task.FromResult<IReadOnlyList<MediaSessionInfo>>(Sessions.ToList());

    public Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position)
    {
        if (ThrowOnSend) throw new InvalidOperationException("boom");
        Sent.Add((sessionId, command, position));
        OnSend?.Invoke(command);
        return Task.FromResult(CommandResult.Sent);
    }
}

public sealed class MediaSessionModelTests
{
    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("chrome.exe", "Google Chrome")]
    [InlineData("Chrome", "Google Chrome")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("msedge.exe", "Microsoft Edge")]
    [InlineData("firefox.exe", "Firefox")]
    [InlineData("vlc.exe", "VLC")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Windows Media Player")]
    [InlineData("foobar2000.exe", "Foobar2000")]
    [InlineData("", "Unknown app")]
    public void SourceNames_AreFriendly_AndUnknownAppsAreNotInvented(string id, string expected) => Assert.Equal(expected, SourceNames.Friendly(id));

    [Fact]
    public void Chooser_UsesTheChosenSource_WhenItIsRunning()
    {
        var list = new[] { DynamicFixtures.Session("Spotify.exe", current: true), DynamicFixtures.Session("chrome.exe") };
        Assert.Equal("chrome.exe", SourceChooser.Pick(list, "CHROME.EXE")!.Id);
    }

    [Fact]
    public void Chooser_FallsBackToThePlayingSession_WhenTheChosenOneIsGone()
    {
        var list = new[] { DynamicFixtures.Session("Spotify.exe", status: MediaStatus.Paused, current: true), DynamicFixtures.Session("msedge.exe") };
        Assert.Equal("msedge.exe", SourceChooser.Pick(list, "vlc.exe")!.Id);
        Assert.Equal("msedge.exe", SourceChooser.Pick(list, "")!.Id);
    }

    [Fact]
    public void Chooser_PrefersWindowsCurrent_ThenFirst_AndHandlesNone()
    {
        var paused = new[] { DynamicFixtures.Session("a.exe", status: MediaStatus.Paused), DynamicFixtures.Session("b.exe", status: MediaStatus.Paused, current: true) };
        Assert.Equal("b.exe", SourceChooser.Pick(paused, "")!.Id);
        Assert.Equal("a.exe", SourceChooser.Pick(new[] { DynamicFixtures.Session("a.exe", status: MediaStatus.Stopped), DynamicFixtures.Session("b.exe", status: MediaStatus.Stopped) }, "")!.Id);
        Assert.Null(SourceChooser.Pick(Array.Empty<MediaSessionInfo>(), "x"));
    }

    [Fact]
    public void Controls_FollowWhatTheSessionReports()
    {
        IslandControls c = IslandControls.For(DynamicFixtures.Session(play: false, pause: true, next: false, prev: true, seek: false));
        Assert.True(c.PlayPause);
        Assert.False(c.Next);
        Assert.True(c.Previous);
        Assert.False(c.Seek);
        Assert.False(IslandControls.For(DynamicFixtures.Session(play: false, pause: false)).PlayPause);
        Assert.Equal(IslandControls.Off, IslandControls.For(null));
    }

    [Fact]
    public void Seeking_NeedsALengthToo() => Assert.False(IslandControls.For(DynamicFixtures.Session(seek: true, durationSeconds: 0)).Seek);

    [Theory]
    [InlineData(0.5, 100, 50)]
    [InlineData(-1, 100, 0)]
    [InlineData(2, 100, 100)]
    [InlineData(0.5, 0, 0)]
    public void SeekTarget_IsClampedToTheTrack(double fraction, double seconds, double expected) =>
        Assert.Equal(expected, SeekMath.Target(fraction, TimeSpan.FromSeconds(seconds)).TotalSeconds, 3);
}

public sealed class MediaSessionServiceTests
{
    [Fact]
    public async Task ListsEverySession_NotJustTheCurrentOne()
    {
        var backend = new FakeBackend { Sessions = { DynamicFixtures.Session("Spotify.exe", current: true), DynamicFixtures.Session("chrome.exe"), DynamicFixtures.Session("msedge.exe") } };
        var service = new MediaSessionService(backend);
        await service.RefreshAsync();
        Assert.Equal(3, service.Poll(DateTime.UtcNow.AddHours(-1)).Count);
    }

    [Fact]
    public async Task AFailingBackend_MeansNoSessions_NotACrash()
    {
        var service = new MediaSessionService(new FakeBackend { ThrowOnList = true });
        await service.RefreshAsync();
        Assert.Empty(service.Poll(DateTime.UtcNow.AddHours(-1)));
    }

    [Fact]
    public async Task SupportedCommands_AreSentToTheChosenSession()
    {
        var backend = new FakeBackend();
        var service = new MediaSessionService(backend);
        MediaSessionInfo s = DynamicFixtures.Session("chrome.exe");
        Assert.Equal(CommandResult.Sent, await service.SendAsync(s, MediaCommand.Next));
        Assert.Equal(CommandResult.Sent, await service.SendAsync(s, MediaCommand.PlayPause));
        Assert.Equal(CommandResult.Sent, await service.SendAsync(s, MediaCommand.Seek, TimeSpan.FromSeconds(42)));
        Assert.Equal(3, backend.Sent.Count);
        Assert.All(backend.Sent, x => Assert.Equal("chrome.exe", x.Id));
        Assert.Equal(TimeSpan.FromSeconds(42), backend.Sent[2].Position);
    }

    [Fact]
    public async Task UnsupportedCommands_AreRefusedWithoutBeingSent()
    {
        var backend = new FakeBackend();
        var service = new MediaSessionService(backend);
        MediaSessionInfo s = DynamicFixtures.Session(next: false, prev: false, seek: false);
        Assert.Equal(CommandResult.NotSupported, await service.SendAsync(s, MediaCommand.Next));
        Assert.Equal(CommandResult.NotSupported, await service.SendAsync(s, MediaCommand.Previous));
        Assert.Equal(CommandResult.NotSupported, await service.SendAsync(s, MediaCommand.Seek, TimeSpan.FromSeconds(5)));
        Assert.Equal(CommandResult.SessionGone, await service.SendAsync(null, MediaCommand.PlayPause));
        Assert.Empty(backend.Sent);
    }

    [Fact]
    public async Task ABackendThatThrowsOnSend_ReportsFailed()
    {
        var service = new MediaSessionService(new FakeBackend { ThrowOnSend = true });
        Assert.Equal(CommandResult.Failed, await service.SendAsync(DynamicFixtures.Session(), MediaCommand.PlayPause));
    }

    [Fact]
    public void TheWindowsBackend_ListsAllSessions_AndSendsRealCommands()
    {
        string code = File.ReadAllText(Path.Combine(SourceRoot(), "Dynamic", "MediaSessionService.cs"));
        Assert.Contains("GetSessions()", code);
        Assert.Contains("TryTogglePlayPauseAsync", code);
        Assert.Contains("TrySkipNextAsync", code);
        Assert.Contains("TrySkipPreviousAsync", code);
        Assert.Contains("TryChangePlaybackPositionAsync", code);
        Assert.Contains("IsPlaybackPositionEnabled", code);
    }

    internal static string SourceRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "MacAerialScreenSaver"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return Path.Combine(dir!, "src", "MacAerialScreenSaver");
    }
}

[Collection("IslandStore")]
public sealed class IslandSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "island-" + Guid.NewGuid().ToString("N"));

    public IslandSettingsTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void Defaults_AreOff_AndSafe()
    {
        IslandSettings s = IslandStore.Load();
        Assert.False(s.Enabled);
        Assert.True(s.HideWhenNoMedia);
        Assert.False(s.AutoHide);
        Assert.Equal("", s.PreferredSourceId);
        Assert.False(File.Exists(Path.Combine(_folder, "settings.json")));
    }

    [Fact]
    public void RoundTrips_AndNormalizesOutOfRangeValues()
    {
        var s = new IslandSettings { Enabled = true, PreferredSourceId = "chrome.exe", Scale = 9, Opacity = -1, PositionX = 5, PositionY = double.NaN, AutoHideSeconds = 0, Preset = "nope" };
        Assert.True(IslandStore.Save(s));
        IslandSettings back = IslandStore.Load();
        Assert.True(back.Enabled);
        Assert.Equal("chrome.exe", back.PreferredSourceId);
        Assert.Equal(IslandSettings.MaxScale, back.Scale);
        Assert.Equal(0.4, back.Opacity);
        Assert.Equal(1, back.PositionX);
        Assert.Equal(0.04, back.PositionY);
        Assert.Equal(3, back.AutoHideSeconds);
        Assert.Equal(IslandPresets.DefaultKey, back.Preset);
    }

    [Fact]
    public void ADamagedFile_IsKept_AndDefaultsAreUsed()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(IslandStore.FilePath, "{ not json");
        Assert.False(IslandStore.Load().Enabled);
        Assert.True(File.Exists(IslandStore.FilePath + ".bad"));
    }

    [Fact]
    public void ChoosingAPreset_ChangesTheLook_ButNotTheBehaviour()
    {
        var s = new IslandSettings { Enabled = true, PreferredSourceId = "msedge.exe", AutoHide = true, AutoHideSeconds = 20, PositionX = 0.3, PositionY = 0.2, StartExpanded = true };
        s.ApplyPreset(IslandPresets.Find("minimal"));
        Assert.Equal("minimal", s.Preset);
        Assert.False(s.ShowArtwork);
        Assert.True(s.Enabled);
        Assert.Equal("msedge.exe", s.PreferredSourceId);
        Assert.True(s.AutoHide);
        Assert.Equal(20, s.AutoHideSeconds);
        Assert.Equal(0.3, s.PositionX);
        Assert.True(s.StartExpanded);
    }

    [Fact]
    public void Presets_HaveUniqueKeysAndValidValues()
    {
        Assert.True(IslandPresets.All.Count >= 5);
        Assert.Equal(IslandPresets.All.Count, IslandPresets.All.Select(p => p.Key).Distinct().Count());
        Assert.All(IslandPresets.All, p =>
        {
            Assert.InRange(p.CornerRadius, 6, 40);
            Assert.Contains(p.Layout, new[] { IslandPreset.Pill, IslandPreset.Card, IslandPreset.Bar });
            Assert.Contains(p.Surface, new[] { IslandPreset.Black, IslandPreset.Glass, IslandPreset.Light });
        });
    }
}

public sealed class IslandBehaviourTests
{
    [Fact]
    public void Visibility_FollowsHideAutoHideAndMedia()
    {
        var s = new IslandSettings { AutoHide = true, AutoHideSeconds = 8, HideWhenNoMedia = true };
        Assert.True(IslandVisibility.Visible(s, true, false, 2));
        Assert.False(IslandVisibility.Visible(s, true, false, 8));
        Assert.False(IslandVisibility.Visible(s, false, false, 0));
        Assert.False(IslandVisibility.Visible(s, true, true, 0));
        s.AutoHide = false;
        Assert.True(IslandVisibility.Visible(s, true, false, 9999));
        s.HideWhenNoMedia = false;
        Assert.True(IslandVisibility.Visible(s, false, false, 0));
    }

    [Fact]
    public void Placement_IsTopCentred_AndKeptOnTheMonitor()
    {
        var monitor = new Rect(1920, 0, 1920, 1080);
        (double x, double y) = IslandVisibility.Place(monitor, 0.5, 0.04, 400, 100);
        Assert.Equal(1920 + 960 - 200, x);
        Assert.Equal(1080 * 0.04, y, 3);
        (x, y) = IslandVisibility.Place(monitor, 1, 1, 400, 100);
        Assert.Equal(monitor.Right - 400, x);
        Assert.Equal(monitor.Bottom - 100, y);
        (x, _) = IslandVisibility.Place(monitor, 0, 0, 400, 100);
        Assert.Equal(monitor.X, x);
    }

    [Fact]
    public void TheIslandWindow_TakesClicks_NeverTheKeyboardFocus_AndHasNoMouseMoveExit()
    {
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "IslandWindow.cs"));
        Assert.DoesNotContain("WsExTransparent", code);
        Assert.Contains("WsExNoActivate", code);
        Assert.Contains("KeyEndsSaver", code);
        Assert.DoesNotContain("RequestExit();\n        };\n        _view.MouseMove", code);
        int exits = System.Text.RegularExpressions.Regex.Matches(code, "RequestExit").Count;
        Assert.Equal(1, exits); // only the key handler can end the saver from here
    }

    [Fact]
    public void TheMusicWidgetStaysSeparate_AndTheIslandDoesNotUseIt()
    {
        string root = MediaSessionServiceTests.SourceRoot();
        foreach (string f in Directory.GetFiles(Path.Combine(root, "Dynamic"), "*.cs"))
        {
            string code = File.ReadAllText(f);
            Assert.DoesNotContain("MediaService.Get(", code);
        }

        string music = File.ReadAllText(Path.Combine(root, "Widgets", "MediaData.cs"));
        Assert.Contains("GetCurrentSession()", music); // the existing widget keeps its own, unchanged reader
    }
}

public sealed class IslandViewTests
{
    [Fact]
    public void TheDynamicStudioTab_CanBeBuilt_WithItsPresetGallery()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new DynamicStudioView();
            Assert.Equal(IslandPresets.All.Count, studio.PresetCardCount);
            studio.Measure(new Size(1400, 900));
            Assert.True(studio.DesiredSize.Width > 600);
        });
    }

    private static IslandView Make(IslandSettings s, List<MediaCommand> log) => new(s, (c, _) => { log.Add(c); return Task.CompletedTask; }, _ => { });

    [Fact]
    public void BuildsEveryPreset_InBothModes_WithRealAndNoData()
    {
        DynamicFixtures.Sta(() =>
        {
            foreach (IslandPreset p in IslandPresets.All)
            {
                var s = new IslandSettings();
                s.ApplyPreset(p);
                IslandView v = Make(s, new());
                foreach (bool expanded in new[] { false, true })
                {
                    v.Expanded = expanded;
                    v.Update(Array.Empty<MediaSessionInfo>(), null, DateTime.UtcNow, false);
                    Assert.Equal("Nothing playing", v.TitleText);
                    Assert.False(v.PlayPauseButton.IsEnabled);
                    v.Update(new[] { DynamicFixtures.Session() }, DynamicFixtures.Session(), DateTime.UtcNow, false);
                    Assert.Equal("Song", v.TitleText);
                    v.Measure(new Size(2000, 2000));
                    Assert.True(v.DesiredSize.Width > 100);
                }
            }
        });
    }

    [Fact]
    public void UnsupportedControls_AreDisabled_WithAReason()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView v = Make(new IslandSettings(), new());
            MediaSessionInfo s = DynamicFixtures.Session("chrome.exe", next: false, prev: true, seek: false);
            v.Expanded = true;
            v.Update(new[] { s }, s, DateTime.UtcNow, false);
            Assert.False(v.NextButton.IsEnabled);
            Assert.Contains("Google Chrome", v.NextButton.ToolTip as string);
            Assert.True(v.PreviousButton.IsEnabled);
            Assert.True(v.PlayPauseButton.IsEnabled);
            Assert.False(v.SeekEnabled);
        });
    }

    [Fact]
    public void EnabledButtons_SendTheirCommands()
    {
        DynamicFixtures.Sta(() =>
        {
            var log = new List<MediaCommand>();
            IslandView v = Make(new IslandSettings(), log);
            v.Expanded = true;
            MediaSessionInfo s = DynamicFixtures.Session();
            v.Update(new[] { s }, s, DateTime.UtcNow, false);
            foreach (Button b in new[] { v.PreviousButton, v.PlayPauseButton, v.NextButton }) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(new[] { MediaCommand.Previous, MediaCommand.PlayPause, MediaCommand.Next }, log);
        });
    }

    [Fact]
    public void ThePlayButtonShowsPause_WhilePlaying()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView v = Make(new IslandSettings(), new());
            MediaSessionInfo playing = DynamicFixtures.Session(status: MediaStatus.Playing);
            v.Update(new[] { playing }, playing, DateTime.UtcNow, false);
            Assert.Equal("", ((TextBlock)v.PlayPauseButton.Content).Text);
            MediaSessionInfo paused = DynamicFixtures.Session(status: MediaStatus.Paused);
            v.Update(new[] { paused }, paused, DateTime.UtcNow, false);
            Assert.Equal("", ((TextBlock)v.PlayPauseButton.Content).Text);
        });
    }

    [Fact]
    public void SeveralSources_GetASwitcher_ThatChoosesOne()
    {
        DynamicFixtures.Sta(() =>
        {
            string? chosen = null;
            var v = new IslandView(new IslandSettings(), (_, _) => Task.CompletedTask, id => chosen = id) { Expanded = true };
            var list = new[] { DynamicFixtures.Session("Spotify.exe"), DynamicFixtures.Session("chrome.exe"), DynamicFixtures.Session("msedge.exe") };
            v.Update(list, list[0], DateTime.UtcNow, false);
            Assert.Equal(3, v.SourceChips.Count);
            v.SourceChips[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal("chrome.exe", chosen);
        });
    }

    [Fact]
    public void SampleData_IsLabelled_AndTheIslandIsKeepAlive()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView v = Make(new IslandSettings { StartExpanded = true }, new());
            v.Expanded = true;
            MediaSessionInfo sample = IslandSample.Create(DateTime.UtcNow);
            v.Update(new[] { sample }, sample, DateTime.UtcNow, true);
            v.Measure(new Size(2000, 2000));
            Assert.True(MacAerialScreenSaver.InputRules.IsOverKeepAlive(v.PlayPauseButton));
            Assert.True(MacAerialScreenSaver.InputRules.IsOverKeepAlive(v.SeekBar));
        });
    }
}

public sealed class PlayPauseSyncTests
{
    private static SessionCaps Caps(bool play, bool pause, bool toggle = false) => new(play, pause, true, true, true, toggle);

    // Stopped = 0, Playing = 1, Paused = 2 (the enums are internal, so the test passes plain values).
    [Theory]
    [InlineData("Stopped", true, false, "Play")]
    [InlineData("Paused", true, false, "Play")]
    [InlineData("Playing", false, true, "Pause")]
    [InlineData("Playing", true, true, "Pause")]
    [InlineData("Paused", true, true, "Play")]
    public void TheCommandFollowsTheLatestState(string status, bool play, bool pause, string expected) =>
        Assert.Equal(expected, PlayPauseDecision.Choose(Enum.Parse<MediaStatus>(status), Caps(play, pause)).ToString());

    [Fact]
    public void TheToggleIsUsedOnlyWhenTheExactCommandIsNotOffered()
    {
        Assert.Equal(PlayPauseAction.Toggle, PlayPauseDecision.Choose(MediaStatus.Playing, Caps(true, false, toggle: true)));
        Assert.Equal(PlayPauseAction.Toggle, PlayPauseDecision.Choose(MediaStatus.Stopped, Caps(false, true, toggle: true)));
        Assert.Equal(PlayPauseAction.None, PlayPauseDecision.Choose(MediaStatus.Playing, Caps(true, false)));
        Assert.Equal(PlayPauseAction.None, PlayPauseDecision.Choose(MediaStatus.Stopped, Caps(false, false)));
    }

    [Fact]
    public void ATogglePressIsEnoughToEnableTheButton() =>
        Assert.True(IslandControls.For(DynamicFixtures.Session(play: false, pause: false)).PlayPause == false
            && IslandControls.For(new MediaSessionInfo("x", "X", "T", "A", "", MediaStatus.Playing, TimeSpan.Zero, TimeSpan.Zero, DateTime.UtcNow, Caps(false, false, toggle: true), null, false)).PlayPause);

    [Fact]
    public async Task TheStateShownIsTheOneTheSessionReportsAfterTheCommand()
    {
        var backend = new FakeBackend { Sessions = { DynamicFixtures.Session("chrome.exe", status: MediaStatus.Stopped) } };
        backend.OnSend = _ => backend.Sessions[0] = backend.Sessions[0] with { Status = MediaStatus.Playing };
        var service = new MediaSessionService(backend);
        await service.RefreshAsync();
        MediaSessionInfo before = service.Poll(DateTime.MinValue)[0];
        Assert.Equal(MediaStatus.Stopped, before.Status);
        Assert.Equal(CommandResult.Sent, await service.SendAsync(before, MediaCommand.PlayPause));
        await Task.Delay(600); // the service looks again shortly after a command
        Assert.Equal(MediaStatus.Playing, service.Poll(DateTime.MinValue)[0].Status);
    }

    [Fact]
    public async Task APlayPausePress_IsAlwaysPassedOn_SoAStaleButtonCannotBlockIt()
    {
        var backend = new FakeBackend();
        var service = new MediaSessionService(backend);
        MediaSessionInfo staleNoPause = DynamicFixtures.Session(play: true, pause: false);
        Assert.Equal(CommandResult.Sent, await service.SendAsync(staleNoPause, MediaCommand.PlayPause));
        Assert.Single(backend.Sent);
    }

    [Fact]
    public async Task ProblemsAreReportedHonestly()
    {
        var service = new MediaSessionService(new FakeBackend());
        Assert.Null(service.CurrentNote(DateTime.UtcNow));
        await service.SendAsync(DynamicFixtures.Session("chrome.exe", next: false), MediaCommand.Next);
        Assert.Contains("Google Chrome", service.CurrentNote(DateTime.UtcNow));
        Assert.Null(service.CurrentNote(DateTime.UtcNow.AddMinutes(1))); // notes fade
        Assert.Null(CommandNotes.For(CommandResult.Sent, "X"));
        Assert.Contains("no longer", CommandNotes.For(CommandResult.SessionGone, "X"));
        Assert.Contains("did not accept", CommandNotes.For(CommandResult.Refused, "X"));
    }

    [Fact]
    public void TheWindowsBackend_ReadsTheFreshStateBeforePlayOrPause()
    {
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "MediaSessionService.cs"));
        Assert.Contains("PlayPauseDecision.Choose", code);
        Assert.Contains("TryPauseAsync", code);
        Assert.Contains("TryPlayAsync", code);
        Assert.Contains("RefreshAfterCommandAsync", code);
        Assert.Contains("mine > _applied", code); // an older answer never replaces a newer one
    }
}

public sealed class ArtworkTests
{
    private static byte[] Png()
    {
        var pixels = new byte[4 * 4 * 4];
        System.Windows.Media.Imaging.BitmapSource bmp = System.Windows.Media.Imaging.BitmapSource.Create(4, 4, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 16);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    [Fact]
    public void RealArtwork_ReplacesThePlaceholder_AndIsDecodedOnlyOnce()
    {
        DynamicFixtures.Sta(() =>
        {
            byte[] bytes = Png();
            MediaSessionInfo s = DynamicFixtures.Session() with { Art = bytes };
            var a = new IslandView(new IslandSettings(), (_, _) => Task.CompletedTask, _ => { });
            var b = new IslandView(new IslandSettings(), (_, _) => Task.CompletedTask, _ => { });
            a.Update(new[] { s }, s, DateTime.UtcNow, false);
            b.Update(new[] { s }, s, DateTime.UtcNow, false);
            Assert.NotNull(a.ArtSource);
            Assert.False(a.PlaceholderShown);
            Assert.Same(a.ArtSource, b.ArtSource); // one decode, shared
            a.Update(new[] { s }, s, DateTime.UtcNow, false);
            Assert.Same(a.ArtSource, b.ArtSource);
        });
    }

    [Fact]
    public void WithoutArtwork_ACleanPlaceholderShows_AndANewTrackReplacesTheOldPicture()
    {
        DynamicFixtures.Sta(() =>
        {
            var v = new IslandView(new IslandSettings(), (_, _) => Task.CompletedTask, _ => { });
            MediaSessionInfo none = DynamicFixtures.Session();
            v.Update(new[] { none }, none, DateTime.UtcNow, false);
            Assert.Null(v.ArtSource);
            Assert.True(v.PlaceholderShown);
            MediaSessionInfo withArt = none with { Art = Png() };
            v.Update(new[] { withArt }, withArt, DateTime.UtcNow, false);
            Assert.NotNull(v.ArtSource);
            MediaSessionInfo nextTrackNoArt = DynamicFixtures.Session(title: "Next") ;
            v.Update(new[] { nextTrackNoArt }, nextTrackNoArt, DateTime.UtcNow, false);
            Assert.Null(v.ArtSource);
            Assert.True(v.PlaceholderShown);
        });
    }

    [Fact]
    public void TheBackendKeepsArtworkPerTrack_AndRetriesWhenItArrivesLate()
    {
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "MediaSessionService.cs"));
        Assert.Contains("MaxArtTries", code);
        Assert.Contains("SequenceEqual", code); // an identical picture keeps the decoded copy
        Assert.Contains("MaxArtBytes", code);
    }
}

public sealed class IslandStyleTests
{
    [Fact]
    public void EveryBuiltInGradient_KeepsTextReadable_InEachPreset()
    {
        foreach (IslandGradient g in IslandGradients.All)
        {
            var s = new IslandSettings(); // Opacity default
            s.ApplyGradient(g);
            ResolvedIslandStyle r = IslandStyleResolver.Resolve(s);
            AssertReadable(r);
        }
    }

    [Fact]
    public void RandomCustomColours_AreAlwaysReadable()
    {
        var rng = new Random(7);
        for (int i = 0; i < 400; i++)
        {
            var s = new IslandSettings { GradientKey = IslandGradients.Custom, GradientStart = $"#{rng.Next(0x1000000):X6}", GradientEnd = $"#{rng.Next(0x1000000):X6}" };
            AssertReadable(IslandStyleResolver.Resolve(s));
        }
    }

    [Fact]
    public void ThePresetSurfaces_AreReadableToo()
    {
        foreach (IslandPreset p in IslandPresets.All)
        {
            var s = new IslandSettings { Preset = p.Key, GradientKey = IslandGradients.FromPreset };
            AssertReadable(IslandStyleResolver.Resolve(s));
        }
    }

    private static void AssertReadable(ResolvedIslandStyle r)
    {
        System.Windows.Media.Color Under(System.Windows.Media.Color c) => r.ScrimAlpha <= 0 ? c : ColorMath.Mix(c, r.Scrim, r.ScrimAlpha);
        foreach (System.Windows.Media.Color end in new[] { r.Start, r.End })
        {
            Assert.True(ColorMath.Contrast(r.Fg, Under(end)) >= ResolvedIslandStyle.MinPrimaryContrast, $"primary text on {ColorMath.ToHex(end)}");
            Assert.True(ColorMath.Contrast(r.FgDim, Under(end)) >= ResolvedIslandStyle.MinSecondaryContrast, $"secondary text on {ColorMath.ToHex(end)}");
        }
    }

    [Fact]
    public void LightGradientsGetDarkText_AndDarkOnesLightText()
    {
        var light = new IslandSettings { GradientKey = IslandGradients.Custom, GradientStart = "#F5F5F5", GradientEnd = "#E0E0E0" };
        var dark = new IslandSettings { GradientKey = IslandGradients.Custom, GradientStart = "#101010", GradientEnd = "#202020" };
        Assert.True(ColorMath.Luminance(IslandStyleResolver.Resolve(light).Fg) < 0.2);
        Assert.True(ColorMath.Luminance(IslandStyleResolver.Resolve(dark).Fg) > 0.8);
    }

    [Fact]
    public void Directions_MapToGradientEndPoints()
    {
        (System.Windows.Point a, System.Windows.Point b) = IslandStyleResolver.Points(0);
        Assert.Equal(0, a.X, 3);
        Assert.Equal(1, b.X, 3);
        (a, b) = IslandStyleResolver.Points(90);
        Assert.Equal(0, a.Y, 3);
        Assert.Equal(1, b.Y, 3);
    }

    [Theory]
    [InlineData("#FF7A59", true)]
    [InlineData("ff7a59", true)]
    [InlineData("#abc", true)]
    [InlineData("#GG0000", false)]
    [InlineData("", false)]
    [InlineData("#12345", false)]
    public void HexColours_AreParsedStrictly(string text, bool ok) => Assert.Equal(ok, ColorMath.TryParse(text, out _));

    [Fact]
    public void Gradients_HaveUniqueKeys_AndAtLeastEightPresets()
    {
        Assert.True(IslandGradients.All.Count >= 8);
        Assert.Equal(IslandGradients.All.Count, IslandGradients.All.Select(g => g.Key).Distinct().Count());
        Assert.All(IslandGradients.All, g => Assert.True(ColorMath.TryParse(g.Start, out _) && ColorMath.TryParse(g.End, out _)));
    }

    [Fact]
    public void TheView_UsesAGradientBrush_WithTheChosenAlpha()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings { Opacity = 0.5, ShowBorder = false, ShowShadow = false };
            var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { });
            var brush = Assert.IsType<System.Windows.Media.LinearGradientBrush>(v.Background);
            Assert.Equal(2, brush.GradientStops.Count);
            Assert.Equal(128, (int)brush.GradientStops[0].Color.A);
            Assert.Equal(new System.Windows.Thickness(0), v.BorderThickness);
            Assert.Null(v.Effect);
        });
    }
}

[Collection("IslandStore")]
public sealed class IslandStyleSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "island-style-" + Guid.NewGuid().ToString("N"));

    public IslandStyleSettingsTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void AnOlderFile_WithoutTheNewFields_StillLoads_WithDefaultsAndKeepsItsSettings()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(IslandStore.FilePath, "{ \"Enabled\": true, \"Preset\": \"glass\", \"PreferredSourceId\": \"chrome.exe\", \"PositionX\": 0.25 }");
        IslandSettings s = IslandStore.Load();
        Assert.True(s.Enabled);
        Assert.Equal("glass", s.Preset);
        Assert.Equal("chrome.exe", s.PreferredSourceId);
        Assert.Equal(0.25, s.PositionX);
        Assert.False(s.DesktopEnabled);
        Assert.NotNull(IslandGradients.Find(s.GradientKey));
        Assert.True(s.ShowBorder && s.ShowShadow);
    }

    [Fact]
    public void ACustomStyle_IsSaved_RememberedAndReapplied()
    {
        var s = new IslandSettings { GradientKey = IslandGradients.Custom, GradientStart = "#112233", GradientEnd = "#AABBCC", GradientAngle = 45, Opacity = 0.7, CornerRadius = 12, ShowBorder = false, ShowShadow = false };
        s.SavedStyles.Add(s.ToCustomStyle("Mine"));
        Assert.True(IslandStore.Save(s));
        IslandSettings back = IslandStore.Load();
        Assert.Equal("custom", back.GradientKey);
        Assert.Equal("#112233", back.GradientStart);
        IslandCustomStyle saved = Assert.Single(back.SavedStyles);
        Assert.Equal("Mine", saved.Name);

        back.ApplyGradient(IslandGradients.All[0]);
        back.Enabled = true;
        back.PreferredSourceId = "msedge.exe";
        back.ApplyCustomStyle(saved);
        Assert.Equal("#AABBCC", back.GradientEnd);
        Assert.Equal(45, back.GradientAngle);
        Assert.Equal(0.7, back.Opacity);
        Assert.False(back.ShowBorder);
        Assert.True(back.Enabled);
        Assert.Equal("msedge.exe", back.PreferredSourceId); // a style never changes behaviour
    }

    [Fact]
    public void BadColoursAndUnknownGradients_AreRepaired()
    {
        var s = new IslandSettings { GradientKey = "does-not-exist", GradientStart = "red", GradientEnd = "#zzz", GradientAngle = 999 };
        s.SavedStyles.Add(new IslandCustomStyle { Name = "x", Start = "nope", Opacity = 9 });
        s.SavedStyles.Add(new IslandCustomStyle { Name = " " });
        s.Normalize();
        Assert.Equal(IslandGradients.Custom, s.GradientKey);
        Assert.True(ColorMath.TryParse(s.GradientStart, out _));
        Assert.Equal(360, s.GradientAngle);
        Assert.Single(s.SavedStyles);
        Assert.Equal(1.0, s.SavedStyles[0].Opacity);
    }

    [Fact]
    public void ChoosingAPreset_AppliesItsGradient_ButNotTheModesOrPositions()
    {
        var s = new IslandSettings { Enabled = true, DesktopEnabled = true, DesktopX = 0.2, PositionX = 0.3 };
        s.ApplyPreset(IslandPresets.Find("bar"));
        Assert.Equal("sunset", s.GradientKey);
        Assert.True(s.Enabled);
        Assert.True(s.DesktopEnabled);
        Assert.Equal(0.2, s.DesktopX);
        Assert.Equal(0.3, s.PositionX);
    }

    [Fact]
    public void BothModesAreOffByDefault_AndIndependent()
    {
        var s = new IslandSettings();
        Assert.False(s.Enabled);
        Assert.False(s.DesktopEnabled);
        s.DesktopEnabled = true;
        Assert.False(s.Enabled);
        Assert.True(IslandStore.Save(s));
        IslandSettings back = IslandStore.Load();
        Assert.True(back.DesktopEnabled);
        Assert.False(back.Enabled);
    }
}

[Collection("IslandStore")]
public sealed class DesktopModeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "island-desktop-" + Guid.NewGuid().ToString("N"));

    public DesktopModeTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [Fact]
    public void Visibility_StepsAsideForTheScreensaverOrAFullScreenApp()
    {
        var s = new IslandSettings();
        Assert.True(IslandVisibility.Visible(s, true, false, 0, suppressed: false));
        Assert.False(IslandVisibility.Visible(s, true, false, 0, suppressed: true));
    }

    [Fact]
    public void TheDesktopIsland_StartsAndStops_FromTheSettings_WithoutTakingFocusOrBlockingTheDesktop()
    {
        DynamicFixtures.Sta(() =>
        {
            var controller = new DesktopIslandController();
            int changes = 0;
            controller.Changed += () => changes++;
            Assert.False(controller.IsRunning);

            controller.SetEnabled(true);
            try
            {
                Assert.True(controller.IsRunning);
                Assert.True(controller.Window!.IsDesktop);
                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(controller.Window).Handle;
                Assert.NotEqual(IntPtr.Zero, hwnd);
                int ex = GetWindowLong(hwnd, -20);
                Assert.NotEqual(0, ex & 0x08000000); // WS_EX_NOACTIVATE: never takes the keyboard focus
                Assert.NotEqual(0, ex & 0x80);       // WS_EX_TOOLWINDOW: not in the taskbar or Alt-Tab
                Assert.Equal(0, ex & 0x20);          // not WS_EX_TRANSPARENT: it takes clicks on itself...
                Assert.True(controller.Window.Topmost);
                Assert.Equal(System.Windows.SizeToContent.WidthAndHeight, controller.Window.SizeToContent); // ...and covers only the Island, not the desktop
                Assert.True(IslandStore.Load().DesktopEnabled);
            }
            finally
            {
                controller.SetEnabled(false);
            }

            Assert.False(controller.IsRunning);
            Assert.False(IslandStore.Load().DesktopEnabled);
            Assert.True(changes >= 2);
        });
    }

    [Fact]
    public void ClosingTheDesktopIsland_NeverSendsAMediaCommand_AndHasNoKeyboardHandling()
    {
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "IslandWindow.cs"));
        Assert.Contains("_view.HideRequested += () => _hiddenByUser = true;", code);
        Assert.Contains("if (!desktopMode)", code);
        int stop = code.IndexOf("public void Stop()", StringComparison.Ordinal);
        string stopBody = code[stop..code.IndexOf("private void OnDisplayChanged", stop, StringComparison.Ordinal)];
        Assert.DoesNotContain("SendAsync", stopBody);
    }

    [Fact]
    public void TheTrayMenu_AndTheStartup_AreWiredUp()
    {
        string root = MediaSessionServiceTests.SourceRoot();
        Assert.Contains("Dynamic Island on desktop", File.ReadAllText(Path.Combine(root, "TrayManager.cs")));
        string app = File.ReadAllText(Path.Combine(root, "App.xaml.cs"));
        Assert.Contains("DesktopIslandController.Shared.Apply()", app);
        Assert.Contains("DesktopIslandController.Shared.Stop()", app);
        Assert.Contains("OnIslandStartupRequested", File.ReadAllText(Path.Combine(root, "SettingsWindow.xaml.cs")));
    }
}
