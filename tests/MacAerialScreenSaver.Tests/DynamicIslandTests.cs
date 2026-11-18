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

    public double LastLevel { get; private set; }

    public Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position, double level = 0)
    {
        LastLevel = level;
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
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "MediaSessionService.cs"))
            + File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "SessionCommands.cs"));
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
        Assert.Contains("ArtPolicy.DelaySeconds", code);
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

internal sealed class FakeHandle : ISessionHandle
{
    public MediaStatus Status { get; set; } = MediaStatus.Stopped;
    public bool Accept { get; set; } = true;
    public bool SupportsNext { get; set; } = true;
    public bool SupportsSeek { get; set; } = true;
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(200);
    public List<string> Calls { get; } = new();

    // Like a real app: Play is offered when it is not playing, Pause when it is.
    public SessionCaps Caps => new(Status != MediaStatus.Playing, Status == MediaStatus.Playing, SupportsNext, true, SupportsSeek);

    public Task<bool> PlayAsync() => Do("play", MediaStatus.Playing);
    public Task<bool> PauseAsync() => Do("pause", MediaStatus.Paused);
    public Task<bool> ToggleAsync() => Do("toggle", Status == MediaStatus.Playing ? MediaStatus.Paused : MediaStatus.Playing);
    public Task<bool> NextAsync() => Do("next", Status);
    public Task<bool> PreviousAsync() => Do("previous", Status);

    public Task<bool> SeekAsync(TimeSpan position)
    {
        Calls.Add("seek " + position.TotalSeconds);
        return Task.FromResult(Accept);
    }

    private Task<bool> Do(string name, MediaStatus after)
    {
        Calls.Add(name);
        if (Accept) Status = after;
        return Task.FromResult(Accept);
    }
}

public sealed class CommandDispatcherTests
{
    [Fact]
    public async Task PauseWorksAfterPlay_TheReportedBug()
    {
        var h = new FakeHandle { Status = MediaStatus.Stopped };
        Assert.Equal(CommandResult.Sent, await CommandDispatcher.ExecuteAsync(h, MediaCommand.PlayPause, default));
        Assert.Equal(MediaStatus.Playing, h.Status);
        Assert.Equal(CommandResult.Sent, await CommandDispatcher.ExecuteAsync(h, MediaCommand.PlayPause, default));
        Assert.Equal(MediaStatus.Paused, h.Status);
        Assert.Equal(CommandResult.Sent, await CommandDispatcher.ExecuteAsync(h, MediaCommand.PlayPause, default));
        Assert.Equal(new[] { "play", "pause", "play" }, h.Calls);
    }

    [Fact]
    public async Task PlayWorksFromStoppedAndPaused()
    {
        foreach (MediaStatus start in new[] { MediaStatus.Stopped, MediaStatus.Paused })
        {
            var h = new FakeHandle { Status = start };
            await CommandDispatcher.ExecuteAsync(h, MediaCommand.PlayPause, default);
            Assert.Equal(new[] { "play" }, h.Calls);
        }
    }

    [Fact]
    public async Task TheStateIsReadWhenTheButtonIsPressed_NotWhenItWasDrawn()
    {
        var h = new FakeHandle { Status = MediaStatus.Paused };
        // The app starts playing by itself after the Island last looked; the press must then pause, not "play" again.
        h.Status = MediaStatus.Playing;
        await CommandDispatcher.ExecuteAsync(h, MediaCommand.PlayPause, default);
        Assert.Equal(new[] { "pause" }, h.Calls);
    }

    [Fact]
    public async Task AnAppThatDeclines_IsReportedAsRefused_NotAsDone()
    {
        var h = new FakeHandle { Status = MediaStatus.Playing, Accept = false };
        Assert.Equal(CommandResult.Refused, await CommandDispatcher.ExecuteAsync(h, MediaCommand.PlayPause, default));
        Assert.Equal(MediaStatus.Playing, h.Status); // nothing changed, and nothing claims it did
    }

