using System.IO;
using System.Text.Json;
using System.Windows;

namespace Drift.Appearance;

/// <summary>Reads and writes appearance.json (custom themes, saved colours, the Favourites icon). Never throws; a damaged file is kept as .bad.</summary>
internal sealed class AppearanceStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;

    public AppearanceStore(string path)
    {
        _path = path;
        Settings = Load();
    }

    public AppearanceSettings Settings { get; }

    private AppearanceSettings Load()
    {
        StoredFileRead read = StoredFile.Read(_path);
        if (read.State == StoredFileState.Missing) return new AppearanceSettings();
        if (read.State == StoredFileState.Unreadable)
        {
            // Busy or locked, not damaged: the file is left alone, and these defaults are never saved over it.
            AppLog.Error("Could not read appearance.json (it is in use or cannot be opened); using defaults for now and keeping the file as it is", read.Error);
            return StoredFile.MarkUnreadable(new AppearanceSettings(), _path);
        }

        try
        {
            AppearanceSettings s = JsonSerializer.Deserialize<AppearanceSettings>(read.Text, Json) ?? new AppearanceSettings();
            s.Normalize();
            return s;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            AppLog.Error("Could not read appearance.json; using defaults", ex);
            StoredFile.KeepDamagedCopy(_path, move: false); // best effort only
            return new AppearanceSettings();
        }
    }

    public bool Save()
    {
        if (!StoredFile.MaySave(Settings, _path, "appearance.json")) return false;
        try
        {
            Settings.Normalize();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Settings, Json));
            File.Move(tmp, _path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not save appearance.json", ex);
            return false;
        }
    }
}

/// <summary>
/// The one place that owns appearance: the saved settings, applying the active custom theme to the running app, theme management
/// (create, duplicate, rename, delete, restore default) and the shared list of custom colours. Windows listen to <see cref="Changed"/>.
/// </summary>
internal sealed class AppearanceService
{
    private static AppearanceService? _shared;
    private static string? _sharedFolder;
    private readonly AppearanceStore _store;
    private readonly List<string> _applied = new();
    private System.Windows.Threading.DispatcherTimer? _timer;

    private readonly Func<string> _loadBase;
    private readonly Action<string> _saveBase;

    /// <param name="loadBase">Reads the plain Dark/Light choice (settings.json by default).</param>
    /// <param name="saveBase">Stores the plain Dark/Light choice (settings.json by default).</param>
    public AppearanceService(AppearanceStore store, Func<string>? loadBase = null, Action<string>? saveBase = null)
    {
        _store = store;
        _loadBase = loadBase ?? (() => SettingsStore.Load().Theme);
        _saveBase = saveBase ?? (name => SettingsStore.Update(s => s.Theme = ThemeManager.Normalize(name)));
    }

    /// <summary>The app-wide instance (created on first use from the settings folder).</summary>
    public static AppearanceService Shared
    {
        get
        {
            // Rebuilt if the settings folder is redirected (automated tests do that), so a stale instance never writes to the wrong place.
            if (_shared is null || _sharedFolder != SettingsStore.FolderPath)
            {
                _sharedFolder = SettingsStore.FolderPath;
                _shared = new AppearanceService(new AppearanceStore(Path.Combine(_sharedFolder, "appearance.json")));
            }

            return _shared;
        }

        set
        {
            _shared = value;
            _sharedFolder = SettingsStore.FolderPath;
        }
    }

    public AppearanceSettings Settings => _store.Settings;

    public HeartSettings Heart => _store.Settings.Heart;

    /// <summary>Raised after theme colours, the active theme or the Favourites icon change.</summary>
    public event Action? Changed;

    // ---- themes ----

    public CustomTheme? Active => Settings.Active;

    /// <summary>Plain Dark/Light with no custom theme.</summary>
    public void UseBuiltIn(string name)
    {
        Settings.ActiveThemeId = "";
        _saveBase(ThemeManager.Normalize(name));
        ThemeManager.Apply(name, this);
        Commit();
    }

    public CustomTheme CreateTheme(string? name, ThemeColors? from = null)
    {
        if (Settings.Themes.Count >= AppearanceSettings.MaxThemes) throw new InvalidOperationException($"You can keep up to {AppearanceSettings.MaxThemes} custom themes.");
        var t = new CustomTheme { Name = UniqueName(name, null), Colors = (from ?? CurrentColors()).Clone() };
        Settings.Themes.Add(t);
        UseCustom(t.Id);
        return t;
    }

    public CustomTheme? Duplicate(string id)
    {
        CustomTheme? src = Settings.Themes.FirstOrDefault(t => t.Id == id);
        return src is null ? null : CreateTheme(src.Name + " copy", src.Colors);
    }

