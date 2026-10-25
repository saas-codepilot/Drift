using System.IO;
using System.Text;

namespace MacAerialScreenSaver;

/// <summary>
/// Tiny file logger. A screen saver has no console, so errors go to
/// %AppData%\MacAerialScreenSaver\app.log. Logging must never throw.
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 512 * 1024;

    public static string LogFilePath => Path.Combine(SettingsStore.FolderPath, "app.log");

    public static void Info(string message) => Write("INFO ", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.FolderPath);

            var file = new FileInfo(LogFilePath);
            if (file.Exists && file.Length > MaxBytes)
            {
                file.Delete();
            }

            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}";
            File.AppendAllText(LogFilePath, line, Encoding.UTF8);
        }
        catch
        {
            // Logging is best-effort; never let it crash the saver.
        }
    }
}