    [Fact]
    public async Task UnsupportedCommands_AreNeverSent()
    {
        var h = new FakeHandle { SupportsNext = false, SupportsSeek = false };
        Assert.Equal(CommandResult.NotSupported, await CommandDispatcher.ExecuteAsync(h, MediaCommand.Next, default));
        Assert.Equal(CommandResult.NotSupported, await CommandDispatcher.ExecuteAsync(h, MediaCommand.Seek, TimeSpan.FromSeconds(5)));
        Assert.Equal(CommandResult.NotSupported, await CommandDispatcher.ExecuteAsync(h, MediaCommand.Skip, TimeSpan.FromSeconds(10)));
        Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData(100, 10, 110)]
    [InlineData(100, -10, 90)]
    [InlineData(195, 10, 200)]
    [InlineData(5, -10, 0)]
    public async Task TenSecondJumps_StartFromTheCurrentPosition_AndStayInsideTheTrack(double from, double delta, double expected)
    {
        var h = new FakeHandle { Status = MediaStatus.Playing, Position = TimeSpan.FromSeconds(from) };
        Assert.Equal(CommandResult.Sent, await CommandDispatcher.ExecuteAsync(h, MediaCommand.Skip, TimeSpan.FromSeconds(delta)));
        Assert.Equal("seek " + expected, Assert.Single(h.Calls));
    }

