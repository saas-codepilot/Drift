using System.IO;
using Microsoft.Win32;

namespace MacAerialScreenSaver.Library;

/// <summary>The three per-user values Windows reads from HKCU\Control Panel\Desktop to run a screen saver.</summary>
internal interface IDesktopSettings
{
    string? Get(string name);

    void Set(string name, string value);

    void Remove(string name);
}

/// <summary>The real thing: HKCU\Control Panel\Desktop. No administrator rights are needed.</summary>
internal sealed class RegistryDesktopSettings : IDesktopSettings
{
    private const string KeyPath = @"Control Panel\Desktop";

    public string? Get(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return key?.GetValue(name) as string;
    }

    public void Set(string name, string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void Remove(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

internal sealed record ScreenSaverStatus(bool Active, string? Path, int TimeoutSeconds, bool IsThisApp, bool FileExists)
{
    /// <summary>One plain sentence for the settings window.</summary>
    public string Describe()
    {
        if (string.IsNullOrWhiteSpace(Path))
        {
            return "Windows has no screen saver selected.";
        }

        string name = System.IO.Path.GetFileName(Path);
        if (!IsThisApp)
        {
            return $"Windows is currently set to a different screen saver ({name}).";
        }

        if (!FileExists)
        {
            return $"Windows is set to use this screen saver, but the file is missing: {Path}. Press Install again.";
        }

        string when = TimeoutSeconds > 0 ? $"after {TimeoutSeconds / 60.0:0.#} minute(s) of inactivity" : "(no idle time is set)";
        return Active
            ? $"Installed: Windows will start this screen saver {when}. (Registered in the settings; whether it really starts has to be confirmed by waiting that long.)"
            : $"Selected in Windows, but screen savers are switched off ({when}). Press Install to switch them on.";
    }
}

internal sealed record RegistrationResult(bool Ok, string Message);

/// <summary>
/// Makes this program the user's Windows screen saver without administrator rights: the single-file program is copied
/// to %LocalAppData%\Drift\Drift.scr and Windows is pointed at it
/// (SCRNSAVE.EXE, ScreenSaveActive, ScreenSaveTimeOut in HKCU). Windows then starts it with "/s" after the idle time,
/// and with "/c" and "/p" from the Screen Saver Settings dialog.
/// </summary>
internal sealed class ScreenSaverRegistration
{
    public const string FileName = "Drift.scr";

    private readonly IDesktopSettings _settings;
    private readonly string _folder;
    private readonly string _baseDirectory;

    public ScreenSaverRegistration(IDesktopSettings settings, string installFolder, string baseDirectory)
    {
        _settings = settings;
        _folder = installFolder;
        _baseDirectory = baseDirectory;
    }

    public static ScreenSaverRegistration CreateDefault() => new(
        new RegistryDesktopSettings(),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Drift"),
        AppContext.BaseDirectory);

    public string InstalledPath => System.IO.Path.Combine(_folder, FileName);

    /// <summary>The multi-file build keeps its code in separate files next to the exe, so a lone copy would not run.</summary>
    public bool IsMultiFileBuild => File.Exists(System.IO.Path.Combine(_baseDirectory, "Drift.dll"));

    public ScreenSaverStatus GetStatus()
    {
        string? path = _settings.Get("SCRNSAVE.EXE");
        int.TryParse(_settings.Get("ScreenSaveTimeOut"), out int seconds);
        bool active = _settings.Get("ScreenSaveActive") == "1";
        bool ours = !string.IsNullOrWhiteSpace(path)
                    && (string.Equals(System.IO.Path.GetFileName(path), FileName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(System.IO.Path.GetFileName(path), LegacyMigration.OldScreenSaver, StringComparison.OrdinalIgnoreCase));
        return new ScreenSaverStatus(active, path, seconds, ours, ours && File.Exists(path!));
    }

    public RegistrationResult Install(string? sourceExe, int minutes)
    {
        if (IsMultiFileBuild)
        {
            return new RegistrationResult(false,
                "This copy is the multi-file build (it has Drift.dll next to it), which cannot be used as a screen saver file. " +
                "Use Drift.exe or Drift.scr from the Windows download of the latest build (single file).");
        }

        if (string.IsNullOrEmpty(sourceExe) || !File.Exists(sourceExe))
        {
            return new RegistrationResult(false, "Could not find this program's file to copy.");
        }

        minutes = Math.Clamp(minutes, 1, 240);
        try
        {
            Directory.CreateDirectory(_folder);
            string target = InstalledPath;
            if (!string.Equals(System.IO.Path.GetFullPath(sourceExe), System.IO.Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourceExe, target, overwrite: true);
            }

            _settings.Set("SCRNSAVE.EXE", target);
            TryDelete(System.IO.Path.Combine(_folder, LegacyMigration.OldScreenSaver));
            TryDelete(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LegacyMigration.OldFolder, LegacyMigration.OldScreenSaver));
            _settings.Set("ScreenSaveActive", "1");
            _settings.Set("ScreenSaveTimeOut", (minutes * 60).ToString());
            AppLog.Info($"Registered {target} as the Windows screen saver, idle time {minutes} minute(s).");
            return new RegistrationResult(true, $"Installed. Windows will start the screen saver after {minutes} minute(s) without keyboard or mouse use.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Error("Installing the screen saver failed", ex);
            return new RegistrationResult(false, "Could not install: " + ex.Message +
                                                 " If the screen saver is running right now, move the mouse to stop it and try again.");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("An old copy could not be deleted: " + ex.Message);
        }
    }

    /// <summary>Removes the setting only if it points at this app, so another screen saver is never switched off.</summary>
    public RegistrationResult Remove()
    {
        ScreenSaverStatus status = GetStatus();
        if (!status.IsThisApp)
        {
            return new RegistrationResult(true, "This program is not Windows' screen saver, so nothing was changed.");
        }

        try
        {
            _settings.Remove("SCRNSAVE.EXE");
            string target = InstalledPath;
            if (File.Exists(target))
            {
                try
                {
                    File.Delete(target);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Info("The installed copy could not be deleted (in use?): " + ex.Message);
                }
            }

            AppLog.Info("Unregistered the screen saver.");
            return new RegistrationResult(true, "Removed. Windows no longer uses this screen saver.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Error("Removing the screen saver failed", ex);
            return new RegistrationResult(false, "Could not remove: " + ex.Message);
        }
    }
}
