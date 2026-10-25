using System.IO;
using System.Runtime.InteropServices;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class MediaErrorTextTests
{
    [Fact]
    public void NullError_StillGivesHelpfulText()
    {
        string text = MediaErrorText.Describe(null);
        Assert.Contains("H.264", text);
    }

    [Fact]
    public void FileNotFound_SaysTheFileIsMissing()
    {
        string text = MediaErrorText.Describe(new FileNotFoundException("gone"));
        Assert.Contains("not found", text);
    }

    [Fact]
    public void AccessDenied_MentionsPermissions()
    {
        string text = MediaErrorText.Describe(new UnauthorizedAccessException());
        Assert.Contains("permission", text);
    }

    [Fact]
    public void CodecNotFound_MentionsCodec()
    {
        var error = new COMException("codec", unchecked((int)0xC00D5212));
        Assert.Contains("codec", MediaErrorText.Describe(error));
    }

    [Theory]
    [InlineData(unchecked((int)0xC00D36C4))]
    [InlineData(unchecked((int)0xC00D36B4))]
    public void UnrecognisedFormat_MentionsFormat(int hresult)
    {
        var error = new COMException("format", hresult);
        Assert.Contains("format", MediaErrorText.Describe(error));
    }

    [Fact]
    public void UnknownError_FallsBackToGenericAdvice()
    {
        var error = new COMException("mystery", unchecked((int)0x80004005));
        string text = MediaErrorText.Describe(error);
        Assert.Contains("could not be played", text);
        Assert.Contains("MP4", text);
    }

    [Fact]
    public void FormatHResult_ShowsEightHexDigits()
    {
        var error = new COMException("x", unchecked((int)0xC00D5212));
        Assert.Equal("0xC00D5212", MediaErrorText.FormatHResult(error));
        Assert.Equal("none", MediaErrorText.FormatHResult(null));
    }
}