    [Fact]
    public async Task SeekingWithoutALength_IsNotSupported()
    {
        var h = new FakeHandle { Duration = TimeSpan.Zero };
        Assert.Equal(CommandResult.NotSupported, await CommandDispatcher.ExecuteAsync(h, MediaCommand.Seek, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task AnAbsoluteSeek_GoesWhereTheBarWasClicked()
    {
        var h = new FakeHandle { Status = MediaStatus.Playing };
        await CommandDispatcher.ExecuteAsync(h, MediaCommand.Seek, TimeSpan.FromSeconds(50));
        Assert.Equal("seek 50", Assert.Single(h.Calls));
    }

    [Fact]
    public void TwoSessionsOfOneApp_GetTheirOwnIds_SoACommandCannotReachTheWrongOne()
    {
        Assert.Equal(new[] { "chrome.exe", "chrome.exe#2", "Spotify.exe" }, SessionIds.Make(new[] { "chrome.exe", "chrome.exe", "Spotify.exe" }));
        Assert.Equal(new[] { "a", "b" }, SessionIds.Make(new[] { "a", "b" }));
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "MediaSessionService.cs"));
        Assert.DoesNotContain("SourceAppUserModelId, sessionId", code); // commands go to the listed session object, not to "whichever has this app name"
        Assert.Contains("_live", code);
    }

    [Theory]
    [InlineData(0, false, 2)]
    [InlineData(3, false, 5)]
    [InlineData(8, false, 15)]
    [InlineData(2, true, 30)]
    public void ArtworkRetries_FollowTheSchedule(int tries, bool hasArt, double expected) => Assert.Equal(expected, ArtPolicy.DelaySeconds(tries, hasArt));

    [Fact]
    public void ArtworkRetries_EventuallyStop() => Assert.Null(ArtPolicy.DelaySeconds(16, false));

    [Theory]
    [InlineData("Spotify.exe", "spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "spotify")]
    [InlineData("chrome.exe", "chrome")]
    [InlineData("MSEdge", "msedge")]
    [InlineData("foobar2000.exe", "foobar2000")]
    [InlineData("Some.Vendor.PlayerApp_abc123!App", "app")]
    public void VolumeFindsTheAppsProcess(string id, string expected) => Assert.Equal(expected, Assert.Single(AppProcessNames.For(id)));

    [Fact]
    public void NoProcessNameMeansNoVolumeControl() => Assert.Empty(AppProcessNames.For(""));
}

public sealed class TransportAndVolumeTests
{
    [Fact]
    public async Task SkipAndVolume_AreGatedByWhatTheSessionOffers()
    {
        var backend = new FakeBackend();
        var service = new MediaSessionService(backend);
        MediaSessionInfo noSeekNoVolume = DynamicFixtures.Session(seek: false);
        Assert.Equal(CommandResult.NotSupported, await service.SendAsync(noSeekNoVolume, MediaCommand.Skip, TimeSpan.FromSeconds(10)));
        Assert.Equal(CommandResult.NotSupported, await service.SendAsync(noSeekNoVolume, MediaCommand.Volume, default, 0.5));
        Assert.Empty(backend.Sent);

        MediaSessionInfo full = DynamicFixtures.Session() with { Volume = 0.4 };
        Assert.Equal(CommandResult.Sent, await service.SendAsync(full, MediaCommand.Skip, -TimeSpan.FromSeconds(10)));
        Assert.Equal(CommandResult.Sent, await service.SendAsync(full, MediaCommand.Volume, default, 0.75));
        Assert.Equal(0.75, backend.LastLevel);
        Assert.Equal(MediaCommand.Skip, backend.Sent[0].Command);
    }

    [Fact]
    public void ControlsReportSkipAndVolume()
    {
        IslandControls c = IslandControls.For(DynamicFixtures.Session() with { Volume = 0.5 });
        Assert.True(c.Skip && c.Volume);
        IslandControls none = IslandControls.For(DynamicFixtures.Session(seek: false));
        Assert.False(none.Skip);
        Assert.False(none.Volume);
    }

    [Fact]
    public void TheView_HasBackForwardAndVolume_DisabledWhenUnsupported()
    {
        DynamicFixtures.Sta(() =>
        {
            var log = new List<(MediaCommand, double)>();
            var v = new IslandView(new IslandSettings(), (c, p) => { log.Add((c, p.TotalSeconds)); return Task.CompletedTask; }, _ => { }) { Expanded = true };
            MediaSessionInfo s = DynamicFixtures.Session() with { Volume = 0.3 };
            v.Update(new[] { s }, s, DateTime.UtcNow, false);
            Assert.True(v.BackButton.IsEnabled && v.ForwardButton.IsEnabled);
            Assert.True(v.VolumeEnabled);
            Assert.True(v.VolumeBar.Interactive);
            Assert.Equal(0.3, v.VolumeBar.Fraction, 3);
            v.BackButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            v.ForwardButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(new[] { (MediaCommand.Skip, -10.0), (MediaCommand.Skip, 10.0) }, log);

            MediaSessionInfo limited = DynamicFixtures.Session("vlc.exe", seek: false);
            v.Update(new[] { limited }, limited, DateTime.UtcNow, false);
            Assert.False(v.BackButton.IsEnabled || v.ForwardButton.IsEnabled);
            Assert.False(v.VolumeBar.Interactive);
            Assert.False(v.SeekBar.Interactive);
            Assert.Contains("VLC", v.BackButton.ToolTip as string);
        });
    }

    [Fact]
    public void TheSliders_SendOnlyWhenTheyAreInteractive()
    {
        DynamicFixtures.Sta(() =>
        {
            double? volume = null;
            var v = new IslandView(new IslandSettings(), (_, _) => Task.CompletedTask, _ => { }) { Expanded = true, SendVolume = l => { volume = l; return Task.CompletedTask; } };
            MediaSessionInfo s = DynamicFixtures.Session() with { Volume = 0.2 };
            v.Update(new[] { s }, s, DateTime.UtcNow, false);
            v.VolumeBar.SimulateCommit(0.8);
            Assert.Equal(0.8, volume);
            v.VolumeBar.Show(0.25);
            Assert.Equal(0.25, v.VolumeBar.Fraction, 3);
        });
    }
}

public sealed class IslandLayoutTests
{
    private static readonly string LongTitle = "An extremely long track title that certainly cannot fit on one line of the Island";

    private static IslandView Build(IslandPreset preset, bool expanded, double scale)
    {
        var s = new IslandSettings { Scale = scale };
        s.ApplyPreset(preset);
        s.Scale = scale;
        var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded };
        MediaSessionInfo a = DynamicFixtures.Session("Spotify.exe", LongTitle) with { Volume = 0.5 };
        var list = new[] { a, DynamicFixtures.Session("chrome.exe"), DynamicFixtures.Session("msedge.exe") };
        v.Update(list, a, DateTime.UtcNow, false);
        v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        v.Arrange(new Rect(new Point(0, 0), v.DesiredSize));
        v.UpdateLayout();
        return v;
    }

    private static Rect Bounds(FrameworkElement part, FrameworkElement ancestor) =>
        part.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, part.ActualWidth, part.ActualHeight));

