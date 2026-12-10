using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Drift.Library;
using Microsoft.Win32;

namespace Drift;

/// <summary>Library of downloadable videos, the user's own videos, and playback options.</summary>
public partial class SettingsWindow : Window
{
    private readonly SaverSettings _settings;
    private readonly LibraryService _library;
    private readonly ObservableCollection<LocalVideoItem> _custom;
    private readonly CancellationTokenSource _refreshCts = new();
    private readonly ScreenSaverRegistration _scr = ScreenSaverRegistration.CreateDefault();
    private readonly LibraryFilter _filter = new();
    private ListCollectionView _view = null!;
    private ListCollectionView _downloadedView = null!;
    private bool _ready;
    private sealed record CategoryEntry(string Name, string Label);
    private static readonly int[] IdleChoices = { 1, 2, 3, 5, 10, 15, 20, 30, 60 };
    private static readonly int[] SleepChoices = { 1, 5, 10, 15, 20, 30, 45, 60, 90, 120 };

    private Widgets.WidgetStudioView? _studio;
    private MultiMonitor.MonitorsView? _monitorsView;

    public SettingsWindow()
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        InitializeComponent();

        // The Widget Studio is built after the window is shown so opening the gallery stays quick.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _studio = new Widgets.WidgetStudioView();
            _studio.TestRequested += () => OnSaveAndTestClick(this, new RoutedEventArgs());
            WidgetsTab.Content = _studio;
            try
            {
                var dynamic = new Dynamic.DynamicStudioView();
                dynamic.TestRequested += () => OnSaveAndTestClick(this, new RoutedEventArgs());
                dynamic.StartupRequested += OnIslandStartupRequested;
                DynamicTab.Content = dynamic;
                DynamicStudio = dynamic;
            }
            catch (Exception ex)
            {
                AppLog.Error("Dynamic Studio could not be built", ex);
            }
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        try
        {
            DiagnosticsTab.Content = new Troubleshooting.DiagnosticsView();
        }
        catch (Exception ex)
        {
            AppLog.Error("The Diagnostics tab could not be built", ex);
        }

        try
        {
            AudioStudioTab.Content = new Audio.AudioStudioView();
        }
        catch (Exception ex)
        {
            AppLog.Error("The Audio Studio tab could not be built", ex);
        }

        try
        {
            AppearanceTab.Content = new Appearance.AppearanceView();
        }
        catch (Exception ex)
        {
            AppLog.Error("The Theme & Appearance tab could not be built", ex);
        }

        try
        {
            FavouritesTab.Content = new Favourites.FavouritesView();
        }
        catch (Exception ex)
        {
            AppLog.Error("The Favourites tab could not be built", ex);
        }

        ThemeManager.Attach(this);

        _settings = SettingsStore.Load();
        // Set before the window is shown, so the handler (which ignores changes until loaded) does not run.
        SyncThemeRadios();
        Loaded += (_, _) => Appearance.AppearanceService.Shared.Changed += SyncThemeRadios;
        Closed += (_, _) => Appearance.AppearanceService.Shared.Changed -= SyncThemeRadios;
        _library = LibraryService.CreateDefault(_settings.LibraryVideoIds, _settings.FavoriteIds);
        var localFavorites = new HashSet<string>(_settings.FavoriteLocalPaths, StringComparer.OrdinalIgnoreCase);
        _custom = new ObservableCollection<LocalVideoItem>(_settings.VideoPaths.Select(p => new LocalVideoItem(p, localFavorites.Contains(p))));

        // Library tab
        SetUpLibraryView();
        UpdateStorageText();

        // Monitors tab: the videos a monitor can be given are the ones in the playlist now (selected library videos, then personal files).
        _monitorsView = new MultiMonitor.MonitorsView(_settings, () =>
        {
            Library.Catalog catalog = Library.CatalogLoader.Load();
            var pool = new List<(string Id, string Title)>();
            foreach (string id in OrderedSelectedIds()) pool.Add((id, catalog.FindItem(id)?.Title ?? id));
            if (IncludeCustomCheck.IsChecked == true)
            {
                foreach (LocalVideoItem c in _custom.Where(c => !c.IsProblem)) pool.Add(("file:" + c.Path, System.IO.Path.GetFileNameWithoutExtension(c.Path)));
            }

            return pool;
        });
        MonitorsTab.Content = _monitorsView;

