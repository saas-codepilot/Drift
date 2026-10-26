using System.IO;
using System.Text;

namespace MacAerialScreenSaver.Trial;

/// <summary>
/// Guesses which video codec a file uses by looking for the codec's tag in the file header.
/// It is only a guess: it cannot see bit depth, HDR, or profile, so a tool such as MediaInfo is the reliable answer.
/// It matters because HEVC, AV1 and 10-bit/HDR files are the usual causes of a washed-out or choppy picture.
/// </summary>
internal static class VideoCodecGuess
{
    private const int ScanBytes = 1024 * 1024;

    private static readonly (string Tag, string Name)[] Tags =
    {
        ("avc1", "H.264 (AVC)"),
        ("avc3", "H.264 (AVC)"),
        ("hvc1", "HEVC (H.265)"),
        ("hev1", "HEVC (H.265)"),
        ("dvh1", "HEVC with Dolby Vision"),
        ("dvhe", "HEVC with Dolby Vision"),
        ("av01", "AV1"),
        ("vp09", "VP9"),
        ("mp4v", "MPEG-4 Part 2"),
        ("V_MPEG4/ISO/AVC", "H.264 (AVC)"),
        ("V_MPEGH/ISO/HEVC", "HEVC (H.265)"),
        ("V_AV1", "AV1"),
        ("V_VP9", "VP9"),
    };

    /// <summary>Reads the start and end of the file and guesses the codec. Returns null if unknown or unreadable.</summary>
    public static string? GuessFromFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            byte[] head = ReadAt(stream, 0);
            byte[]? tail = stream.Length > 2L * ScanBytes ? ReadAt(stream, stream.Length - ScanBytes) : null;

            return Guess(head, tail);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// MP4 and MOV files keep their codec tags in the "moov" box, which is at the start or at the end of the file,
    /// so both ends are searched. The very first box (ftyp) is skipped because it lists compatible brands such as
    /// "avc1" even for files that contain something else.
    /// </summary>
    public static string? Guess(byte[] head, byte[]? tail)
    {
        var found = new List<string>();

        AddMatches(head, SkipFtyp(head), found);
        if (tail is not null)
        {
            AddMatches(tail, 0, found);
        }

        return found.Count == 0 ? null : string.Join(" + ", found);
    }

    private static int SkipFtyp(byte[] data)
    {
        if (data.Length < 8 || data[4] != (byte)'f' || data[5] != (byte)'t' || data[6] != (byte)'y' || data[7] != (byte)'p')
        {
            return 0;
        }

        long size = ((long)data[0] << 24) | ((long)data[1] << 16) | ((long)data[2] << 8) | data[3];
        return (int)Math.Clamp(size, 8, data.Length);
    }

    private static void AddMatches(byte[] data, int start, List<string> found)
    {
        if (start >= data.Length)
        {
            return;
        }

        ReadOnlySpan<byte> span = data.AsSpan(start);

        foreach ((string tag, string name) in Tags)
        {
            if (found.Contains(name))
            {
                continue;
            }

            if (span.IndexOf(Encoding.ASCII.GetBytes(tag)) >= 0)
            {
                found.Add(name);
            }
        }
    }

    private static byte[] ReadAt(FileStream stream, long offset)
    {
        stream.Seek(offset, SeekOrigin.Begin);

        int length = (int)Math.Min(ScanBytes, stream.Length - offset);
        var buffer = new byte[length];

        int read = 0;
        while (read < length)
        {
            int n = stream.Read(buffer, read, length - read);
            if (n <= 0)
            {
                break;
            }

            read += n;
        }

        return read == length ? buffer : buffer[..read];
    }
}