    [Fact]
    public void NothingIsClippedOrOverlapping_InAnyPresetModeOrSize()
    {
        DynamicFixtures.Sta(() =>
        {
            foreach (IslandPreset p in IslandPresets.All)
            {
                foreach (bool expanded in new[] { false, true })
                {
                    foreach (double scale in new[] { 0.6, 1.0, 2.0 })
                    {
                        IslandView v = Build(p, expanded, scale);
                        var host = (FrameworkElement)v.Child;
                        var inside = new Rect(-0.6, -0.6, host.ActualWidth + 1.2, host.ActualHeight + 1.2);
                        var parts = v.Parts().Where(kv => kv.Value.IsDescendantOf(host)).Select(kv => (kv.Key, Rect: Bounds(kv.Value, host))).Where(x => x.Rect.Width > 0 && x.Rect.Height > 0).ToList();
                        string where = $"{p.Key} expanded={expanded} scale={scale}";
                        Assert.True(parts.Count >= (expanded ? 4 : 2), where);
                        foreach ((string key, Rect r) in parts) Assert.True(inside.Contains(r), $"{key} sticks out ({where}): {r} not in {host.ActualWidth}x{host.ActualHeight}");
                        for (int i = 0; i < parts.Count; i++)
                        {
                            for (int j = i + 1; j < parts.Count; j++)
                            {
                                Rect overlap = Rect.Intersect(parts[i].Rect, parts[j].Rect);
                                Assert.True(overlap.IsEmpty || overlap.Width * overlap.Height < 1, $"{parts[i].Key} overlaps {parts[j].Key} ({where})");
                            }
                        }
                    }
                }
            }
        });
    }

    [Fact]
    public void ResizingScalesEverythingTogether()
    {
        DynamicFixtures.Sta(() =>
        {
            foreach (bool expanded in new[] { false, true })
            {
                IslandPreset p = IslandPresets.All[0];
                Size one = Build(p, expanded, 1.0).DesiredSize;
                foreach (double scale in new[] { 0.6, 1.5, 2.0 })
                {
                    Size sized = Build(p, expanded, scale).DesiredSize;
                    Assert.True(Math.Abs(one.Width * scale - sized.Width) <= 1.5, $"width at {scale}");
                    Assert.True(Math.Abs(one.Height * scale - sized.Height) <= 1.5, $"height at {scale}");
                }
            }
        });
    }