        // My videos tab
        CustomList.ItemsSource = _custom;
        IncludeCustomCheck.IsChecked = _settings.IncludeCustomVideos;
        RefreshCustomStatus();

        // Playback tab
        FadeSlider.Value = Math.Round(_settings.FadeSeconds * 2) / 2;
        UpdateFadeLabel();
        FadeSlider.ValueChanged += (_, _) => UpdateFadeLabel();
        ShuffleCheck.IsChecked = _settings.Shuffle;
        MuteCheck.IsChecked = _settings.Muted;
        VolumeSlider.Value = _settings.Volume;
        VolumeSlider.IsEnabled = !_settings.Muted;
        InitPlaybackStudio();

        // Windows screen saver tab
        IdleBox.ItemsSource = IdleChoices;
        IdleBox.SelectedItem = IdleChoices.OrderBy(c => Math.Abs(c - _settings.IdleMinutes)).First();
        SleepBox.ItemsSource = SleepChoices;
        SleepBox.SelectedItem = SleepChoices.OrderBy(c => Math.Abs(c - _settings.SleepAfterMinutes)).First();
        SleepCheck.IsChecked = _settings.SleepAfterSaver;
        MouseEndsCheck.IsChecked = _settings.EndOnMouseMove;
        LockCheck.IsChecked = _settings.LockWhenSaverEnds;
        SleepBox.IsEnabled = _settings.SleepAfterSaver;
        RefreshScrStatus();

        // Hooked up after the initial values are set, so setting them does not trigger the handler.
        MuteCheck.Checked += OnMuteChanged;
        MuteCheck.Unchecked += OnMuteChanged;

        Loaded += async (_, _) => await RefreshInfoAsync();
        Activated += (_, _) => { if (_ready) { RecheckCustomFiles(); } };
        Closing += OnWindowClosing;

