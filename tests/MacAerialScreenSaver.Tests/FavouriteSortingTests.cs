using System.Net.Http;
using System.Windows.Controls;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Favourites;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests;

internal sealed class FakeTags : ITagSource
{
    public Func<string, string, IReadOnlyList<string>> Handler { get; set; } = (_, _) => Array.Empty<string>();
    public bool Fail;

    public Task<IReadOnlyList<string>> TagsAsync(string title, string artist, CancellationToken cancellationToken) =>
        Fail ? throw new HttpRequestException("offline") : Task.FromResult(Handler(title, artist));
}

public class SongClassifierTests
{
    [Theory]
    [InlineData("Judai - tanha dil, aansu aur dard", "sad")]
    [InlineData("Tere ishq mein - pyar mohabbat", "romantic")]
    [InlineData("Naat Sharif - Ya Ali Mola", "devotional")]
    [InlineData("Bhangra dance party remix", "party")]
    [InlineData("lofi chill beats to relax", "chill")]
    [InlineData("Happy smile summer feel good", "happy")]
    [InlineData("workout gym hype", "energetic")]
    [InlineData("Paar chanaa de", "other")]
    public void TheMood_IsGuessedFromTheWords(string text, string mood) => Assert.Equal(mood, SongClassifier.FromText(text).Mood);

    [Theory]
    [InlineData("درد اور جدائی", "sad")]
    [InlineData("इश्क़ और प्यार", "romantic")]
    public void UrduAndHindiScript_IsUnderstood(string text, string mood) => Assert.Equal(mood, SongClassifier.FromText(text).Mood);

    [Fact]
    public void WholeWordsOnly_AndTheMostMatchesWin()
    {
        Assert.Equal("other", SongClassifier.FromText("Programming a rocket").Mood); // "ram" is not in "programming", "rock" is not in "rocket"
        Assert.Equal("sad", SongClassifier.FromText("love", "dard gham judai rona").Mood);
        Assert.Equal("other", SongClassifier.FromText("", null).Mood);
    }

    [Fact]
    public void TheGenre_IsReadFromTags()
    {
        Assert.Equal("Qawwali", SongClassifier.FromText("qawwali sufi").Genre);
        Assert.Equal("Hip hop", SongClassifier.FromText("hip-hop rap").Genre);
        Assert.Equal("Pop", SongClassifier.FromText("pop").Genre);
        Assert.Equal("", SongClassifier.FromText("zzz").Genre);
    }

    [Fact]
    public void MusicBrainz_AnswersAreParsed_AndOnlyAStrictMatchIsTrusted()
    {
        const string json = "{\"recordings\":[{\"title\":\"Midnight Drive\",\"artist-credit\":[{\"name\":\"Someone\",\"artist\":{\"id\":\"abc-123\"}}],\"tags\":[{\"name\":\"sad\",\"count\":3},{\"name\":\"pop\",\"count\":9}]},"
            + "{\"title\":\"Other\",\"artist-credit\":[{\"name\":\"Nobody\",\"artist\":{\"id\":\"zzz\"}}],\"tags\":[{\"name\":\"metal\",\"count\":1}]}]}";
        var (tags, id) = MusicBrainzTagSource.ParseRecording(json, new TrackQuery("Midnight Drive", "Someone", "", 0));
        Assert.Equal(new[] { "pop", "sad" }, tags);
        Assert.Equal("abc-123", id);
        var (none, noId) = MusicBrainzTagSource.ParseRecording(json, new TrackQuery("A Different Song", "Somebody Else", "", 0));
        Assert.Empty(none);
        Assert.Equal("", noId);
        Assert.Empty(MusicBrainzTagSource.ParseRecording("garbage", new TrackQuery("x", "y", "", 0)).Tags);
        Assert.Equal(new[] { "rock", "indie" }, MusicBrainzTagSource.ParseTags("{\"genres\":[{\"name\":\"rock\",\"count\":5}],\"tags\":[{\"name\":\"indie\",\"count\":2}]}"));
        Assert.Empty(MusicBrainzTagSource.ParseTags("nope"));
    }

    [Fact]
    public async Task MusicBrainz_IsAskedForTheRecordingThenTheArtist()
    {
        var http = new FakeHttp();
        http.Respond = uri => uri.AbsolutePath.Contains("/recording/")
            ? FakeHttp.Json("{\"recordings\":[{\"title\":\"Midnight Drive\",\"artist-credit\":[{\"name\":\"Someone\",\"artist\":{\"id\":\"abc\"}}],\"tags\":[]}]}")
            : FakeHttp.Json("{\"genres\":[{\"name\":\"bollywood\",\"count\":4}],\"tags\":[{\"name\":\"romantic\",\"count\":2}]}");
        var src = new MusicBrainzTagSource(new HttpClient(http), TimeSpan.Zero);
        IReadOnlyList<string> tags = await src.TagsAsync("Midnight Drive", "Someone", CancellationToken.None);
        Assert.Equal(new[] { "bollywood", "romantic" }, tags);
        Assert.Equal(2, http.Requests.Count);
    }
}

