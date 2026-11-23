using System.IO;
using Microsoft.Win32;

namespace MacAerialScreenSaver;

/// <summary>"Start with Windows": one per-user value under HKCU Run that starts Drift hidden in the tray. No administrator rights.</summary>
internal static class StartupRegistration
{
    public const string ValueName = "Drift";

    /// <summary>Settable so tests can use a throw-away key instead of the real Run key.</summary>
    public static string KeyPath { get; set; } = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string CommandFor(string exePath) => "\"" + exePath + "\" /tray";

    /// <summary>Removes the old "AeroScape" entry. True when there was one (so the caller can switch the new one on).</summary>
    public static bool RemoveLegacy()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
            if (key?.GetValue(LegacyMigration.OldName) is null) return false;
            key.DeleteValue(LegacyMigration.OldName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue(ValueName) is string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>Turns it on or off. Returns false (and logs) when the registry could not be changed.</summary>
    public static bool Set(bool enabled, string? exePath)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return false;
                }

                key.SetValue(ValueName, CommandFor(exePath));
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Error("Could not change Start with Windows", ex);
            return false;
        }
    }
}
