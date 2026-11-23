using System.IO;
using MacAerialScreenSaver.Library;
using Microsoft.Win32;

namespace MacAerialScreenSaver;

/// <summary>
/// One-time tidy-up for people who used the program under its old names (AeroScape / MacAerialScreenSaver): the settings folder is moved to
/// the new Drift folder (never overwriting one that already exists), and the old "Start with Windows" entry and the old AeroScape.scr screen
/// saver file are replaced by Drift's. Everything is per-user, nothing needs administrator rights, and any failure is only logged.
/// </summary>
internal static class LegacyMigration
{
    public const string OldName = "AeroScape";
    public const string OldFolder = "MacAerialScreenSaver";
    public const string OldScreenSaver = "AeroScape.scr";

    /// <summary>Moves <paramref name="oldFolder"/> to <paramref name="newFolder"/> when only the old one exists. Returns true when it moved.</summary>
    public static bool MoveFolder(string oldFolder, string newFolder)
    {
        try
        {
            if (!Directory.Exists(oldFolder) || Directory.Exists(newFolder)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(newFolder)!);
            Directory.Move(oldFolder, newFolder);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Could not move the old settings folder: " + ex.Message);
            return false;
        }
    }

    public static void Run()
    {
        try
        {
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            MoveFolder(Path.Combine(roaming, OldFolder), Path.Combine(roaming, "Drift"));
            MoveFolder(Path.Combine(local, OldFolder), Path.Combine(local, "Drift"));

            string? exe = Environment.ProcessPath;
            if (StartupRegistration.RemoveLegacy() && exe is not null && !exe.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                StartupRegistration.Set(true, exe);
            }

            ScreenSaverRegistration reg = ScreenSaverRegistration.CreateDefault();
            ScreenSaverStatus status = reg.GetStatus();
            if (status.Path is not null && string.Equals(Path.GetFileName(status.Path), OldScreenSaver, StringComparison.OrdinalIgnoreCase)
                && exe is not null && !reg.IsMultiFileBuild)
            {
                reg.Install(exe, Math.Max(1, status.TimeoutSeconds / 60));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Migrating from the old name failed", ex);
        }
    }
}
