using System.IO;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class VideoSupportTests : IDisposable
{
    private readonly List<string> _files = new();
    private readonly List<string> _folders = new();

    public void Dispose()
    {
        foreach (string file in _files)
        {
            try { File.Delete(file); } catch (IOException) { }
        }

        foreach (string folder in _folders)
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    private string MakeTempFile(string extension, int length = 16)
    {
        string path = Path.Combine(Path.GetTempPath(), $"mas-test-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, new byte[length]);
        _files.Add(path);
        return path;
    }

    private static SaverSettings SettingsWith(params string[] paths) =>
        new() { VideoPaths = paths.ToList() };

    // ---- extensions ----

    [Theory]
    [InlineData("movie.mp4", true)]
    [InlineData("MOVIE.MP4", true)]
    [InlineData(@"C:\videos\clip.MkV", true)]
    [InlineData("clip.mov", true)]
    [InlineData("clip.wmv", true)]
    [InlineData("clip.avi", true)]
    [InlineData("clip.m4v", true)]
    [InlineData("clip.webm", false)]
    [InlineData("notes.txt", false)]
    [InlineData("noextension", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void HasSupportedExtension_MatchesKnownFormats(string? path, bool expected)
    {
        Assert.Equal(expected, VideoSupport.HasSupportedExtension(path));
    }

    [Fact]
    public void Mp4_IsListedFirst()
    {
        Assert.Equal(".mp4", VideoSupport.SupportedExtensions[0]);
    }

    [Fact]
    public void OpenFileDialogFilter_ListsVideoPatterns()
    {
        string filter = VideoSupport.OpenFileDialogFilter;
        Assert.Contains("*.mp4", filter);
        Assert.Contains("|", filter);
    }

    // ---- Check ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Check_NoPath(string? path)
    {
        Assert.Equal(VideoCheckResult.NoPath, VideoSupport.Check(path));
    }

    [Fact]
    public void Check_UnsupportedExtension_EvenWhenFileExists()
    {
        string path = MakeTempFile(".txt");
        Assert.Equal(VideoCheckResult.UnsupportedExtension, VideoSupport.Check(path));
    }

    [Fact]
    public void Check_MissingFile_IsNotFound()
    {
        Assert.Equal(VideoCheckResult.NotFound, VideoSupport.Check(@"C:\definitely\missing\clip.mp4"));
    }

    [Fact]
    public void Check_EmptyFile()
    {
        string path = MakeTempFile(".mp4", length: 0);
        Assert.Equal(VideoCheckResult.EmptyFile, VideoSupport.Check(path));
    }

    [Fact]
    public void Check_ExistingMp4_IsOk()
    {
        string path = MakeTempFile(".mp4");
        Assert.Equal(VideoCheckResult.Ok, VideoSupport.Check(path));
    }

    [Fact]
    public void Check_FolderNamedLikeAVideo_IsNotFound()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"mas-test-{Guid.NewGuid():N}.mp4");
        Directory.CreateDirectory(folder);
        _folders.Add(folder);

        Assert.Equal(VideoCheckResult.NotFound, VideoSupport.Check(folder));
    }

    [Fact]
    public void Check_PathWithInvalidCharacters_DoesNotThrow()
    {
        VideoCheckResult result = VideoSupport.Check("bad\0name.mp4");
        Assert.Equal(VideoCheckResult.NotFound, result);
    }

    [Fact]
    public void Describe_GivesANonEmptyMessageForEveryResult()
    {
        foreach (VideoCheckResult result in Enum.GetValues<VideoCheckResult>())
        {
            Assert.False(string.IsNullOrWhiteSpace(VideoSupport.Describe(result)), result.ToString());
        }
    }

    [Fact]
    public void Describe_UnsupportedExtension_MentionsMp4()
    {
        Assert.Contains("MP4", VideoSupport.Describe(VideoCheckResult.UnsupportedExtension));
    }

    // ---- Select ----

    [Fact]
    public void Select_EmptyList_ExplainsNothingIsSelected()
    {
        VideoSelection selection = VideoSupport.Select(new SaverSettings());

        Assert.False(selection.IsPlayable);
        Assert.Null(selection.FilePath);
        Assert.Equal(VideoSupport.Describe(VideoCheckResult.NoPath), selection.Problem);
    }

    [Fact]
    public void Select_SkipsUnusableEntriesAndPicksFirstUsable()
    {
        string good = MakeTempFile(".mp4");
        VideoSelection selection = VideoSupport.Select(SettingsWith(@"C:\missing\a.mp4", "notes.txt", good));

        Assert.True(selection.IsPlayable);
        Assert.Equal(good, selection.FilePath);
        Assert.Null(selection.Problem);
    }

    [Fact]
    public void Select_NothingUsable_ReportsFirstProblemWithPath()
    {
        VideoSelection selection = VideoSupport.Select(SettingsWith(@"C:\missing\a.mp4", "notes.txt"));

        Assert.False(selection.IsPlayable);
        Assert.NotNull(selection.Problem);
        Assert.Contains(@"C:\missing\a.mp4", selection.Problem);
    }

    // ---- file size text ----

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(1024L, "1.0 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(5L * 1024 * 1024, "5.0 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3.0 GB")]
    public void FormatFileSize_UsesReadableUnits(long bytes, string expected)
    {
        Assert.Equal(expected, VideoSupport.FormatFileSize(bytes));
    }
}
