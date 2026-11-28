using System.IO;
using System.Text.Json;
using Xunit;

namespace Drift.Tests;

/// <summary>The shared JSON load helper: missing, busy, damaged (moved or copied) and good files behave the same for every store that uses it.</summary>
public class LoadJsonHelperTests
{
    private sealed class Sample
    {
        public int Value { get; set; }
    }

    private static string NewPath()
    {
        string dir = Path.Combine(Path.GetTempPath(), "drift-loadjson-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "sample.json");
    }

    private static Sample Load(string path, bool move) => StoredFile.LoadJson(
        path,
        () => new Sample { Value = -1 },
        text => JsonSerializer.Deserialize<Sample>(text) ?? throw new JsonException("The file is empty."),
        move,
        "busy",
        "damaged");

    [Fact]
    public void Missing_file_gives_fresh_defaults_that_may_be_saved()
    {
        string path = NewPath();
        Sample s = Load(path, move: true);
        Assert.Equal(-1, s.Value);
        Assert.False(StoredFile.IsFromFailedRead(s));
    }

    [Fact]
    public void Good_file_is_read()
    {
        string path = NewPath();
        File.WriteAllText(path, "{\"Value\":7}");
        Assert.Equal(7, Load(path, move: true).Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Damaged_file_gives_defaults_and_a_bad_copy(bool move)
    {
        string path = NewPath();
        File.WriteAllText(path, "{ not json");
        Sample s = Load(path, move);
        Assert.Equal(-1, s.Value);
        Assert.False(StoredFile.IsFromFailedRead(s));
        Assert.True(File.Exists(path + ".bad"));
        Assert.Equal(!move, File.Exists(path));
    }

    [Fact]
    public void Empty_json_null_counts_as_damaged()
    {
        string path = NewPath();
        File.WriteAllText(path, "null");
        Assert.Equal(-1, Load(path, move: true).Value);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void Busy_file_gives_marked_defaults_and_is_left_alone()
    {
        string path = NewPath();
        File.WriteAllText(path, "{\"Value\":7}");
        using var pauses = new RetryPauses();
        using var held = new HeldFile(path);
        Sample s = Load(path, move: true);
        held.Release();
        Assert.Equal(-1, s.Value);
        Assert.True(StoredFile.IsFromFailedRead(s));
        Assert.False(File.Exists(path + ".bad"));
        Assert.Equal("{\"Value\":7}", File.ReadAllText(path));
    }
}
