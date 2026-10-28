using MacAerialScreenSaver.Library;
using MacAerialScreenSaver.Playback;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public sealed class PlayerTests
{
    private static List<PlaylistEntry> Entries(int n) =>
        Enumerable.Range(0, n).Select(i => new PlaylistEntry("id" + i, @"C:\v\" + i + ".webm", "T" + i, "", true)).ToList();

    [Fact]
    public void Parser_ReadsEveryMessageType()
    {
        Assert.Equal("standby", Assert.IsType<NeedMessage>(PlayerMessageParser.Parse("""{"type":"need","purpose":"standby"}""")).Purpose);
        Assert.Equal("front", Assert.IsType<NeedMessage>(PlayerMessageParser.Parse("""{"type":"need"}""")).Purpose);
        Assert.Equal("a", Assert.IsType<PlayingMessage>(PlayerMessageParser.Parse("""{"type":"playing","id":"a"}""")).Id);
        var err = Assert.IsType<ItemErrorMessage>(PlayerMessageParser.Parse("""{"type":"itemError","id":"a","code":4,"text":"bad"}"""));
        Assert.Equal(4, err.Code);
        Assert.Equal("bad", err.Text);
        Assert.Equal("mouse-move", Assert.IsType<InputMessage>(PlayerMessageParser.Parse("""{"type":"input","kind":"mouse-move"}""")).Kind);
        Assert.Equal("hi", Assert.IsType<LogMessage>(PlayerMessageParser.Parse("""{"type":"log","text":"hi"}""")).Text);
        Assert.Equal("boom", Assert.IsType<FatalMessage>(PlayerMessageParser.Parse("""{"type":"fatal","text":"boom"}""")).Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"type":"unknown"}""")]
    [InlineData("""{"type":"playing"}""")]
    [InlineData("""{"nothing":1}""")]
    public void Parser_IgnoresDamagedOrUnknownMessages(string? json)
    {
        Assert.Null(PlayerMessageParser.Parse(json));
    }

    [Fact]
    public void Controller_HandsOutVideosInOrder_AndWraps()
    {
        var c = new PlaylistController(Entries(2), shuffle: false);
        Assert.Equal(new[] { "id0", "id1", "id0" }, Enumerable.Range(0, 3).Select(_ => c.NextEntry()!.Id).ToArray());
    }

    [Fact]
    public void Controller_EmptyPlaylist_HasNoNextEntry()
    {
        Assert.Null(new PlaylistController(Entries(0), false).NextEntry());
    }

    [Fact]
    public void Controller_GivesUpOnlyWhenEveryVideoFailsInARow()
    {
        var c = new PlaylistController(Entries(3), false);
        Assert.False(c.ReportError("id0", "x"));
        Assert.False(c.ReportError("id1", "x"));
        Assert.True(c.ReportError("id2", "x"));
        Assert.Equal(3, c.RecentFailures.Count);
        Assert.Contains("T2", c.RecentFailures[2]);
    }

    [Fact]
    public void Controller_ASuccessResetsTheFailureCount()
    {
        var c = new PlaylistController(Entries(3), false);
        c.ReportError("id0", "x");
        c.ReportError("id1", "x");
        c.ReportPlaying("id2");
        Assert.Equal(0, c.ConsecutiveFailures);
        Assert.False(c.ReportError("id0", "x"));
    }

    [Fact]
    public void Controller_SingleVideo_GivesUpAfterTwoFailures()
    {
        var c = new PlaylistController(Entries(1), false);
        Assert.False(c.ReportError("id0", "x"));
        Assert.True(c.ReportError("id0", "x"));
    }

    [Fact]
    public void Page_ContainsTheConfigToken_AndNoUnreplacedPlaceholders()
    {
        string page = PlayerHtml.Page;
        Assert.Contains(PlayerHtml.ConfigToken, page);
        string filled = page.Replace(PlayerHtml.ConfigToken, "{}");
        Assert.DoesNotContain("__", filled.Replace("__proto__", ""));
    }
}
