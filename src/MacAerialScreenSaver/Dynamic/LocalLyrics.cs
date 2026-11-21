using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// Lyrics the user imported from a local .lrc (or .txt) file for one song. They are copied (as UTF-8) into AeroScape's own folder, keyed by the song, and
/// shown instead of any online result for that song, so a song no online source has can still have lyrics, synchronised when the file has timestamps.
/// Nothing is sent anywhere, and the file is only read when the user picks it.
/// </summary>
internal sealed class LocalLyricsStore
{
    public const long MaxBytes = 512 * 1024;
    public const string SourceName = "Local .lrc file";

    private readonly Func<string> _folder;

    public LocalLyricsStore(Func<string> folder) => _folder = folder;

    public static LocalLyricsStore Shared { get; } = new(() => Path.Combine(IslandStore.DataFolder, "lyrics-local"));

    private string PathFor(string key)
    {
        string hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(_folder(), hash + ".lrc");
    }

    public bool Has(string key) => key.Length > 0 && File.Exists(PathFor(key));

    /// <summary>Reads a file the user picked, checks it holds lyrics, and keeps a copy for this song. Returns false with a message that says why not.</summary>
    public bool Import(string key, string sourcePath, out string message)
    {
        message = "";
        try
        {
            if (key.Length == 0) { message = "Nothing is playing"; return false; }
            var info = new FileInfo(sourcePath);
            if (!info.Exists) { message = "The file was not found"; return false; }
            if (info.Length == 0 || info.Length > MaxBytes) { message = "The file is empty or larger than 512 KB, so it is probably not a lyrics file"; return false; }
            string text = Decode(File.ReadAllBytes(sourcePath));
            if (Read(text, key) is null) { message = "The file has no lyrics text"; return false; }
            Directory.CreateDirectory(_folder());
            File.WriteAllText(PathFor(key), text, new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            message = "The file could not be read";
            return false;
        }
    }

    public LyricsState? TryGet(string key)
    {
        try
        {
            string path = PathFor(key);
            return key.Length > 0 && File.Exists(path) ? Read(File.ReadAllText(path, Encoding.UTF8), key) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public bool Remove(string key)
    {
        try
        {
            string path = PathFor(key);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>UTF-8 (with or without a byte-order mark) or UTF-16 with a mark; anything else is read as Windows Latin text.</summary>
    internal static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>Timestamped lines become synced lyrics; otherwise the text (minus [ar:]/[ti:] tags) is plain lyrics. Null when there is no lyrics text at all.</summary>
    internal static LyricsState? Read(string text, string key)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        IReadOnlyList<LyricLine> synced = LrcParser.Parse(text);
        string plain;
        if (synced.Count > 0)
        {
            plain = string.Join("\n", synced.Select(l => l.Text));
        }
        else
        {
            plain = string.Join("\n", text.Split('\n').Where(l => !Regex.IsMatch(l, @"^\s*\[[A-Za-z]+:[^\]]*\]\s*$")).Select(l => l.TrimEnd())).Trim('\n', ' ');
        }

        if (plain.Trim().Length == 0 && synced.Count == 0) return null;
        return new LyricsState(LyricsStatus.Found, key, synced, plain, "", SourceName, 100);
    }
}

/// <summary>The file picker for "Import .lrc". Kept apart from the store so the store can be tested without any window.</summary>
internal static class LyricsImportDialog
{
    /// <summary>Asks for a file and imports it for this song. Returns true when lyrics were imported.</summary>
    public static bool Pick(MediaSessionInfo track)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a lyrics file for " + track.Title,
            Filter = "Lyrics files (*.lrc;*.txt)|*.lrc;*.txt|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog() != true) return false;
        if (LyricsService.Shared.ImportLocal(track, dialog.FileName, out string message)) return true;
        System.Windows.MessageBox.Show(message, "AeroScape lyrics", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        return false;
    }
}