    [Fact]
    public void ChangingTheScaleInPlace_ResizesTheSameView()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings { Scale = 1.0 };
            var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = true };
            v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size before = v.DesiredSize;
            s.Scale = 1.5;
            v.ApplyScale();
            v.InvalidateMeasure();
            v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(Math.Abs(before.Width * 1.5 - v.DesiredSize.Width) <= 1.5);
            Assert.NotNull(v.ResizeGrip);
        });
    }

    [Theory]
    [InlineData(1.0, 400, 800, 2.0)]
    [InlineData(1.0, 400, 100, 0.6)]
    [InlineData(1.0, 400, 600, 1.5)]
    [InlineData(1.0, 0, 600, 1.0)]
    [InlineData(1.9, 400, 800, 2.0)]
    public void DraggingTheGrip_ScalesProportionally_WithinTheLimits(double start, double w0, double w1, double expected) =>
        Assert.Equal(expected, IslandResize.ScaleFor(start, w0, w1), 3);

    [Fact]
    public void TheMouseWheel_StepsTheSizeSmoothly()
    {
        Assert.Equal(1.06, IslandResize.Wheel(1.0, 120), 3);
        Assert.True(IslandResize.Wheel(1.0, -120) < 1.0);
        Assert.Equal(IslandSettings.MaxScale, IslandResize.Wheel(1.99, 1200), 3);
        Assert.Equal(IslandSettings.MinScale, IslandResize.Wheel(0.61, -1200), 3);
    }

    [Fact]
    public void TheSizeRange_IsWide_AndNormalized()
    {
        Assert.Equal(0.6, IslandSettings.MinScale);
        Assert.Equal(2.0, IslandSettings.MaxScale);
        var s = new IslandSettings { Scale = 99 };
        s.Normalize();
        Assert.Equal(2.0, s.Scale);
    }
}

