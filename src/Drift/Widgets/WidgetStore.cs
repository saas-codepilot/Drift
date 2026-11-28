using System.IO;
using System.Text.Json;

namespace Drift.Widgets;

/// <summary>Reads and writes widgets.json next to settings.json. Loading never throws; a damaged file is kept as a .bad copy.</summary>
internal static class WidgetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Lets automated tests use their own folder. Null means the normal settings folder.</summary>
    internal static string? FolderOverride { get; set; }

    private static string Folder => FolderOverride ?? SettingsStore.FolderPath;

    public static string FilePath => Path.Combine(Folder, "widgets.json");

    public static WidgetSettings Load()
    {
        StoredFileRead read = StoredFile.Read(FilePath);
        if (read.State == StoredFileState.Missing) return WidgetSettings.CreateDefault();
        if (read.State == StoredFileState.Unreadable)
        {
            // Busy or locked, not damaged: the file is left alone, and this default layout is never saved over it.
            AppLog.Error("Could not read widgets.json (it is in use or cannot be opened); using the default layout for now and keeping the file as it is", read.Error);
            return StoredFile.MarkUnreadable(WidgetSettings.CreateDefault(), FilePath);
        }

        try
        {
            WidgetSettings? s = JsonSerializer.Deserialize<WidgetSettings>(read.Text, JsonOptions);
            if (s is null) throw new JsonException("The file is empty.");
            s.Normalize();
            return s;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            AppLog.Error("Could not read widgets.json; using the default layout", ex);
            StoredFile.KeepDamagedCopy(FilePath, move: true); // best effort: the damaged copy is only for support
            return WidgetSettings.CreateDefault();
        }
    }

    /// <summary>Saves atomically. The previous file is kept as widgets.json.bak, and a file written by a newer version is never silently replaced.</summary>
    public static bool Save(WidgetSettings settings)
    {
        if (!StoredFile.MaySave(settings, FilePath, "widgets.json")) return false;
        try
        {
            settings.Normalize();
            Directory.CreateDirectory(Folder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            if (File.Exists(FilePath))
            {
                File.Copy(FilePath, FilePath + ".bak", overwrite: true);
            }

            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not save widgets.json", ex);
            return false;
        }
    }
}