    /// <summary>Returns null on success, or what is wrong with the name.</summary>
    public string? Rename(string id, string? name)
    {
        CustomTheme? t = Settings.Themes.FirstOrDefault(x => x.Id == id);
        if (t is null) return "That theme no longer exists.";
        string n = (name ?? "").Trim();
        if (n.Length == 0) return "Give the theme a name.";
        if (n.Length > 40) return "Keep the name under 40 characters.";
        if (Settings.Themes.Any(x => x.Id != id && string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase))) return "A theme with that name already exists.";
        t.Name = n;
        Commit(apply: false);
        return null;
    }

    public bool Delete(string id)
    {
        CustomTheme? t = Settings.Themes.FirstOrDefault(x => x.Id == id);
        if (t is null) return false;
        Settings.Themes.Remove(t);
        if (Settings.ActiveThemeId == id)
        {
            Settings.ActiveThemeId = "";
            ThemeManager.Apply(_loadBase(), this);
        }

        Commit();
        return true;
    }

    public void UseCustom(string id)
    {
        if (Settings.Themes.All(t => t.Id != id)) return;
        Settings.ActiveThemeId = id;
        ThemeManager.Apply(_loadBase(), this);
        Commit(apply: false);
    }

    /// <summary>Back to the default look: dark, no custom theme. Custom themes themselves are kept.</summary>
    public void RestoreDefault() => UseBuiltIn(ThemeManager.Dark);

    /// <summary>The colours of whatever look is on now (the active custom theme, or the Dark/Light defaults), as a starting point for a new theme.</summary>
    public ThemeColors CurrentColors() => Active?.Colors.Clone() ?? (ThemeManager.Current == ThemeManager.Light ? ThemeColors.LightDefault() : ThemeColors.DarkDefault());

    /// <summary>Call after editing the active theme's colours: restyles the running app at once and saves shortly after.</summary>
    public void ColorsEdited()
    {
        ApplyTo(Application.Current);
        Raise();
        ScheduleSave();
    }

    public void HeartEdited()
    {
        Raise();
        ScheduleSave();
    }

    // ---- custom colours shared by every picker ----

    public void RememberColor(string hex)
    {
        string h = ColorPalette.Normalize(hex, "");
        if (h.Length == 0) return;
        Settings.CustomColors.RemoveAll(c => string.Equals(c, h, StringComparison.OrdinalIgnoreCase));
        Settings.CustomColors.Insert(0, h);
        if (Settings.CustomColors.Count > AppearanceSettings.MaxCustomColors) Settings.CustomColors.RemoveRange(AppearanceSettings.MaxCustomColors, Settings.CustomColors.Count - AppearanceSettings.MaxCustomColors);
        ScheduleSave();
    }

    public void ForgetColor(string hex)
    {
        Settings.CustomColors.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        ScheduleSave();
    }

    // ---- applying ----

    /// <summary>Puts the active custom theme's resources on top of the Dark or Light dictionary (or removes them when none is active).</summary>
    public void ApplyTo(Application? app)
    {
        if (app is null || !app.Dispatcher.CheckAccess()) return;
        foreach (string key in _applied) app.Resources.Remove(key);
        _applied.Clear();
        CustomTheme? t = Active;
        if (t is null) return;
        foreach ((string key, object value) in ThemeBuilder.Build(t.Colors))
        {
            app.Resources[key] = value;
            _applied.Add(key);
        }
    }

    /// <summary>Which base dictionary (Dark or Light) the active custom theme sits on, or null when no custom theme is active.</summary>
    public string? BaseFor() => Active is { } t ? (ThemeBuilder.IsDark(t.Colors) ? ThemeManager.Dark : ThemeManager.Light) : null;

    private string UniqueName(string? wanted, string? exceptId)
    {
        string n = string.IsNullOrWhiteSpace(wanted) ? "My theme" : wanted.Trim();
        if (n.Length > 40) n = n[..40];
        string candidate = n;
        for (int i = 2; Settings.Themes.Any(t => t.Id != exceptId && string.Equals(t.Name, candidate, StringComparison.OrdinalIgnoreCase)); i++) candidate = $"{(n.Length > 34 ? n[..34] : n)} {i}";
        return candidate;
    }

    private void Commit(bool apply = true)
    {
        if (apply) ApplyTo(Application.Current);
        _store.Save();
        Raise();
    }

    private void Raise() => Changed?.Invoke();

    /// <summary>Writes at once (used on exit and in tests).</summary>
    public void SaveNow()
    {
        _timer?.Stop();
        _store.Save();
    }

    private void ScheduleSave()
    {
        if (Application.Current?.Dispatcher is not { } d || !d.CheckAccess())
        {
            _store.Save();
            return;
        }

        _timer ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, d) { Interval = TimeSpan.FromMilliseconds(400) };
        _timer.Tick -= OnTimer;
        _timer.Tick += OnTimer;
        _timer.Stop();
        _timer.Start();
    }

    private void OnTimer(object? sender, EventArgs e)
    {
        _timer?.Stop();
        _store.Save();
    }
}
