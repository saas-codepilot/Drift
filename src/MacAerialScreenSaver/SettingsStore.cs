using System.IO;
using System.Text.Json;

namespace MacAerialScreenSaver;

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Settings and log folder. Settable so automated tests can use a temporary folder.</summary>
    public static string FolderPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MacAerialScreenSaver");

    public static string FilePath => Path.Combine(FolderPath, "settings.json");

    /// <summary>Loads settings. Never throws: a missing or damaged file gives defaults.</summary>
    public static SaverSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new SaverSettings();
            }

            string json = File.ReadAllText(FilePath);
            SaverSettings settings = JsonSerializer.Deserialize<SaverSettings>(json, JsonOptions)
                                     ?? new SaverSettings();
            settings.Normalize();
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Error("Could not read settings; using defaults", ex);
            TryKeepDamagedCopy();
            return new SaverSettings();
        }
    }

    /// <summary>Loads the stored settings, changes them and saves again. For single settings that apply at once (theme, favourites, pause).</summary>
    public static bool Update(Action<SaverSettings> change)
    {
        SaverSettings settings = Load();
        change(settings);
        return Save(settings);
    }

    /// <summary>Saves settings. Returns false (and logs) instead of throwing.</summary>
    public static bool Save(SaverSettings settings)
    {
        try
        {
            settings.Normalize();
            Directory.CreateDirectory(FolderPath);

            // Write to a temp file first so a crash cannot leave a half-written settings.json.
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not save settings", ex);
            return false;
        }
    }

    private static void TryKeepDamagedCopy()
    {
        try
        {
            File.Move(FilePath, FilePath + ".bad", overwrite: true);
        }
        catch
        {
            // Best effort only.
        }
    }
}
