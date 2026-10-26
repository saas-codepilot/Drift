using System.IO;
using System.Text;
using MacAerialScreenSaver.Trial;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class VideoCodecGuessTests
{
    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    /// <summary>Builds a pretend MP4 header: an "ftyp" box that lists compatible brands, then other content.</summary>
    private static byte[] Mp4(string brands, string rest)
    {
        byte[] body = Ascii("ftypisom" + brands);
        int size = body.Length + 4;
        var header = new byte[] { 0, 0, (byte)(size >> 8), (byte)size };
        return header.Concat(body).Concat(Ascii(rest)).ToArray();
    }

    [Fact]
    public void H264_IsRecognisedInTheMoovBox()
    {
        byte[] file = Mp4("isomiso2mp41", "....moov....stsd....avc1....avcC....");
        Assert.Equal("H.264 (AVC)", VideoCodecGuess.Guess(file, null));
    }

    [Fact]
    public void Hevc_IsNotMistakenForH264_WhenFtypListsAnAvc1Brand()
    {
        // Some files advertise "avc1" as a compatible brand while the video itself is HEVC.
        byte[] file = Mp4("isomavc1mp41", "....moov....stsd....hvc1....hvcC....");
        Assert.Equal("HEVC (H.265)", VideoCodecGuess.Guess(file, null));
    }

    [Fact]
    public void Av1_IsRecognised()
    {
        byte[] file = Mp4("isomav01", "....moov....av01....av1C....");
        Assert.Equal("AV1", VideoCodecGuess.Guess(file, null));
    }

    [Fact]
    public void MoovAtTheEndOfTheFile_IsFoundInTheTail()
    {
        byte[] head = Mp4("isommp41", "....mdat....................");
        byte[] tail = Ascii("....moov....stsd....hev1....hvcC....");

        Assert.Equal("HEVC (H.265)", VideoCodecGuess.Guess(head, tail));
    }

    [Fact]
    public void DolbyVision_IsReportedAsItsOwnThing()
    {
        byte[] file = Mp4("isomiso6", "....moov....dvh1....dvcC....");
        Assert.Equal("HEVC with Dolby Vision", VideoCodecGuess.Guess(file, null));
    }

    [Fact]
    public void Matroska_TagsAreRecognised()
    {
        byte[] file = Ascii("\u001aE\u00df\u00a3....V_MPEGH/ISO/HEVC....A_AAC....");
        Assert.Equal("HEVC (H.265)", VideoCodecGuess.Guess(file, null));
    }

    [Fact]
    public void UnknownContent_GivesNull()
    {
        Assert.Null(VideoCodecGuess.Guess(Ascii("nothing useful in here at all"), null));
        Assert.Null(VideoCodecGuess.Guess(Array.Empty<byte>(), null));
    }

    [Fact]
    public void ATinyFile_DoesNotCrash()
    {
        Assert.Null(VideoCodecGuess.Guess(new byte[] { 0, 0, 0 }, null));
    }

    [Fact]
    public void GuessFromFile_ReadsARealFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mas-codec-{Guid.NewGuid():N}.mp4");
        try
        {
            File.WriteAllBytes(path, Mp4("isomiso2avc1mp41", "....moov....avc1...."));
            Assert.Equal("H.264 (AVC)", VideoCodecGuess.GuessFromFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void GuessFromFile_MissingFile_GivesNull()
    {
        Assert.Null(VideoCodecGuess.GuessFromFile(@"C:\definitely\missing\clip.mp4"));
    }
}

public class TrialEnvironmentTests
{
    private static readonly DateTime Now = new(2026, 10, 26, 11, 30, 0);

    [Fact]
    public void Describe_ListsMonitorsDpiAndRuntime()
    {
        string text = TrialEnvironment.Describe(
            "Microsoft Windows 10.0.22631",
            "0.3.0",
            ".NET 8.0.10",
            new[] { (0, 0, 1920, 1080), (1920, 0, 2560, 1440) },
            1.5,
            "130.0.2849.56",
            Now);

        Assert.Contains("2026-10-26 11:30", text);
        Assert.Contains("Microsoft Windows 10.0.22631", text);
        Assert.Contains("MacAerialScreenSaver 0.3.0 on .NET 8.0.10", text);
        Assert.Contains("2 - 1920x1080 at (0,0); 2560x1440 at (1920,0)", text);
        Assert.Contains("150% scaling", text);
        Assert.Contains("runtime 130.0.2849.56", text);
    }

    [Fact]
    public void Describe_WithoutWebViewRuntime_SaysSo()
    {
        string text = TrialEnvironment.Describe("Windows", "0.3.0", ".NET 8", Array.Empty<(int, int, int, int)>(), 1.0, null, Now);

        Assert.Contains("not checked yet or not found", text);
        Assert.Contains("0 - unknown", text);
    }

    [Fact]
    public void Describe_AdmitsWhatItCannotRead()
    {
        string text = TrialEnvironment.Describe("Windows", "0.3.0", ".NET 8", Array.Empty<(int, int, int, int)>(), 1.0, null, Now);

        Assert.Contains("refresh rate", text);
        Assert.Contains("HDR", text);
    }
}
