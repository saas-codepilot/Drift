using MacAerialScreenSaver.Library;
using MacAerialScreenSaver.Playback;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public class QualityTests
{
    [Theory]
    [InlineData(3840, 2160, "4K")]
    [InlineData(4096, 2160, "4K")]
    [InlineData(3840, 1920, "4K")]
    [InlineData(1920, 1080, "1080p")]
    [InlineData(1916, 1080, "1080p")]
    [InlineData(1280, 720, "720p")]
    [InlineData(960, 540, "Low resolution")]
    [InlineData(568, 320, "Low resolution")]
    [InlineData(0, 0, "")]
    public void Label_IsJudgedFromRealPixels(int w, int h, string expected)
    {
        Assert.Equal(expected, ResolvedVideo.QualityOf(w, h));
    }

    [Fact]
    public void PortraitVideo_IsNotCalledSD_AndGetsANote()
    {
        Assert.Equal("4K", ResolvedVideo.QualityOf(2160, 3840));
        Assert.Contains("Portrait", ResolvedVideo.QualityNoteOf(2160, 3840));
    }

    [Fact]
    public void LowResolution_IsNeverRelabelledAsHd_AndTheNoteSaysSo()
    {
        string note = ResolvedVideo.QualityNoteOf(960, 540);
        Assert.Contains("960x540", note);
        Assert.Contains("not enlarged", note);
        Assert.Equal("", ResolvedVideo.QualityNoteOf(1920, 1080));
        Assert.Equal("", ResolvedVideo.QualityNoteOf(0, 0));
    }

    [Fact]
    public void PlayingMessage_CarriesTheDecodedSize()
    {
        var m = Assert.IsType<PlayingMessage>(PlayerMessageParser.Parse("{\"type\":\"playing\",\"id\":\"a\",\"w\":3840,\"h\":2160}"));
        Assert.Equal(3840, m.Width);
        Assert.Equal(2160, m.Height);
        var old = Assert.IsType<PlayingMessage>(PlayerMessageParser.Parse("{\"type\":\"playing\",\"id\":\"a\"}"));
        Assert.Equal(0, old.Width);
    }
}
