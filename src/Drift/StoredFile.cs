using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace Drift;

/// <summary>What happened when one of Drift's small data files was read.</summary>
internal enum StoredFileState
{
    /// <summary>There is no file: starting from the defaults is correct, and saving them is safe.</summary>
    Missing,

    /// <summary>The file was read. Its text may still turn out to be damaged JSON, which the caller decides.</summary>
    Read,

    /// <summary>The file is there but could not be read, even after a few tries (in use by another program or process, or access denied).</summary>
    Unreadable,
}

internal sealed record StoredFileRead(StoredFileState State, string Text, Exception? Error);

/// <summary>
/// Reads the JSON files that hold the user's settings, favourites, widgets and library, and keeps a failed read from costing the user that data.
/// A file that is only busy for a moment (the screen saver and the settings window both use it, an antivirus is scanning it) is read again a few
/// times before giving up. If it still cannot be read, the caller works with defaults, but those defaults are marked: saving them is refused while
/// the real file is still there, so they can never replace it (<see cref="MarkUnreadable{T}"/> and <see cref="MaySave"/>).
/// Only text that was read and could not be understood counts as damaged; that file is moved or copied aside (<see cref="KeepDamagedCopy"/>).
/// </summary>
internal static class StoredFile
{
    private static readonly ConditionalWeakTable<object, string> FromFailedRead = new();

    /// <summary>How many times a busy file is tried in total.</summary>
    internal const int Attempts = 5;

    [ThreadStatic]
    private static Action<int>? t_pauseOverride;

    /// <summary>
    /// For tests, on the calling thread only: replaces the wait between tries (milliseconds), so a test does not sleep or can free the file
    /// between tries. Null restores the normal wait. Reads are synchronous, so the override never reaches another test's thread.
    /// </summary>
    internal static Action<int>? PauseOverrideForThisThread
    {
        get => t_pauseOverride;
        set => t_pauseOverride = value;
    }

    private static void Pause(int ms)
    {
        if (t_pauseOverride is { } pause) pause(ms);
        else Thread.Sleep(ms);
    }

    /// <summary>The pause before try number <paramref name="attempt"/> (1-based retries): 50, 100, 200, 400 ms.</summary>
    internal static int DelayBefore(int attempt) => Math.Min(400, 25 << Math.Clamp(attempt, 1, 5));

    public static StoredFileRead Read(string path)
    {
        bool seen = false;
        Exception? last = null;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            if (attempt > 0) Pause(DelayBefore(attempt));
            try
            {
                if (!File.Exists(path))
                {
                    // Never there: a first start. Gone after it was seen: probably being replaced right now, so look again.
                    if (!seen) return new StoredFileRead(StoredFileState.Missing, "", null);
                    last ??= new FileNotFoundException("The file disappeared while it was being read.", path);
                    continue;
                }

                seen = true;
                // Share everything: our read must not be the reason another process's save (write, then replace) fails.
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return new StoredFileRead(StoredFileState.Read, reader.ReadToEnd(), null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                seen = true;
                last = ex;
            }
        }

        return new StoredFileRead(StoredFileState.Unreadable, "", last);
    }

    /// <summary>
    /// Loads a JSON settings file the way every Drift store does. A missing file gives <paramref name="create"/>(); a busy or locked one is left alone and
    /// gives defaults that are marked so they are never saved over it; a damaged one is kept as .bad (moved or copied, see <paramref name="moveDamaged"/>)
    /// and gives defaults. <paramref name="parse"/> turns the text into the value (it throws JsonException for a file that holds nothing).
    /// </summary>
    public static T LoadJson<T>(string path, Func<T> create, Func<string, T> parse, bool moveDamaged, string unreadableMessage, string damagedMessage) where T : class
    {
        StoredFileRead read = Read(path);
        if (read.State == StoredFileState.Missing) return create();
        if (read.State == StoredFileState.Unreadable)
        {
            AppLog.Error(unreadableMessage, read.Error);
            return MarkUnreadable(create(), path);
        }

        try
        {
            return parse(read.Text);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            AppLog.Error(damagedMessage, ex);
            KeepDamagedCopy(path, moveDamaged); // best effort: the damaged copy is only for support
            return create();
        }
    }

    /// <summary>Marks defaults that stand in for a file that could not be read. They must never be saved over that file.</summary>
    public static T MarkUnreadable<T>(T value, string path) where T : class
    {
        FromFailedRead.AddOrUpdate(value, path);
        return value;
    }

    /// <summary>True when this object came from a failed read (it holds defaults, not the user's data).</summary>
    public static bool IsFromFailedRead(object value) => FromFailedRead.TryGetValue(value, out _);

    /// <summary>
    /// True when <paramref name="value"/> may be written to <paramref name="path"/>. An object that came from a failed read may only be saved when the
    /// file has gone meanwhile (then there is nothing to lose); while the file is there it holds the user's real data and is left untouched.
    /// </summary>
    public static bool MaySave(object value, string path, string what)
    {
        if (!FromFailedRead.TryGetValue(value, out _)) return true;
        if (Read(path).State == StoredFileState.Missing)
        {
            FromFailedRead.Remove(value);
            return true;
        }

        AppLog.Error($"Not saving {what}: it could not be read when Drift loaded it, so what is in memory is only the defaults. The file on disk is kept as it is; restart Drift to use it.");
        return false;
    }

    /// <summary>
    /// Keeps a damaged file for support as <c>name.bad</c> (moved, or copied when <paramref name="move"/> is false). An earlier .bad copy is not
    /// overwritten: it is renamed with the time first, so a second problem never destroys the first copy.
    /// </summary>
    public static void KeepDamagedCopy(string path, bool move)
    {
        try
        {
            string bad = path + ".bad";
            if (File.Exists(bad)) File.Move(bad, bad + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture), overwrite: false);
            if (move) File.Move(path, bad, overwrite: true);
            else File.Copy(path, bad, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not keep a copy of the damaged file " + Path.GetFileName(path), ex);
        }
    }
}
