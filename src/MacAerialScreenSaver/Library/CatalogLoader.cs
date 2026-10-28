using System.IO;
using System.Reflection;

namespace MacAerialScreenSaver.Library;

/// <summary>Loads the built-in catalog (embedded in the exe) and merges the user's own catalog.user.json if present.</summary>
internal static class CatalogLoader
{
    public static string UserCatalogPath => Path.Combine(SettingsStore.FolderPath, "catalog.user.json");

    public static Catalog Load()
    {
        Catalog builtIn = new();
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("catalog.json");
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                builtIn = Catalog.Parse(reader.ReadToEnd());
            }
            else
            {
                AppLog.Error("The built-in catalog is missing from the program file.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("The built-in catalog could not be read", ex);
        }

        try
        {
            if (File.Exists(UserCatalogPath))
            {
                builtIn = builtIn.Merge(Catalog.Parse(File.ReadAllText(UserCatalogPath)));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("catalog.user.json could not be read and was ignored", ex);
        }

        return builtIn;
    }
}
