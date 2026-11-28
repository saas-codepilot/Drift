using System.IO;
using System.Text;
using System.Threading;

namespace Drift;

/// <summary>
/// Tiny file logger. A screen saver has no console, so errors go to
/// %AppData%\Drift\app.log. Logging must never throw.
/// When app.log passes <see cref="MaxBytes"/> it becomes app.1.log (replacing the previous one) and a new app.log starts, so what led up to a problem
/// is still there. Lines come from many threads and from two processes at once (the settings window and the screen saver): each line is written
/// whole, one writer at a time.
/// </summary>
internal static class AppLog
{
    internal const long MaxBytes = 512 * 1024;

    private static readonly object Gate = new();
    private static readonly Mutex? AcrossProcesses = CreateMutex();

    public static string LogFilePath => Path.Combine(SettingsStore.FolderPath, "app.log");

    /// <summary>The log before the last roll-over.</summary>
    public static string PreviousLogFilePath => Path.Combine(SettingsStore.FolderPath, "app.1.log");

    public static void Info(string message) => Write("INFO ", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static Mutex? CreateMutex()
    {
        try
        {
            return new Mutex(false, @"Local\Drift.AppLog");
        }
        catch (Exception)
        {
            return null; // without it, lines from this process are still written whole; only the two processes are not kept apart
        }
    }

    private static void Write(string level, string message)
    {
        byte[] line;
        try
        {
            line = Encoding.UTF8.GetBytes($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}");
        }
        catch
        {
            return;
        }

        lock (Gate)
        {
            bool owned = false;
            try
            {
                try
                {
                    owned = AcrossProcesses?.WaitOne(TimeSpan.FromMilliseconds(250)) ?? false;
                }
                catch (AbandonedMutexException)
                {
                    owned = true; // the other process ended while writing: the mutex is ours now
                }

                for (int attempt = 0; attempt < 4; attempt++)
                {
                    try
                    {
                        Directory.CreateDirectory(SettingsStore.FolderPath);
                        RollIfFull();
                        using var file = new FileStream(LogFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                        file.Write(line, 0, line.Length);
                        return;
                    }
                    catch (IOException) when (attempt < 3)
                    {
                        Thread.Sleep(5 * (attempt + 1)); // another program (an antivirus, a support tool) has it open for a moment
                    }
                }
            }
            catch
            {
                // Logging is best-effort; never let it crash the saver.
            }
            finally
            {
                if (owned)
                {
                    try { AcrossProcesses!.ReleaseMutex(); } catch (ApplicationException) { }
                }
            }
        }
    }

    private static void RollIfFull()
    {
        var file = new FileInfo(LogFilePath);
        if (!file.Exists || file.Length <= MaxBytes) return;
        try
        {
            File.Move(LogFilePath, PreviousLogFilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Busy: rolled over by a later line.
        }
    }
}