[Collection("IslandStore")]
public sealed class IslandPositionAndWindowTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "island-pos-" + Guid.NewGuid().ToString("N"));

    public IslandPositionAndWindowTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rc { public int L, T, R, B; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rc rect);

    [Theory]
    [InlineData(0, 0, 1920, 1080, 300, 80)]
    [InlineData(0, 0, 2560, 1440, 560, 120)]
    [InlineData(1920, 0, 1920, 1080, 700, 200)]
    [InlineData(-1920, 0, 1920, 1080, 270, 60)]
    [InlineData(0, 0, 3840, 2160, 1000, 400)]
    public void TheDefaultPosition_IsCentredAtTheTop_OnAnyMonitor(double mx, double my, double mw, double mh, double w, double h)
    {
        var s = new IslandSettings();
        (double x, double y) = IslandVisibility.Place(new Rect(mx, my, mw, mh), s.PositionX, s.PositionY, w, h);
        Assert.Equal(mx + mw / 2, x + w / 2, 1);
        Assert.InRange(y - my, 0, mh * 0.1);
        (x, y) = IslandVisibility.Place(new Rect(mx, my, mw, mh), s.DesktopX, s.DesktopY, w, h);
        Assert.Equal(mx + mw / 2, x + w / 2, 1);
        Assert.InRange(y - my, 0, mh * 0.1);
    }

    [Fact]
    public void FreshSettings_AndResets_AreCentredAtTheTop()
    {
        var s = new IslandSettings();
        Assert.Equal(0.5, s.PositionX);
        Assert.Equal(0.5, s.DesktopX);
        Assert.InRange(s.PositionY, 0, 0.1);
        Assert.InRange(s.DesktopY, 0, 0.1);
        Assert.Equal(0.5, IslandStore.Load().PositionX); // no file yet: the defaults
    }

    private static Rc RealRect(IslandWindow w, bool desktop)
    {
        w.Show();
        w.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        Assert.True(GetWindowRect(hwnd, out Rc r));
        Assert.True(r.R > r.L && r.B > r.T, desktop ? "desktop window has a size" : "saver window has a size");
        return r;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRealWindow_SitsCentredAtTheTop_OfItsMonitor(bool desktop)
    {
        DynamicFixtures.Sta(() =>
        {
            var monitor = new Rect(0, 0, 1920, 1080);
            var w = new IslandWindow(monitor, new IslandSettings(), new MediaSessionService(new FakeBackend()), desktop);
            try
            {
                Rc r = RealRect(w, desktop);
                double centre = (r.L + r.R) / 2.0;
                Assert.InRange(centre, 960 - 3, 960 + 3);
                Assert.InRange(r.T, 0, 1080 * 0.1);
            }
            finally
            {
                w.Close();
            }
        });
    }

    [Fact]
    public void TheDesktopWindow_IsExactlyTheIslandSized_WithNoShadowRoomAroundIt()
    {
        DynamicFixtures.Sta(() =>
        {
            var desktop = new IslandWindow(new Rect(0, 0, 1920, 1080), new IslandSettings(), new MediaSessionService(new FakeBackend()), true);
            var saver = new IslandWindow(new Rect(0, 0, 1920, 1080), new IslandSettings(), new MediaSessionService(new FakeBackend()), false);
            try
            {
                Assert.Equal(new Thickness(0), desktop.View.Margin);
                Assert.Null(desktop.View.Effect);
                Assert.False(desktop.ShowActivated);
                Assert.True(saver.View.Margin.Left > 0);
            }
            finally
            {
                desktop.Close();
                saver.Close();
            }
        });
    }

    [Fact]
    public void AClickNeverActivatesTheIsland()
    {
        string code = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic", "IslandWindow.cs"));
        Assert.Contains("WmMouseActivate", code);
        Assert.Contains("MaNoActivate", code);
        Assert.Contains("AddHook(WndProc)", code);
    }

    [Fact]
    public void ScreensaverMode_DoesNotDependOnWidgetCleanMode_NorOnDesktopMode()
    {
        Assert.True(IslandHost.ShouldShow(new IslandSettings { Enabled = true, DesktopEnabled = false }));
        Assert.True(IslandHost.ShouldShow(new IslandSettings { Enabled = true, DesktopEnabled = true }));
        Assert.False(IslandHost.ShouldShow(new IslandSettings { Enabled = false, DesktopEnabled = true }));
        foreach (string f in Directory.GetFiles(Path.Combine(MediaSessionServiceTests.SourceRoot(), "Dynamic"), "*.cs"))
        {
            Assert.DoesNotContain("CleanMode", File.ReadAllText(f).Replace("Clean Mode", ""));
        }
    }

    [Fact]
    public void TheDesktopIslandIsOnlySuppressedByTheSaverProcess_NotByTheTrayProcess()
    {
        string app = File.ReadAllText(Path.Combine(MediaSessionServiceTests.SourceRoot(), "App.xaml.cs"));
        const string name = @"Local\MacAerialScreenSaver.Run";
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(app, System.Text.RegularExpressions.Regex.Escape(name)).Count);
        int run = app.IndexOf("private void RunSaver(", StringComparison.Ordinal);
        Assert.True(app.IndexOf(name, StringComparison.Ordinal) > run); // created only inside the saver run
        Assert.Equal(name, DesktopContext.SaverMutexName);
    }

    [Fact]
    public void BothModesCanRunTogether_EachWithItsOwnPosition()
    {
        var s = new IslandSettings { Enabled = true, DesktopEnabled = true };
        s.PositionX = 0.2;
        s.DesktopX = 0.8;
        Assert.True(IslandStore.Save(s));
        IslandSettings back = IslandStore.Load();
        Assert.True(back.Enabled && back.DesktopEnabled);
        Assert.Equal(0.2, back.PositionX);
        Assert.Equal(0.8, back.DesktopX);
    }

    [Fact]
    public void AGradientTheUserPicked_SurvivesChoosingAnotherLayout()
    {
        var s = new IslandSettings();
        s.ApplyGradient(IslandGradients.Find("lava")!, byUser: true);
        s.ApplyPreset(IslandPresets.Find("artwork"));
        Assert.Equal("lava", s.GradientKey);
        Assert.Equal("artwork", s.Preset);

        var untouched = new IslandSettings();
        untouched.ApplyPreset(IslandPresets.Find("artwork"));
        Assert.Equal("ocean", untouched.GradientKey); // not customised yet: the preset brings its own look
    }

    [Fact]
    public void TheMediaTestProbe_IsWiredUp()
    {
        Assert.Equal(LaunchMode.MediaTest, LaunchOptions.Parse(new[] { "/mediatest", "out.txt" }).Mode);
        Assert.Equal("out.txt", LaunchOptions.Parse(new[] { "/mediatest", "out.txt" }).Extra);
    }
}
