using System.IO;
using System.Windows.Media;
using Drift.Audio;
using Drift.Dynamic;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

/// <summary>The edge glow and the floating visualizer take the colours of the song's artwork even while the Island is hidden.</summary>
public sealed class ArtworkColorFeedTests
{
    private static readonly byte[] ArtA = { 1 }, ArtB = { 2 };
    private static readonly Color RedStart = Color.FromRgb(230, 60, 60), RedEnd = Color.FromRgb(250, 160, 90);
    private static readonly Color BlueStart = Color.FromRgb(60, 90, 230), BlueEnd = Color.FromRgb(90, 200, 250);

    private static ArtworkTheme? ThemeOf(byte[]? art) =>
        art is null ? null
        : art[0] == 1 ? new ArtworkTheme(RedStart, RedEnd, 0, RedStart, RedEnd, false)
        : new ArtworkTheme(BlueStart, BlueEnd, 0, BlueStart, BlueEnd, false);

    private static AudioStudio Studio(Action<AudioStudioSettings>? edit = null)
    {
        var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
        studio.Settings.Edge.Enabled = true;
        edit?.Invoke(studio.Settings);
        return studio;
    }

    private static MediaSessionInfo Song(string id, byte[]? art, MediaStatus status = MediaStatus.Playing) =>
        DynamicFixtures.Session(id, "Song", status) with { Art = art };

    private static async Task<(ArtworkColorFeed Feed, FakeBackend Backend, MediaSessionService Service)> Make(AudioStudio studio, string preferred = "", params MediaSessionInfo[] songs)
    {
        var backend = new FakeBackend { Sessions = songs.ToList() };
        var service = new MediaSessionService(backend, TimeSpan.Zero);
        await service.RefreshAsync();
        return (new ArtworkColorFeed(studio, service, () => preferred, ThemeOf), backend, service);
    }

    [Fact]
    public void ItIsWanted_OnlyWhenAVisualizerThatUsesArtworkColoursIsOn()
    {
        Assert.False(ArtworkColorFeed.Wanted(new AudioStudioSettings())); // everything off, as installed
        Assert.True(ArtworkColorFeed.Wanted(Studio().Settings));
        Assert.True(ArtworkColorFeed.Wanted(Studio(s => { s.Edge.Enabled = false; s.Floating.Enabled = true; }).Settings));
        Assert.True(ArtworkColorFeed.Wanted(Studio(s => { s.Edge.Enabled = false; s.Visualizer.ShowInIsland = true; }).Settings));
        Assert.False(ArtworkColorFeed.Wanted(Studio(s => s.Visualizer.ArtworkColors = false).Settings));
        Assert.False(ArtworkColorFeed.Wanted(Studio(s => s.Visualizer.ColorMode = "rainbow").Settings)); // a colour mode the user picked shows as chosen
    }

    [Fact]
    public async Task TheEdgeGetsTheSongsColours_WithoutAnIslandWindow()
    {
        AudioStudio studio = Studio();
        var (feed, _, _) = await Make(studio, "", Song("Spotify.exe", ArtA));
        Assert.Null(studio.ArtworkStart);

        Assert.True(feed.Update());
        Assert.Equal(RedStart, studio.ArtworkStart);
        Assert.Equal(RedEnd, studio.ArtworkEnd);
        Assert.False(feed.Update()); // nothing changed, nothing to do
    }

    [Fact]
    public async Task TheGlowReallyDrawsInThoseColours()
    {
        AudioStudio studio = Studio();
        var (feed, _, _) = await Make(studio, "", Song("Spotify.exe", ArtA));
        feed.Update();
        VisualizerPalette withArt = VisualizerPalette.Create(studio.Settings.Visualizer, studio.ArtworkStart, studio.ArtworkEnd);
        Assert.Equal(RedStart, withArt.At(0));
        Assert.Equal(RedEnd, withArt.At(1));
        VisualizerPalette plain = VisualizerPalette.Create(studio.Settings.Visualizer);
        Assert.NotEqual(RedStart, plain.At(0));
    }

    [Fact]
    public async Task ItFollowsTheSourceChosenInDynamicStudio_AndOtherwiseWhatIsPlaying()
    {
        AudioStudio studio = Studio();
        MediaSessionInfo playing = Song("Spotify.exe", ArtA), paused = Song("chrome.exe", ArtB, MediaStatus.Paused);

        var (auto, _, _) = await Make(studio, "", playing, paused);
        auto.Update();
        Assert.Equal(RedStart, studio.ArtworkStart); // what is playing, like the Island

        AudioStudio studio2 = Studio();
        var (chosen, _, _) = await Make(studio2, "chrome.exe", playing, paused);
        chosen.Update();
        Assert.Equal(BlueStart, studio2.ArtworkStart);
    }

    [Fact]
    public async Task ANewSong_ChangesTheColours_AndNoSongOrNoPicture_ReturnsToTheDefaults()
    {
        AudioStudio studio = Studio();
        var (feed, backend, service) = await Make(studio, "", Song("Spotify.exe", ArtA));
        feed.Update();
        Assert.Equal(RedStart, studio.ArtworkStart);

        backend.Sessions = new() { Song("Spotify.exe", ArtB) };
        await service.RefreshAsync();
        Assert.True(feed.Update());
        Assert.Equal(BlueStart, studio.ArtworkStart);

        backend.Sessions = new() { Song("Spotify.exe", null) }; // a track with no picture
        await service.RefreshAsync();
        Assert.True(feed.Update());
        Assert.Null(studio.ArtworkStart);
        Assert.Null(studio.ArtworkEnd);

        backend.Sessions = new() { Song("Spotify.exe", ArtA) };
        await service.RefreshAsync();
        feed.Update();
        backend.Sessions = new(); // the player closed
        await service.RefreshAsync();
        Assert.True(feed.Update());
        Assert.Null(studio.ArtworkStart);
    }

    [Fact]
    public async Task WithNothingToColour_ItLeavesEverythingAlone()
    {
        Color keep = Color.FromRgb(1, 2, 3);
        AudioStudio studio = Studio(s => s.Edge.Enabled = false); // no visualizer is on
        studio.SetArtwork(keep, keep);
        var (feed, _, _) = await Make(studio, "", Song("Spotify.exe", ArtA));
        Assert.False(feed.Update());
        Assert.Equal(keep, studio.ArtworkStart); // the Island's own colours are not overwritten
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void StartingAndStopping_IsSafeToRepeat()
    {
        DynamicFixtures.Sta(() =>
        {
            var feed = new ArtworkColorFeed(Studio(), new MediaSessionService(new FakeBackend()), () => "", ThemeOf);
            Assert.False(feed.Running);
            feed.Start();
            feed.Start();
            Assert.True(feed.Running);
            feed.Stop();
            feed.Stop();
            Assert.False(feed.Running);
        });
    }
}
