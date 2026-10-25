using System.Globalization;
using System.IO;

namespace MacAerialScreenSaver;

/// <summary>Why a chosen video file can or cannot be used.</summary>
internal enum VideoCheckResult
{
    Ok,
    NoPath,
    UnsupportedExtension,
    NotFound,
    EmptyFile,
}

/// <summary>The outcome of picking a video from the settings: either a playable file or a reason why not.</summary>
internal sealed record VideoSelection(string? FilePath, string? Problem)
{
    public bool IsPlayable => FilePath is not null;
}

/// <summary>
/// Checks video files before playback. This only looks at the file name and size.
/// Whether Windows actually has the codec is only known when playback starts,
/// which is why <see cref="MediaErrorText"/> exists.
/// </summary>
internal static class VideoSupport
{
    /// <summary>
    /// Containers that Windows' built-in media stack can usually open.
    /// MP4 with H.264 video and AAC audio is the safest choice.
    /// </summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } =
        new[] { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv" };

    /// <summary>Filter text for the Open File dialog, e.g. "Video files (*.mp4;*.mov)|*.mp4;*.mov".</summary>
    public static string OpenFileDialogFilter
    {
        get
        {
            string patterns = string.Join(";", SupportedExtensions.Select(e => "*" + e));
            return $"Video files ({patterns})|{patterns}";
        }
    }

    public static bool HasSupportedExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string extension = Path.GetExtension(path);
        return SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    public static VideoCheckResult Check(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return VideoCheckResult.NoPath;
        }

        if (!HasSupportedExtension(path))
        {
            return VideoCheckResult.UnsupportedExtension;
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return VideoCheckResult.NotFound;
            }

            return info.Length == 0 ? VideoCheckResult.EmptyFile : VideoCheckResult.Ok;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException
                                       or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // A malformed or inaccessible path is treated the same as a missing file.
            return VideoCheckResult.NotFound;
        }
    }

    /// <summary>Plain-language explanation for the user.</summary>
    public static string Describe(VideoCheckResult result)
    {
        string formats = string.Join(", ", SupportedExtensions.Select(e => e.TrimStart('.').ToUpperInvariant()));

        return result switch
        {
            VideoCheckResult.Ok => "The video file looks usable.",
            VideoCheckResult.NoPath => "No video has been selected.",
            VideoCheckResult.UnsupportedExtension =>
                $"This file type is not supported. Choose one of: {formats}. MP4 with H.264 video works best.",
            VideoCheckResult.NotFound => "The video file was not found. It may have been moved, renamed or deleted.",
            VideoCheckResult.EmptyFile => "The video file is empty.",
            _ => "The video file cannot be used.",
        };
    }

    /// <summary>Picks the first usable video from the settings, or explains why none is usable.</summary>
    public static VideoSelection Select(SaverSettings settings)
    {
        if (settings.VideoPaths.Count == 0)
        {
            return new VideoSelection(null, Describe(VideoCheckResult.NoPath));
        }

        string? problem = null;
        foreach (string path in settings.VideoPaths)
        {
            VideoCheckResult result = Check(path);
            if (result == VideoCheckResult.Ok)
            {
                return new VideoSelection(path, null);
            }

            problem ??= $"{Describe(result)} ({path})";
        }

        return new VideoSelection(null, problem);
    }

    /// <summary>Formats a byte count such as 1536 as "1.5 KB".</summary>
    public static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        string[] units = { "KB", "MB", "GB", "TB" };
        double size = bytes;
        int unit = -1;
        do
        {
            size /= 1024;
            unit++;
        }
        while (size >= 1024 && unit < units.Length - 1);

        return $"{size.ToString("0.0", CultureInfo.InvariantCulture)} {units[unit]}";
    }
}
