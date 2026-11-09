using System.Text.Json;

namespace MacAerialScreenSaver.Widgets;

/// <summary>Export and import of one layout profile as a small JSON file, plus the gallery's favourites and recent lists. UI-free, so it is unit tested.</summary>
internal static class LayoutTransfer
{
    public const string Format = "aeroscape-layout";
    public const int MaxFileBytes = 1_000_000;
    public const int MaxWidgets = 60;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private sealed class Envelope
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public WidgetLayout? Layout { get; set; }
    }

    /// <summary>The layout as shareable JSON. Timer state is left out so an imported timer starts from zero.</summary>
    public static string Export(WidgetLayout layout)
    {
        WidgetLayout copy = layout.Clone();
        foreach (WidgetConfig w in copy.Widgets) WidgetTimers.ClearState(w);
        return JsonSerializer.Serialize(new Envelope { Format = Format, Version = WidgetSettings.CurrentVersion, Layout = copy }, Json);
    }

    /// <summary>Adds the layout in the file to the settings as a new profile. Nothing that exists is changed: the profile gets a fresh id and a unique name, and its widgets get fresh ids.</summary>
    public static bool TryImport(string? text, WidgetSettings settings, out WidgetLayout? imported, out string error)
    {
        imported = null;
        error = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The file is empty.";
            return false;
        }

        if (text.Length > MaxFileBytes)
        {
            error = "The file is too large to be an AeroScape layout.";
            return false;
        }

        Envelope? env;
        try
        {
            env = JsonSerializer.Deserialize<Envelope>(text, Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            error = "This is not an AeroScape layout file.";
            return false;
        }

        if (env is null || !string.Equals(env.Format, Format, StringComparison.Ordinal) || env.Layout is null)
        {
            error = "This is not an AeroScape layout file.";
            return false;
        }

        if (env.Version > WidgetSettings.CurrentVersion)
        {
            error = "This layout was made by a newer version of AeroScape. Update AeroScape to import it.";
            return false;
        }

        WidgetLayout layout = env.Layout;
        layout.Widgets ??= new List<WidgetConfig>();
        if (layout.Widgets.Count > MaxWidgets)
        {
            error = $"The layout has more than {MaxWidgets} widgets.";
            return false;
        }

        layout.Id = WidgetConfig.NewId();
        layout.Name = LayoutOps.UniqueName(settings, string.IsNullOrWhiteSpace(layout.Name) ? "Imported layout" : layout.Name);
        foreach (WidgetConfig w in layout.Widgets)
        {
            w.Id = WidgetConfig.NewId();
            WidgetTimers.ClearState(w);
            w.Normalize();
        }

        settings.Layouts.Add(layout);
        imported = layout;
        return true;
    }

    /// <summary>Puts a gallery entry first in the recent list (at most 8, no repeats).</summary>
    public static void RecordRecent(WidgetSettings s, string key)
    {
        s.Recent.RemoveAll(k => k == key);
        s.Recent.Insert(0, key);
        if (s.Recent.Count > 8) s.Recent.RemoveRange(8, s.Recent.Count - 8);
    }

    /// <summary>Stars or un-stars a gallery entry. Returns true when it is now a favourite.</summary>
    public static bool ToggleFavourite(WidgetSettings s, string key)
    {
        if (s.Favourites.RemoveAll(k => k == key) > 0) return false;
        s.Favourites.Add(key);
        return true;
    }
}

/// <summary>Resets the saved state of stopwatches and focus timers.</summary>
internal static class WidgetTimers
{
    public static void ClearState(WidgetConfig w)
    {
        w.TimerStartedUtc = null;
        w.TimerElapsedSeconds = 0;
    }
}
