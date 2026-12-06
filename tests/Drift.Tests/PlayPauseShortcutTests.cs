using System.Text.Json;
using Drift.Dynamic;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

/// <summary>The global play / pause shortcut: settings, registration text, what a press does to the right song, conflicts and the Studio row.</summary>
[Collection("IslandStore")]
public sealed class PlayPauseShortcutTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public PlayPauseShortcutTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    [Fact]
    public void TheShortcut_IsOnByDefault_AsCtrlAltP_AndDiffersFromTheToggleShortcut()
    {
        var s = new IslandSettings();
        Assert.True(s.PlayPauseShortcutEnabled);
        Assert.Equal("Ctrl+Alt+P", s.PlayPauseShortcut);
        Assert.NotEqual(ShortcutSpec.DefaultText, s.PlayPauseShortcut);
        Assert.Null(PlayPauseShortcuts.Default.Validate());
    }

    [Fact]
    public void OlderFiles_GetTheDefault_AndABadValueIsReplaced()
    {
        var old = JsonSerializer.Deserialize<IslandSettings>("{\"DesktopEnabled\":true}")!;
        old.Normalize();
        Assert.Equal("Ctrl+Alt+P", old.PlayPauseShortcut);
        Assert.True(old.PlayPauseShortcutEnabled);

        var bad = new IslandSettings { PlayPauseShortcut = "P" }; // no Ctrl, Alt or Windows key: it would eat normal typing
        bad.Normalize();
        Assert.Equal("Ctrl+Alt+P", bad.PlayPauseShortcut);
        var junk = new IslandSettings { PlayPauseShortcut = "banana" };
        junk.Normalize();
        Assert.Equal("Ctrl+Alt+P", junk.PlayPauseShortcut);
    }

    [Fact]
    public void AChosenShortcut_IsSaved_AndReadBack()
    {
        var s = new IslandSettings();
        ShortcutResult r = PlayPauseShortcut.Change(s, ShortcutSpec.Parse("Ctrl+Shift+K")!);
        Assert.True(r.Ok);
        Assert.Equal("Ctrl+Shift+K", IslandStore.Load().PlayPauseShortcut);
    }

    [Fact]
    public void TheTwoDriftShortcuts_CannotBeTheSameKey()
    {
        var s = new IslandSettings(); // toggle: Ctrl+Alt+Space, play / pause: Ctrl+Alt+P
        ShortcutResult a = PlayPauseShortcut.Change(s, ShortcutSpec.Default);
        Assert.False(a.Ok);
        Assert.Contains("show", a.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Ctrl+Alt+P", s.PlayPauseShortcut);

        ShortcutResult b = IslandShortcut.Change(s, PlayPauseShortcuts.Default);
        Assert.False(b.Ok);
        Assert.Equal(ShortcutSpec.DefaultText, s.ToggleShortcut);

        s.PlayPauseShortcutEnabled = false; // a switched-off shortcut does not hold the key
        Assert.True(IslandShortcut.Change(s, PlayPauseShortcuts.Default).Ok);
    }

    [Fact]
    public void Registering_SaysWhatTheShortcutDoes_AndTheIslandOneIsUnchanged()
    {
        var native = new FakeHotkeys();
        var manager = new ShortcutManager(native, "plays and pauses the music");
        Assert.Equal("Ctrl+Alt+P plays and pauses the music.", manager.Register(PlayPauseShortcuts.Default).Message);
        Assert.Equal("Ctrl+Alt+Space shows and hides the Island.", new ShortcutManager(new FakeHotkeys()).Register(ShortcutSpec.Default).Message);

        var taken = new FakeHotkeys();
        taken.TakenByOthers.Add("Ctrl+Alt+P");
        ShortcutResult r = new ShortcutManager(taken, "plays and pauses the music").Register(PlayPauseShortcuts.Default);
        Assert.False(r.Ok);
        Assert.Contains("already used by another program", r.Message);
    }

    [Fact]
    public async Task APress_SendsPlayPauseToTheSongTheIslandShows()
    {
        var backend = new FakeBackend { Sessions = { DynamicFixtures.Session("Spotify.exe", "A", MediaStatus.Playing), DynamicFixtures.Session("chrome.exe", "B", MediaStatus.Paused) } };
        var service = new MediaSessionService(backend, TimeSpan.Zero);
        CommandResult r = await PlayPauseShortcut.PressAsync(new IslandSettings(), service);
        Assert.Equal(CommandResult.Sent, r);
        Assert.Equal(("Spotify.exe", MediaCommand.PlayPause), (backend.Sent.Single().Id, backend.Sent.Single().Command)); // the playing one, like the Island
    }

    [Fact]
    public async Task APress_FollowsTheSourceChosenInDynamicStudio()
    {
        var backend = new FakeBackend { Sessions = { DynamicFixtures.Session("Spotify.exe", "A", MediaStatus.Playing), DynamicFixtures.Session("chrome.exe", "B", MediaStatus.Paused) } };
        var service = new MediaSessionService(backend, TimeSpan.Zero);
        CommandResult r = await PlayPauseShortcut.PressAsync(new IslandSettings { PreferredSourceId = "chrome.exe" }, service);
        Assert.Equal(CommandResult.Sent, r);
        Assert.Equal("chrome.exe", backend.Sent.Single().Id);
    }

    [Fact]
    public async Task APress_WithNoPlayerOpen_SendsNothing_AndSaysSo()
    {
        var backend = new FakeBackend();
        CommandResult r = await PlayPauseShortcut.PressAsync(new IslandSettings(), new MediaSessionService(backend, TimeSpan.Zero));
        Assert.Equal(CommandResult.SessionGone, r);
        Assert.Empty(backend.Sent);
    }

    [Fact]
    public async Task APress_WhenWindowsFails_DoesNotThrow()
    {
        var backend = new FakeBackend { Sessions = { DynamicFixtures.Session() }, ThrowOnSend = true };
        CommandResult r = await PlayPauseShortcut.PressAsync(new IslandSettings(), new MediaSessionService(backend, TimeSpan.Zero));
        Assert.NotEqual(CommandResult.Sent, r);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheStudioRow_ShowsTheShortcut_ChangesIt_AndRefusesTheIslandOnesKey()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandSettings shared = DesktopIslandController.Shared.Settings;
            string before = shared.PlayPauseShortcut;
            bool beforeOn = shared.PlayPauseShortcutEnabled;
            try
            {
                shared.PlayPauseShortcut = "Ctrl+Alt+P";
                shared.PlayPauseShortcutEnabled = true;
                var studio = new DynamicStudioView();
                PlayPauseShortcutRow row = Assert.IsType<PlayPauseShortcutRow>(studio.PlayPauseRow);
                row.Reload();
                Assert.Equal("Ctrl+Alt+P", row.ShortcutText);

                Assert.True(row.ApplyForTest(ShortcutSpec.Parse("Ctrl+Alt+K")!).Ok);
                Assert.Equal("Ctrl+Alt+K", row.ShortcutText);
                Assert.Equal("Ctrl+Alt+K", shared.PlayPauseShortcut);

                Assert.False(row.ApplyForTest(IslandShortcut.SpecOf(shared)).Ok);
                Assert.Equal("Ctrl+Alt+K", row.ShortcutText); // unchanged
                Assert.Contains("already", row.NoteText);
            }
            finally
            {
                shared.PlayPauseShortcut = before;
                shared.PlayPauseShortcutEnabled = beforeOn;
            }
        });
    }
}
