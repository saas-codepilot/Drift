using System.IO;

namespace MacAerialScreenSaver;

/// <summary>Turns MediaElement failures into messages a person can act on.</summary>
internal static class MediaErrorText
{
    // Windows Media Foundation error codes (HRESULTs).
    private const int CodecNotFound = unchecked((int)0xC00D5212);        // MF_E_TOPO_CODEC_NOT_FOUND
    private const int UnsupportedByteStream = unchecked((int)0xC00D36C4); // MF_E_UNSUPPORTED_BYTESTREAM_TYPE
    private const int InvalidMediaType = unchecked((int)0xC00D36B4);      // MF_E_INVALIDMEDIATYPE

    private const string Hint = "Try an MP4 file with H.264 video and AAC audio.";

    public static string Describe(Exception? error)
    {
        if (error is null)
        {
            return $"The video could not be played. {Hint}";
        }

        if (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return "The video file was not found. It may have been moved or deleted.";
        }

        if (error is UnauthorizedAccessException)
        {
            return "Windows did not allow this app to open the video file. Check the file's permissions.";
        }

        return error.HResult switch
        {
            CodecNotFound => $"Windows does not have the codec needed to play this video. {Hint}",
            UnsupportedByteStream or InvalidMediaType =>
                $"Windows does not recognise this video's format. {Hint}",
            _ => $"The video could not be played. {Hint}",
        };
    }

    /// <summary>Hex error code for the log, e.g. "0xC00D5212".</summary>
    public static string FormatHResult(Exception? error) =>
        error is null ? "none" : $"0x{error.HResult:X8}";
}
