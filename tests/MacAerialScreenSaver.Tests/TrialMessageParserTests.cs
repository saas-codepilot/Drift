using MacAerialScreenSaver.Trial;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class TrialMessageParserTests
{
    [Fact]
    public void FramesMessage_IsParsed()
    {
        const string json = """
            {"type":"frames","samples":[[0,1000.5],[0.0333,1033.8]],"w":1920,"h":1080,"dur":30.5,"total":120,"dropped":2}
            """;

        var message = Assert.IsType<FramesMessage>(TrialMessageParser.Parse(json));

        Assert.Equal(2, message.Samples.Count);
        Assert.Equal(0.0333, message.Samples[1].MediaTimeSeconds, 4);
        Assert.Equal(1033.8, message.Samples[1].PresentTimeMs, 1);
        Assert.Equal(1920, message.Width);
        Assert.Equal(1080, message.Height);
        Assert.Equal(30.5, message.DurationSeconds);
        Assert.Equal(120, message.TotalFrames);
        Assert.Equal(2, message.DroppedFrames);
    }

    [Fact]
    public void FramesMessage_WithUnknownDurationAndCounters_UsesNulls()
    {
        const string json = """{"type":"frames","samples":[],"w":0,"h":0,"dur":null}""";

        var message = Assert.IsType<FramesMessage>(TrialMessageParser.Parse(json));

        Assert.Empty(message.Samples);
        Assert.Null(message.DurationSeconds);
        Assert.Null(message.TotalFrames);
        Assert.Null(message.DroppedFrames);
    }

    [Fact]
    public void FirstFrameMessage_IsParsed()
    {
        var message = Assert.IsType<FirstFrameMessage>(TrialMessageParser.Parse("""{"type":"first","ms":412.7}"""));
        Assert.Equal(412.7, message.Ms, 1);
    }

    [Fact]
    public void FirstFrameMessage_WithoutNumber_IsRejected()
    {
        Assert.Null(TrialMessageParser.Parse("""{"type":"first"}"""));
    }

    [Fact]
    public void VideoError_GetsAPlainLanguageExplanation()
    {
        var message = Assert.IsType<VideoErrorMessage>(TrialMessageParser.Parse("""{"type":"error","code":4}"""));

        Assert.Equal(4, message.Code);
        Assert.Contains("not supported", message.Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(99)]
    public void EveryErrorCode_HasText(int code)
    {
        Assert.False(string.IsNullOrWhiteSpace(TrialMessageParser.DescribeVideoError(code)));
    }

    [Fact]
    public void CapsMessage_IsParsed()
    {
        const string json = """
            {"type":"caps","items":[
              {"name":"H.264","supported":true,"smooth":true,"efficient":true},
              {"name":"AV1","error":"nope"}]}
            """;

        var message = Assert.IsType<CapsMessage>(TrialMessageParser.Parse(json));

        Assert.Equal(2, message.Items.Count);
        Assert.Equal("H.264", message.Items[0].Name);
        Assert.True(message.Items[0].PowerEfficient);
        Assert.Equal("nope", message.Items[1].Error);
        Assert.False(message.Items[1].Supported);
    }

    [Fact]
    public void NullPair_BecomesASeekMarker()
    {
        const string json = """{"type":"frames","samples":[[0,10],[null,null],[5,20]],"w":1,"h":1,"dur":null}""";

        var message = Assert.IsType<FramesMessage>(TrialMessageParser.Parse(json));

        Assert.Equal(3, message.Samples.Count);
        Assert.True(double.IsNaN(message.Samples[1].MediaTimeSeconds));
        Assert.Equal(5.0, message.Samples[2].MediaTimeSeconds);
    }

    [Fact]
    public void ErrorDetail_IsAppendedToTheExplanation()
    {
        var message = Assert.IsType<VideoErrorMessage>(
            TrialMessageParser.Parse("""{"type":"error","code":0,"detail":"NotAllowedError"}"""));

        Assert.Contains("NotAllowedError", message.Text);
    }

    [Fact]
    public void KeyMessage_IsParsed()
    {
        var message = Assert.IsType<KeyMessage>(TrialMessageParser.Parse("""{"type":"key","key":"F11"}"""));
        Assert.Equal("F11", message.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    [InlineData("""{"no":"type"}""")]
    [InlineData("""{"type":"mystery"}""")]
    [InlineData("""{"type":7}""")]
    public void Garbage_ReturnsNullAndNeverThrows(string? json)
    {
        Assert.Null(TrialMessageParser.Parse(json));
    }

    [Fact]
    public void WrongFieldTypes_ReturnNullInsteadOfThrowing()
    {
        Assert.Null(TrialMessageParser.Parse("""{"type":"frames","samples":[["a","b"]]}"""));
    }
}
