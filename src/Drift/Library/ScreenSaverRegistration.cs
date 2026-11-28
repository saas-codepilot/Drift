using System.IO;
using Microsoft.Win32;

namespace Drift.Library;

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
/// Makes this program the user's Windows screen saver without administrator rights. There is one place for the screen saver file:
/// %LocalAppData%\Programs\Drift\Drift.scr, the folder the installer uses. The installer puts Drift.scr there; a portable copy that is
/// installed from the settings window is copied there too, so a later installer run updates the very file Windows uses. Windows is pointed
/// at it (SCRNSAVE.EXE, ScreenSaveActive, ScreenSaveTimeOut in HKCU) and starts it with "/s" after the idle time, and with "/c" and "/p"
/// from the Screen Saver Settings dialog. Older versions copied the file to %LocalAppData%\Drift\Drift.scr, where the installer never
/// updated it; <see cref="MigrateLegacyCopy"/> moves such a registration to the one place.
/// </summary>
internal sealed class ScreenSaverRegistration
{
    public const string FileName = "Drift.scr";

    private readonly IDesktopSettings _settings;
    private readonly string _folder;
    private readonly string _baseDirectory;
    private readonly IReadOnlyList<string> _legacyCopies;

    /// <param name="installFolder">The one folder the screen saver file lives in.</param>
    /// <param name="legacyCopies">Screen saver files that older versions made elsewhere; they are moved to <paramref name="installFolder"/>.</param>
    public ScreenSaverRegistration(IDesktopSettings settings, string installFolder, string baseDirectory, IReadOnlyList<string>? legacyCopies = null)
    {
        _settings = settings;
        _folder = installFolder;
        _baseDirectory = baseDirectory;
        _legacyCopies = legacyCopies ?? Array.Empty<string>();
    }

    /// <summary>
    /// The installer's folder: the folder this program runs from when the installer put it there (its uninstaller is next to it, also after
    /// a custom install folder was chosen), otherwise the installer's default, %LocalAppData%\Programs\Drift.
    /// </summary>
    public static string DefaultInstallFolder => InstallFolderFor(AppContext.BaseDirectory,
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Drift"));

    /// <summary>The folder <paramref name="runningFrom"/> when it holds the installer's uninstaller, otherwise <paramref name="installerDefault"/>.</summary>
    internal static string InstallFolderFor(string runningFrom, string installerDefault)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(runningFrom) && Directory.Exists(runningFrom) && Directory.EnumerateFiles(runningFrom, "unins*.exe").Any())
            {
                return System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(runningFrom));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Not readable: use the default.
        }

        return installerDefault;
    }

    /// <summary>Where versions up to 0.6 copied the screen saver from the settings window and from Install-ScreenSaver.ps1.</summary>
    public static string LegacyCopyPath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Drift", FileName);

    public static ScreenSaverRegistration CreateDefault() => new(
        new RegistryDesktopSettings(),
        DefaultInstallFolder,
        AppContext.BaseDirectory,
        new[] { LegacyCopyPath });

    /// <summary>True when the installer put the file there: its uninstaller sits in the same folder, and the file is the installer's to remove.</summary>
    public bool IsInstallerOwned => Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, "unins*.exe").Any();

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
            foreach (string old in _legacyCopies) TryDelete(old); // never two copies that Windows could be pointed at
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
            foreach (string old in _legacyCopies) TryDelete(old);
            string target = InstalledPath;
            // The installer's own Drift.scr stays: its uninstaller removes it, and a later "Install" here uses it again.
            if (File.Exists(target) && !IsInstallerOwned)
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

    /// <summary>
    /// When Windows is set to a copy that an older version made outside the one folder, Windows is pointed at the file in the one folder
    /// instead and the old copy is deleted. The file already there (put by the installer) is used as it is; otherwise the old copy is moved
    /// there. Whether the screen saver is switched on and its idle time are left as the user had them. Returns true when the setting changed.
    /// </summary>
    public bool MigrateLegacyCopy()
    {
        try
        {
            string? registered = _settings.Get("SCRNSAVE.EXE");
            if (string.IsNullOrWhiteSpace(registered)) return false;
            string? legacy = _legacyCopies.FirstOrDefault(p => SamePath(p, registered));
            if (legacy is null || SamePath(legacy, InstalledPath)) return false;

            string target = InstalledPath;
            if (!File.Exists(target))
            {
                if (!File.Exists(legacy)) return false; // nothing to move: the status already says the file is missing
                Directory.CreateDirectory(_folder);
                File.Copy(legacy, target, overwrite: false);
            }

            _settings.Set("SCRNSAVE.EXE", target);
            TryDelete(legacy); // in use while that copy is running as the screen saver: then it is deleted on a later start
            AppLog.Info($"The screen saver now uses {target} instead of the old copy {legacy}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Error("Moving the screen saver to its one folder failed; the old copy stays in use", ex);
            return false;
        }
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(System.IO.Path.GetFullPath(a.Trim().Trim('"')), System.IO.Path.GetFullPath(b.Trim().Trim('"')), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
