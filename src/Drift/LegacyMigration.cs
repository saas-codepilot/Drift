using System.IO;
using Drift.Library;
using Microsoft.Win32;

namespace Drift;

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

    /// <summary>
    /// Brings the old folder's contents into the new one. When the new folder does not exist the old one is simply moved. When it already exists
    /// (it may only hold a fresh log), every entry that is missing there is moved across; nothing in the new folder is ever overwritten and nothing
    /// is deleted. Returns true when something was moved.
    /// </summary>
    public static bool MoveFolder(string oldFolder, string newFolder)
    {
        try
        {
            if (!Directory.Exists(oldFolder) || string.Equals(Path.GetFullPath(oldFolder), Path.GetFullPath(newFolder), StringComparison.OrdinalIgnoreCase)) return false;
            if (!Directory.Exists(newFolder))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(newFolder))!);
                Directory.Move(oldFolder, newFolder);
                return true;
            }

            bool moved = false;
            foreach (string entry in Directory.GetFileSystemEntries(oldFolder))
            {
                string target = Path.Combine(newFolder, Path.GetFileName(entry));
                if (File.Exists(target) || Directory.Exists(target)) continue;
                if (Directory.Exists(entry)) Directory.Move(entry, target);
                else File.Move(entry, target);
                moved = true;
            }

            return moved;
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
            if (reg.MigrateLegacyCopy())
            {
                // Windows reads the new path when it next starts the screen saver; tell it the settings changed, keeping the user's idle time.
                ScreenSaverStatus moved = reg.GetStatus();
                if (moved.Active && moved.TimeoutSeconds > 0) WindowsDesktop.ApplyScreenSaverSettings(moved.TimeoutSeconds);
            }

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
