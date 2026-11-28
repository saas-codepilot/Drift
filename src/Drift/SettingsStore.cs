using System.IO;
using System.Text.Json;

namespace Drift;

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Settings and log folder. Settable so automated tests can use a temporary folder.</summary>
    public static string FolderPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Drift");

    public static string FilePath => Path.Combine(FolderPath, "settings.json");

    /// <summary>Loads settings. Never throws: a missing or damaged file gives defaults.</summary>
    public static SaverSettings Load() => StoredFile.LoadJson(
        FilePath,
        () => new SaverSettings(),
        text =>
        {
            SaverSettings settings = JsonSerializer.Deserialize<SaverSettings>(text, JsonOptions) ?? new SaverSettings();
            settings.Normalize();
            return settings;
        },
        moveDamaged: true,
        "Could not read settings.json (it is in use or cannot be opened); using defaults for now and keeping the file as it is",
        "Could not read settings; using defaults");

    public static bool Update(Action<SaverSettings> change)
    {
        SaverSettings settings = Load();
        change(settings);
        return Save(settings);
    }

    /// <summary>Saves settings. Returns false (and logs) instead of throwing.</summary>
    public static bool Save(SaverSettings settings)
    {
        if (!StoredFile.MaySave(settings, FilePath, "settings.json"))
        {
            return false;
        }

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
}
