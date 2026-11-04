using MacAerialScreenSaver;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class LocalLibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aeroscape-local-" + Guid.NewGuid().ToString("N"));

    public LocalLibraryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private string Make(string name, int bytes = 2048)
    {
        string p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, new byte[bytes]);
        return p;
    }

    [Fact]
    public void ExistingMp4_IsReady_AndShowsSize()
    {
        var item = new LocalVideoItem(Make("clip.mp4"));
        Assert.Equal(LocalFileStatus.Ready, item.Status);
        Assert.False(item.IsProblem);
        Assert.Equal("clip.mp4", item.FileName);
        Assert.NotEqual("", item.SizeText);
    }

    [Fact]
    public void MissingFile_IsFlagged_NotCrashing()
    {
        var item = new LocalVideoItem(Path.Combine(_dir, "gone.mp4"));
        Assert.Equal(LocalFileStatus.Missing, item.Status);
        Assert.True(item.IsProblem);
        Assert.Contains("not found", item.StatusText);
        Assert.Equal("", item.SizeText);
    }

    [Fact]
    public void UnsupportedType_IsFlaggedAsUnsupported()
    {
        var item = new LocalVideoItem(Make("notes.txt"));
        Assert.Equal(LocalFileStatus.Unsupported, item.Status);
        Assert.True(item.IsProblem);
    }

    [Fact]
    public void FileDeletedAfterAdding_IsNoticedOnRefresh()
    {
        string path = Make("later.mov");
        var item = new LocalVideoItem(path);
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        File.Delete(path);
        item.Refresh();

        Assert.Equal(LocalFileStatus.Missing, item.Status);
        Assert.Contains(nameof(LocalVideoItem.IsProblem), changed);
    }

    [Fact]
    public void FileRestored_BecomesReadyAgain()
    {
        string path = Make("back.mp4");
        var item = new LocalVideoItem(path);
        File.Delete(path);
        item.Refresh();
        Assert.True(item.IsProblem);
        File.WriteAllBytes(path, new byte[100]);
        item.Refresh();
        Assert.Equal(LocalFileStatus.Ready, item.Status);
    }

    [Fact]
    public void Favourite_FlagIsKept()
    {
        var item = new LocalVideoItem(Make("fav.mp4"), isFavorite: true);
        Assert.True(item.IsFavorite);
        item.IsFavorite = false;
        Assert.False(item.IsFavorite);
    }

    [Fact]
    public void Settings_LocalFavourites_AreCleanedAndDeduplicated()
    {
        var s = new SaverSettings { FavoriteLocalPaths = new List<string> { @"C:\a\x.mp4", "", "  ", @"c:\A\X.MP4", @"D:\b.mov" } };
        s.Normalize();
        Assert.Equal(2, s.FavoriteLocalPaths.Count);
    }

    [Fact]
    public void Settings_LocalFavourites_SurviveSaveAndLoad()
    {
        var s = new SaverSettings { FavoriteLocalPaths = new List<string> { @"D:\clips\one.mp4" } };
        string json = System.Text.Json.JsonSerializer.Serialize(s);
        SaverSettings? back = System.Text.Json.JsonSerializer.Deserialize<SaverSettings>(json);
        Assert.NotNull(back);
        Assert.Equal(@"D:\clips\one.mp4", Assert.Single(back!.FavoriteLocalPaths));
    }

    [Fact]
    public void Playlist_SkipsMissingPersonalFiles_AndReportsThem()
    {
        string good = Make("ok.mp4");
        string gone = Path.Combine(_dir, "deleted.mp4");
        var settings = new SaverSettings { IncludeCustomVideos = true, VideoPaths = new List<string> { good, gone } };
        PlaylistResult result = PlaylistBuilder.Build(settings, new LibraryStore(Path.Combine(_dir, "lib")), CatalogLoader.Load());
        Assert.Contains(result.Entries, e => e.FilePath == good);
        Assert.DoesNotContain(result.Entries, e => e.FilePath == gone);
        Assert.NotEmpty(result.Problems);
    }
}