public class FavouriteSortingServiceTests
{
    private static (FavouriteService Svc, FakeTags Tags) Make()
    {
        string dir = FavFixtures.TempFolder();
        var store = new FavouriteStore(Path.Combine(dir, "favourites.json"));
        store.Settings.AutoDownload = false;
        var tags = new FakeTags();
        return (new FavouriteService(store, Array.Empty<IFreeCopySource>(), new FavouriteDownloader(new HttpClient(new FakeHttp())), tags), tags);
    }

    [Fact]
    public async Task ASong_IsSortedAtOnce_FromItsWordsAndLyrics_ThenRefinedByOnlineTags()
    {
        var (svc, tags) = Make();
        tags.Handler = (_, _) => new[] { "bollywood", "romantic" };
        svc.Toggle(FavFixtures.Song("Midnight Drive", "Someone"), lyrics: "judai dard tanha");
        await svc.WhenIdleAsync();
        FavouriteEntry e = svc.Store.Items.Single();
        Assert.Equal("auto", e.SortedBy);
        Assert.Equal("Bollywood", e.Genre);
        Assert.Contains(e.Mood, new[] { "sad", "romantic" });
    }

    [Fact]
    public async Task WithoutAnyHint_ASongIsUnsorted_AndANetworkFailureChangesNothing()
    {
        var (svc, tags) = Make();
        tags.Fail = true;
        svc.Toggle(FavFixtures.Song("Paar chanaa de", "AWK"));
        await svc.WhenIdleAsync();
        FavouriteEntry e = svc.Store.Items.Single();
        Assert.Equal("other", e.Mood);
        Assert.Equal("", e.Genre);
    }

    [Fact]
    public async Task AChoiceByTheUser_IsNeverOverwritten()
    {
        var (svc, tags) = Make();
        tags.Handler = (_, _) => new[] { "metal", "party" };
        svc.Toggle(FavFixtures.Song());
        await svc.WhenIdleAsync();
        string id = svc.Store.Items.Single().Id;
        svc.SetMood(id, "sad");
        svc.SetGenre(id, "Jazz");
        svc.Resort(id);
        await svc.WhenIdleAsync();
        FavouriteEntry e = svc.Store.Items.Single();
        Assert.Equal("sad", e.Mood);
        Assert.Equal("Jazz", e.Genre);
        Assert.Equal("you", e.SortedBy);
    }

    [Fact]
    public void BadMoodKeys_FallBackToUnsorted_AndTheSortingIsSaved()
    {
        Assert.Equal("other", FavouriteMoods.Normalize("nonsense"));
        Assert.Equal("sad", FavouriteMoods.Normalize("sad"));
        var (svc, _) = Make();
        svc.Toggle(FavFixtures.Song());
        string id = svc.Store.Items.Single().Id;
        svc.SetMood(id, "nonsense");
        Assert.Equal("other", svc.Store.Items.Single().Mood);
        svc.SetMood(id, "romantic");
        svc.SetGenre(id, "Pop");
        FavouriteEntry back = new FavouriteStore(svc.Store.FilePath).Items.Single();
        Assert.Equal("romantic", back.Mood);
        Assert.Equal("Pop", back.Genre);
    }
}

public class FavouriteTabsTests
{
    [Fact]
    public void TheTabs_FilterTheListByMood_AndByGenre()
    {
        DynamicFixtures.Sta(() =>
        {
            string dir = FavFixtures.TempFolder();
            var store = new FavouriteStore(Path.Combine(dir, "favourites.json"));
            store.Settings.AutoDownload = false;
            var svc = new FavouriteService(store, Array.Empty<IFreeCopySource>(), new FavouriteDownloader(new HttpClient(new FakeHttp())));
            svc.Toggle(FavFixtures.Song("Judai", "A"));
            svc.Toggle(FavFixtures.Song("Pyar", "B"));
            svc.Toggle(FavFixtures.Song("Plain", "C"));
            foreach (FavouriteEntry e in store.Items)
            {
                if (e.Title == "Judai") { svc.SetMood(e.Id, "sad"); svc.SetGenre(e.Id, "Ghazal"); }
                if (e.Title == "Pyar") { svc.SetMood(e.Id, "romantic"); svc.SetGenre(e.Id, "Pop"); }
            }

            var view = new FavouritesView(svc);
            view.Measure(new System.Windows.Size(1000, 900));
            view.Arrange(new System.Windows.Rect(0, 0, 1000, 900));
            Assert.Equal(3, view.RowCount);
            Assert.Equal(new[] { "All (3)", "Sad (1)", "Romantic (1)", "Happy", "Party", "Chill", "Energetic", "Devotional", "Unsorted (1)" }, view.TabHeaders);
            view.SelectMood("sad");
            Assert.Equal(1, view.RowCount);
            view.SelectMood("romantic");
            Assert.Equal(1, view.RowCount);
            view.SelectMood("");
            view.SelectGenre("Pop");
            Assert.Equal(1, view.RowCount);
            view.SelectGenre("");
            Assert.Equal(3, view.RowCount);
        });
    }
}