        // App options apply at once, like the theme, so they work even before any video is chosen.
        PausedCheck.IsChecked = _settings.Paused;
        CloseToTrayCheck.IsChecked = _settings.CloseToTray;
        StartWithWindowsCheck.IsChecked = StartupRegistration.IsEnabled();
        UpdateStorageManager();
    }

    // ---- tabs ----

    private bool _widenedForWidgets;

    /// <summary>The tabs, for the check that opens every tab of the real window.</summary>
    internal IReadOnlyList<TabItem> Tabs
    {
        get
        {
            // The top-level tabs, followed by the sections inside Settings, so the check that opens every screen reaches those too.
            var all = new List<TabItem>();
            foreach (TabItem tab in MainTabs.Items.OfType<TabItem>())
            {
                all.Add(tab);
                if (ReferenceEquals(tab, SettingsTab)) all.AddRange(SettingsSections.Items.OfType<TabItem>());
            }

            return all;
        }
    }

    internal Widgets.WidgetStudioView? Studio => _studio;

    /// <summary>Null when the Dynamic Studio could not be built (the /tabtest run reports that as a failure).</summary>
    internal Dynamic.DynamicStudioView? DynamicStudio { get; private set; }

    internal void SelectTab(TabItem tab)
    {
        if (SettingsSections.Items.Contains(tab))
        {
            MainTabs.SelectedItem = SettingsTab;
            SettingsSections.SelectedItem = tab;
            return;
        }

        MainTabs.SelectedItem = tab;
    }

    /// <summary>
    /// Only chooses which tab is shown. (SelectionChanged also bubbles up from combo boxes and lists inside the tabs, so only the tab strip itself counts.)
    /// The first time the Widgets tab opens, a small window grows a little so the preview has room; it never closes, hides or minimises anything.
    /// </summary>
    private void OnMainTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MainTabs) || !(ReferenceEquals(MainTabs.SelectedItem, WidgetsTab) || ReferenceEquals(MainTabs.SelectedItem, DynamicTab)) || _widenedForWidgets) return;
        _widenedForWidgets = true;
        try
        {
            if (WindowState != WindowState.Normal) return;
            Rect work = SystemParameters.WorkArea;
            double wantedWidth = Math.Min(1700, work.Width - 24), wantedHeight = Math.Min(940, work.Height - 24);
            if (Width < wantedWidth)
            {
                Width = wantedWidth;
                Left = Math.Max(work.Left + 8, Math.Min(Left, work.Right - Width - 8));
            }

            if (Height < wantedHeight)
            {
                Height = wantedHeight;
                Top = Math.Max(work.Top + 8, Math.Min(Top, work.Bottom - Height - 8));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not make room for the Widgets tab", ex);
        }
    }

    // ---- closing, tray ----

    private bool _realClose;

    /// <summary>Closes for real (Cancel, Exit from the tray). The X button hides to the tray instead when that option is on.</summary>
    internal void CloseForReal()
    {
        _realClose = true;
        Close();
    }

    internal void SyncPaused(bool paused) => PausedCheck.IsChecked = paused;

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_realClose && Application.Current is App { TrayAvailable: true } && SettingsStore.Load().CloseToTray)
        {
            // Keep running in the tray: downloads continue, and "Open Gallery" brings this window back.
            e.Cancel = true;
            Hide();
            if (!_shownTrayHint)
            {
                _shownTrayHint = true;
                ((App)Application.Current).NotifyTray("Drift is still running in the notification area. Right-click the icon for options or to exit.");
            }

            return;
        }

        // A download that is still running is stopped; its partial file is kept so it can be resumed.
        _refreshCts.Cancel();
        _library.CancelAll();
    }

    private static bool _shownTrayHint;

    private void OnAppOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        bool paused = PausedCheck.IsChecked == true;
        bool closeToTray = CloseToTrayCheck.IsChecked == true;
        bool startup = StartWithWindowsCheck.IsChecked == true;
        bool pausedChanged = SettingsStore.Load().Paused != paused;
        SettingsStore.Update(s =>
        {
            s.Paused = paused;
            s.CloseToTray = closeToTray;
            s.StartWithWindows = startup;
        });
        _settings.Paused = paused;
        _settings.CloseToTray = closeToTray;
        _settings.StartWithWindows = startup;

        if (!StartupRegistration.Set(startup, Environment.ProcessPath))
        {
            StartWithWindowsCheck.IsChecked = StartupRegistration.IsEnabled();
            MessageBox.Show(this, "Windows would not let Drift change its start-up entry. Check the log file for details.", "Start with Windows",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (pausedChanged && Application.Current is App app)
        {
            // Keep the tray menu text in step with this tick box.
            app.SyncTrayPaused(paused);
        }
    }

    /// <summary>The Dynamic Studio's "Start with Windows" box is the same setting as the Settings tab's; keep both in step and apply it now.</summary>
    private void OnIslandStartupRequested(bool on)
    {
        if (StartupRegistration.Set(on, Environment.ProcessPath))
        {
            SettingsStore.Update(s => s.StartWithWindows = on);
            _settings.StartWithWindows = on;
        }

        StartWithWindowsCheck.IsChecked = StartupRegistration.IsEnabled();
    }

    // ---- Library tab ----

    private void SetUpLibraryView()
    {
        var entries = new List<CategoryEntry> { new(LibraryFilter.AllCategories, $"All videos  ({_library.Items.Count})") };
        var groups = CategoryMap.Main.ToList();
        if (_library.Items.Any(i => i.Category == CategoryMap.Landscapes))
        {
            groups.Add(CategoryMap.Landscapes);
        }

        foreach (string c in groups)
        {
            int n = _library.Items.Count(i => string.Equals(i.Category, c, StringComparison.OrdinalIgnoreCase));
            entries.Add(new CategoryEntry(c, n == 0 ? $"{c}  (none yet)" : $"{c}  ({n})"));
        }

        CategoryList.ItemsSource = entries;
        CategoryList.SelectedIndex = 0;

        ResolutionBox.ItemsSource = new[] { "Any resolution", "1080p or better", "4K only" };
        DurationBox.ItemsSource = new[] { "Any length", "Under 1 minute", "1 to 3 minutes", "Over 3 minutes" };
        StatusBox.ItemsSource = new[] { "All", "Not downloaded", "Downloaded", "Needs attention", "Favourites" };
        ViewBox.ItemsSource = new[] { "Grid", "List" };
        SortBox.ItemsSource = new[] { "Default order", "Title A-Z", "Longest first", "Shortest first", "Largest file", "Smallest file", "Highest resolution", "Favourites first" };
        ResolutionBox.SelectedIndex = DurationBox.SelectedIndex = StatusBox.SelectedIndex = ViewBox.SelectedIndex = SortBox.SelectedIndex = 0;

        _playlistOrder = _settings.LibraryVideoIds.ToList();
        PlaylistList.ItemsSource = _playlistItems;
        _view = new ListCollectionView(_library.Items.ToList()) { Filter = o => o is LibraryItemViewModel v && _filter.Matches(v) };
        LibraryList.ItemsSource = _view;
        _downloadedView = new ListCollectionView(_library.Items.ToList()) { Filter = o => o is LibraryItemViewModel v && v.State == ItemState.Ready };
        DownloadedList.ItemsSource = _downloadedView;

        foreach (LibraryItemViewModel item in _library.Items)
        {
            item.PropertyChanged += OnItemChanged;
        }

        CategoryList.SelectionChanged += (_, _) => { _filter.Category = (CategoryList.SelectedItem as CategoryEntry)?.Name ?? LibraryFilter.AllCategories; RefreshViews(); };
        SearchBox.TextChanged += (_, _) => { _filter.Search = SearchBox.Text; RefreshViews(); };
        ResolutionBox.SelectionChanged += (_, _) => { _filter.Resolution = (ResolutionFilter)Math.Max(0, ResolutionBox.SelectedIndex); RefreshViews(); };
        DurationBox.SelectionChanged += (_, _) => { _filter.Duration = (DurationFilter)Math.Max(0, DurationBox.SelectedIndex); RefreshViews(); };
        StatusBox.SelectionChanged += (_, _) => { _filter.Status = (StatusFilter)Math.Max(0, StatusBox.SelectedIndex); RefreshViews(); };
        ViewBox.SelectionChanged += (_, _) => OnViewModeChanged();
        SortBox.SelectionChanged += (_, _) => ApplySort();
        ShowRejectedCheck.Checked += (_, _) => { _filter.ShowRejected = true; RefreshViews(); };
        ShowRejectedCheck.Unchecked += (_, _) => { _filter.ShowRejected = false; RefreshViews(); };
        _ready = true;
        RefreshViews();
        AppLog.Info($"Discover: {_library.Items.Count} catalogue entries, {_view.Count} shown by default, " +
                    $"{_library.Items.Count(i => i.IsRejected)} hidden as not recommended, {_library.Items.Count(i => i.State == ItemState.Ready)} downloaded.");
        UpdateSelectionText();
        UpdateDownloadedNote();
    }

    // ---- Playback tab ----

    private void OnMuteChanged(object sender, RoutedEventArgs e)
    {
        VolumeSlider.IsEnabled = MuteCheck.IsChecked != true;
    }

    private void UpdateFadeLabel()
    {
        FadeLabel.Text = FadeSlider.Value <= 0 ? "Plain cut" : $"{FadeSlider.Value:0.0} seconds";
    }

    private void OnTrialClick(object sender, RoutedEventArgs e)
    {
        var window = new Trial.TrialWindow { Owner = this };
        window.ShowDialog();
    }

    // ---- Windows screen saver tab ----

    private int SelectedSleepMinutes => SleepBox.SelectedItem is int m ? m : SleepTimer.DefaultMinutes;

    private void OnSleepOptionChanged(object sender, RoutedEventArgs e)
    {
        SleepBox.IsEnabled = SleepCheck.IsChecked == true;
    }

    private int SelectedIdleMinutes => IdleBox.SelectedItem is int m ? m : 5;

    private void RefreshScrStatus()
    {
        ScreenSaverStatus status = _scr.GetStatus();
        ScrStatusText.Text = status.Describe();
        ScrStatusText.SetResourceReference(TextBlock.ForegroundProperty, status.IsThisApp && status.Active && status.FileExists ? "Ok" : "Text");
    }

    private void OnInstallScrClick(object sender, RoutedEventArgs e)
    {
        if (!TrySave())
        {
            return;
        }

        RegistrationResult result = _scr.Install(Environment.ProcessPath, SelectedIdleMinutes);
        if (result.Ok)
        {
            WindowsDesktop.ApplyScreenSaverSettings(SelectedIdleMinutes * 60);
        }

        ScrResultText.Text = result.Message;
        ScrResultText.SetResourceReference(TextBlock.ForegroundProperty, result.Ok ? "Ok" : "Danger");
        RefreshScrStatus();
    }

    private void OnRemoveScrClick(object sender, RoutedEventArgs e)
    {
        RegistrationResult result = _scr.Remove();
        ScrResultText.Text = result.Message;
        ScrResultText.SetResourceReference(TextBlock.ForegroundProperty, result.Ok ? "Ok" : "Danger");
        RefreshScrStatus();
    }

    private void OnOpenWindowsSettingsClick(object sender, RoutedEventArgs e) => WindowsDesktop.OpenScreenSaverDialog();

    // ---- save ----

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (TrySave())
        {
            Close();
        }
    }

    private void OnSaveAndTestClick(object sender, RoutedEventArgs e)
    {
        if (TrySave())
        {
            StartSaverInNewProcess();
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        CloseForReal();
    }

    private bool TrySave()
    {
        List<string> libraryIds = OrderedSelectedIds();
        bool includeCustom = IncludeCustomCheck.IsChecked == true;
        bool anyCustom = includeCustom && _custom.Any(c => !c.IsProblem);

        if (libraryIds.Count == 0 && !anyCustom)
        {
            MessageBox.Show(
                this,
                "Nothing to play yet. On the Discover tab, download a video and tick 'In screen saver', or add your own video on the My Library tab.",
                "Choose a video first",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        _settings.LibraryVideoIds = libraryIds;
        _settings.VideoPaths = _custom.Select(c => c.Path).ToList();
        _settings.IncludeCustomVideos = includeCustom;
        _settings.FadeSeconds = FadeSlider.Value;
        SavePlaybackStudio();
        _settings.Shuffle = ShuffleCheck.IsChecked == true;
        _monitorsView?.Commit();
        _settings.Muted = MuteCheck.IsChecked == true;
        _settings.Volume = VolumeSlider.Value;
        _settings.IdleMinutes = SelectedIdleMinutes;
        _settings.SleepAfterSaver = SleepCheck.IsChecked == true;
        _settings.EndOnMouseMove = MouseEndsCheck.IsChecked == true;
        _settings.LockWhenSaverEnds = LockCheck.IsChecked == true;
        _settings.SleepAfterMinutes = SelectedSleepMinutes;
        _settings.Normalize();

        if (!SettingsStore.Save(_settings))
        {
            MessageBox.Show(
                this,
                $"The settings could not be saved. Details are in the log file:\n{AppLog.LogFilePath}",
                "Could not save",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }

        AppLog.Info($"Settings saved. Library videos: {libraryIds.Count}, own videos: {(includeCustom ? _custom.Count : 0)}, " +
                    $"fade {_settings.FadeSeconds:0.0}s ({_settings.TransitionStyle}), picture {_settings.FitMode}, order {_settings.PlayOrder}, " +
                    $"all monitors {_settings.AllMonitors}, muted {_settings.Muted}, volume {_settings.Volume:0.00}");
        return true;
    }

    /// <summary>Starts this same program with /s, exactly the way Windows would start a screen saver.</summary>
    private void StartSaverInNewProcess()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            MessageBox.Show(this, "Could not work out where this program is located.", "Cannot start test",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = exePath, Arguments = "/s /test", UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Error("Could not start the test run", ex);
            MessageBox.Show(this, $"The test could not be started: {ex.Message}", "Cannot start test",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
