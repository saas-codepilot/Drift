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

    // ---- Playlist tab ----

    private readonly ObservableCollection<LibraryItemViewModel> _playlistItems = new();
    private List<string> _playlistOrder = new();

    private void RefreshPlaylistTab()
    {
        if (!_ready)
        {
            return;
        }

        List<LibraryItemViewModel> ready = _library.Items.Where(i => i.State == ItemState.Ready).ToList();
        var ordered = new List<LibraryItemViewModel>();
        foreach (string id in _playlistOrder)
        {
            LibraryItemViewModel? vm = ready.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            if (vm is not null && !ordered.Contains(vm))
            {
                ordered.Add(vm);
            }
        }

        ordered.AddRange(ready.Where(r => !ordered.Contains(r)));
        if (!ordered.SequenceEqual(_playlistItems))
        {
            _playlistItems.Clear();
            foreach (LibraryItemViewModel vm in ordered)
            {
                _playlistItems.Add(vm);
            }
        }

        _playlistOrder = ordered.Select(o => o.Id).ToList();
        EmptyPlaylist.Visibility = ordered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdatePlaylistSummary();
        bool shuffle = ShuffleCheck.IsChecked == true;
        PlaylistShuffle.IsChecked = shuffle;
        PlaylistSequential.IsChecked = !shuffle;
    }

    private void UpdatePlaylistSummary()
    {
        int downloaded = _playlistItems.Count;
        int inList = _playlistItems.Count(i => i.IsSelected);
        PlaylistSummary.Text = downloaded == 0
            ? "No downloaded videos yet."
            : $"{inList} of {downloaded} downloaded videos are in the playlist.";
    }

    private List<string> OrderedSelectedIds()
    {
        var selected = _library.SelectedReadyIds().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = _playlistOrder.Where(selected.Contains).ToList();
        result.AddRange(selected.Where(id => !result.Contains(id, StringComparer.OrdinalIgnoreCase)));
        return result;
    }

    private void OnPlaylistSelectAll(object sender, RoutedEventArgs e)
    {
        foreach (LibraryItemViewModel vm in _playlistItems) { vm.IsSelected = true; }
        UpdatePlaylistSummary();
    }

    private void OnPlaylistSelectNone(object sender, RoutedEventArgs e)
    {
        foreach (LibraryItemViewModel vm in _playlistItems) { vm.IsSelected = false; }
        UpdatePlaylistSummary();
    }

    private void MovePlaylistItem(int delta)
    {
        int i = PlaylistList.SelectedIndex;
        int j = i + delta;
        if (i < 0 || j < 0 || j >= _playlistItems.Count)
        {
            return;
        }

        _playlistItems.Move(i, j);
        _playlistOrder = _playlistItems.Select(o => o.Id).ToList();
        PlaylistList.SelectedIndex = j;
    }

    private void OnPlaylistMoveUp(object sender, RoutedEventArgs e) => MovePlaylistItem(-1);

    private void OnPlaylistMoveDown(object sender, RoutedEventArgs e) => MovePlaylistItem(1);

    private void OnPlaylistModeChecked(object sender, RoutedEventArgs e)
    {
        if (_ready && ReferenceEquals(sender, PlaylistShuffle) != (ShuffleCheck.IsChecked == true))
        {
            ShuffleCheck.IsChecked = ReferenceEquals(sender, PlaylistShuffle);
        }
    }

    private void OnPlaylistSave(object sender, RoutedEventArgs e)
    {
        if (TrySave())
        {
            PlaylistSummary.Text += "  Saved.";
        }
    }

    private void ApplySort()
    {
        if (!_ready)
        {
            return;
        }

        _view.SortDescriptions.Clear();
        void Add(string prop, ListSortDirection dir = ListSortDirection.Ascending) => _view.SortDescriptions.Add(new SortDescription(prop, dir));
        switch ((SortKey)Math.Max(0, SortBox.SelectedIndex))
        {
            case SortKey.TitleAZ: Add(nameof(LibraryItemViewModel.Title)); break;
            case SortKey.Longest: Add(nameof(LibraryItemViewModel.DurationSeconds), ListSortDirection.Descending); break;
            case SortKey.Shortest: Add(nameof(LibraryItemViewModel.DurationSeconds)); break;
            case SortKey.LargestFile: Add(nameof(LibraryItemViewModel.SizeBytes), ListSortDirection.Descending); break;
            case SortKey.SmallestFile: Add(nameof(LibraryItemViewModel.SizeBytes)); break;
            case SortKey.HighestResolution: Add(nameof(LibraryItemViewModel.PixelWidth), ListSortDirection.Descending); break;
            case SortKey.FavouritesFirst: Add(nameof(LibraryItemViewModel.IsFavorite), ListSortDirection.Descending); Add(nameof(LibraryItemViewModel.Title)); break;
        }
    }

    private void OnViewModeChanged()
    {
        bool list = ViewBox.SelectedIndex == 1;
        LibraryList.ItemTemplate = (DataTemplate)FindResource(list ? "RowTemplate" : "CardTemplate");
        LibraryList.ItemsPanel = (ItemsPanelTemplate)FindResource(list ? "ListPanel" : "GridPanel");
    }

    private bool _syncingTheme;

    /// <summary>The header's Dark/Light switch shows the plain choice; when a custom theme is active neither side is lit.</summary>
    private void SyncThemeRadios()
    {
        _syncingTheme = true;
        try
        {
            bool custom = Appearance.AppearanceService.Shared.Active is not null;
            ThemeDarkRadio.IsChecked = !custom && _settings.Theme != ThemeManager.Light;
            ThemeLightRadio.IsChecked = !custom && _settings.Theme == ThemeManager.Light;
        }
        finally
        {
            _syncingTheme = false;
        }
    }

    /// <summary>Dark/Light switch: restyles the whole app at once and remembers the choice without touching other unsaved edits. Choosing one leaves any custom theme.</summary>
    private void OnThemeChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingTheme || sender is not RadioButton { Tag: string name })
        {
            return;
        }

        Appearance.AppearanceService.Shared.UseBuiltIn(name);
        _settings.Theme = ThemeManager.Normalize(name);
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LibraryItemViewModel.State):
                RefreshViews();
                UpdateDownloadedNote();
                break;
            case nameof(LibraryItemViewModel.IsFavorite):
                RefreshViews();
                break;
            case nameof(LibraryItemViewModel.IsSelected):
                UpdatePlaylistSummary();
                break;
            case nameof(LibraryItemViewModel.MarkedForDownload):
            case nameof(LibraryItemViewModel.CanMark):
                UpdateSelectionText();
                break;
        }
    }

    private void RefreshViews()
    {
        if (!_ready)
        {
            return;
        }

        _view.Refresh();
        _downloadedView.Refresh();
        EmptyLibrary.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        int total = _library.Items.Count;
        int hidden = _library.Items.Count(i => i.IsRejected && i.State != ItemState.Ready);
        ResultCount.Text = $"Showing {_view.Count} of {total} videos" + (hidden > 0 && !_filter.ShowRejected ? $" ({hidden} hidden as not recommended)" : "");
        UpdateSelectionText();
        RefreshPlaylistTab();
    }

    private void UpdateDownloadedNote()
    {
        List<LibraryItemViewModel> ready = _library.Items.Where(i => i.State == ItemState.Ready).ToList();
        EmptyDownloaded.Visibility = ready.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DownloadedNote.Text = ready.Count == 0
            ? "Nothing downloaded yet. Preview and download videos on the Discover tab."
            : $"{ready.Count} video(s) on this PC, {VideoSupport.FormatFileSize(ready.Sum(i => i.SizeBytes))}. They play offline. Tick the ones that should be in the screen saver playlist.";
    }

    private void UpdateSelectionText()
    {
        SelectionSummary s = DownloadSelection.Summarize(_library.Items);
        SelectionText.Text = s.Count == 0
            ? "No videos selected"
            : $"{s.Count} selected  -  {VideoSupport.FormatFileSize(s.TotalBytes)}" + (s.UnknownSizeCount > 0 ? " (some sizes unknown)" : "");
        DownloadSelectedButton.IsEnabled = s.Count > 0;
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        foreach (LibraryItemViewModel v in _view.Cast<LibraryItemViewModel>().Where(v => v.CanMark))
        {
            v.MarkedForDownload = true;
        }
    }

    private void OnDeselectAllClick(object sender, RoutedEventArgs e)
    {
        foreach (LibraryItemViewModel v in _library.Items)
        {
            v.MarkedForDownload = false;
        }
    }

    private async void OnDownloadSelectedClick(object sender, RoutedEventArgs e)
    {
        SelectionSummary summary = DownloadSelection.Summarize(_library.Items);
        if (summary.Count == 0)
        {
            MessageBox.Show(this, summary.Skipped.Count > 0 ? "None of the ticked videos can be downloaded:\n" + string.Join("\n", summary.Skipped.Take(8)) : "Tick the videos you want first.",
                "Nothing to download", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Nothing starts until the person confirms the summary.
        if (MessageBox.Show(this, DownloadSelection.ConfirmText(summary), "Download selected videos", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        await DownloadManyAsync(summary.ToDownload);
    }

    private async void OnRetryFailedClick(object sender, RoutedEventArgs e)
    {
        List<LibraryItemViewModel> failed = _library.Items.Where(i => i.State == ItemState.Failed && i.CanDownload && i.HasVerifiedSource).ToList();
        if (failed.Count == 0)
        {
            MessageBox.Show(this, "No failed downloads to retry.", "Retry failed", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await DownloadManyAsync(failed);
    }

    private async Task DownloadManyAsync(IReadOnlyList<LibraryItemViewModel> items)
    {
        foreach (LibraryItemViewModel v in items)
        {
            v.MarkedForDownload = false;
        }

        // Each card queues itself; the service runs them one after another.
        await Task.WhenAll(items.Select(v => _library.DownloadAsync(v)));
        UpdateStorageText();
        UpdateSelectionText();
    }

    private void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { CanPreview: true } item)
        {
            new PreviewWindow(item, _library.LocalPathOf(item), async v =>
            {
                await _library.DownloadAsync(v);
                UpdateStorageText();
            }) { Owner = this }.ShowDialog();
        }
    }

    private void UpdateStorageText()
    {
        StorageText.Text = _library.StorageText;
        UpdateStorageManager();
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            bool now = !item.IsFavorite;
            item.IsFavorite = now;
            SettingsStore.Update(s =>
            {
                s.FavoriteIds.RemoveAll(i => string.Equals(i, item.Id, StringComparison.OrdinalIgnoreCase));
                if (now)
                {
                    s.FavoriteIds.Add(item.Id);
                }
            });
        }
    }

    // ---- storage manager (Downloads tab) ----

    private void UpdateStorageManager()
    {
        if (StorageSummary is null)
        {
            return;
        }

        long used = _library.TotalBytes();
        long free = _library.FreeSpaceBytes();
        (int partCount, long partBytes) = _library.Incomplete();
        string freeText = free >= 0 ? VideoSupport.FormatFileSize(free) + " free on this drive" : "free space unknown";
        StorageSummary.Text = $"{VideoSupport.FormatFileSize(used)} of downloaded videos  \u00B7  {freeText}"
                              + (partCount > 0 ? $"  \u00B7  {partCount} unfinished download(s) using {VideoSupport.FormatFileSize(partBytes)}" : "");
        ClearIncompleteButton.IsEnabled = partCount > 0 && !_library.AnyBusy;
        DeleteAllButton.IsEnabled = (used > 0 || partCount > 0) && !_library.AnyBusy;
    }

    private void OnClearIncompleteClick(object sender, RoutedEventArgs e)
    {
        int n = _library.ClearIncomplete();
        UpdateStorageText();
        RefreshViews();
        MessageBox.Show(this, n == 0 ? "Nothing was removed." : $"Removed {n} unfinished download(s). Finished videos were not touched.", "Storage", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnDeleteAllClick(object sender, RoutedEventArgs e)
    {
        if (_library.AnyBusy)
        {
            MessageBox.Show(this, "A download is running. Cancel it first.", "Storage", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        MessageBoxResult answer = MessageBox.Show(this,
            $"Delete all downloaded videos ({VideoSupport.FormatFileSize(_library.TotalBytes())}) and unfinished downloads from this PC?\n\nYour own videos (My Library) and your settings are not touched. You can download the videos again later.",
            "Delete all downloads", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes)
        {
            int n = _library.DeleteAllDownloads();
            AppLog.Info($"Deleted all downloads ({n} videos) from the storage manager.");
            UpdateStorageText();
            UpdateDownloadedNote();
            RefreshViews();
        }
    }

    private void OnTestConnectionClick(object sender, RoutedEventArgs e)
    {
        new DiagnosticsWindow { Owner = this }.ShowDialog();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshInfoAsync();

    private async Task RefreshInfoAsync()
    {
        RefreshNote.Text = "Checking the sources for sizes and licences...";
        try
        {
            bool reached = await _library.RefreshInfoAsync(_refreshCts.Token);
            RefreshNote.Text = reached && _library.LastRefreshNote is { } saved
                ? saved
                : reached
                ? "Information is up to date."
                : "Could not get information from the source: " + _library.LastRefreshError + " (Saved information is shown; downloaded videos still play.)";
        }
        catch (OperationCanceledException)
        {
            // The window is closing.
        }
        catch (Exception ex)
        {
            AppLog.Error("Refreshing the library information failed", ex);
            RefreshNote.Text = "Could not refresh the information: " + ex.Message;
        }
    }

    private static LibraryItemViewModel? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as LibraryItemViewModel;

    private async void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            await _library.DownloadAsync(item);
            UpdateStorageText();
            UpdateSelectionText();
        }
    }

    private void OnCancelDownloadClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            _library.Cancel(item);
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            _library.Delete(item);
            UpdateStorageText();
        }
    }

    private void OnSourcePageClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { PageUrl.Length: > 0 } item)
        {
            OpenWithShell(item.PageUrl);
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_library.FolderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not create the downloads folder", ex);
        }

        OpenWithShell(_library.FolderPath);
    }

    private void OpenWithShell(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Error("Could not open " + target, ex);
            MessageBox.Show(this, "Could not open it: " + ex.Message, "Cannot open", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---- My videos tab ----

    private void OnAddCustomClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose videos for the screen saver",
            Filter = MediaFormats.OpenFileDialogFilter,
            CheckFileExists = true,
            Multiselect = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            foreach (string file in dialog.FileNames)
            {
                if (!_custom.Any(c => string.Equals(c.Path, file, StringComparison.OrdinalIgnoreCase)))
                {
                    _custom.Add(new LocalVideoItem(file));
                }
            }

            RefreshCustomStatus();
        }
    }

    private void OnRemoveCustomClick(object sender, RoutedEventArgs e)
    {
        foreach (LocalVideoItem item in CustomList.SelectedItems.Cast<LocalVideoItem>().ToList())
        {
            _custom.Remove(item);
        }

        RefreshCustomStatus();
    }

    private void OnPreviewLocalClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not LocalVideoItem item)
        {
            return;
        }

        item.Refresh();
        RefreshCustomStatus();
        if (item.IsProblem)
        {
            MessageBox.Show(this, item.StatusText, "Cannot preview " + item.FileName, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var entry = new CatalogItem
        {
            Id = "file:" + item.Path,
            Title = item.FileName,
            Category = "Your file",
            Description = item.Folder,
        };
        new PreviewWindow(new LibraryItemViewModel(entry, null), item.Path, _ => Task.CompletedTask) { Owner = this }.ShowDialog();
    }

    private void OnRemoveLocalRowClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LocalVideoItem item)
        {
            _custom.Remove(item);
            RefreshCustomStatus();
        }
    }

    private void OnRemoveMissingClick(object sender, RoutedEventArgs e)
    {
        foreach (LocalVideoItem item in _custom.Where(c => c.Status == LocalFileStatus.Missing).ToList())
        {
            _custom.Remove(item);
        }

        RefreshCustomStatus();
    }

    private void OnLocalFavoriteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LocalVideoItem item)
        {
            bool now = !item.IsFavorite;
            item.IsFavorite = now;
            SettingsStore.Update(s =>
            {
                s.FavoriteLocalPaths.RemoveAll(p => string.Equals(p, item.Path, StringComparison.OrdinalIgnoreCase));
                if (now)
                {
                    s.FavoriteLocalPaths.Add(item.Path);
                }
            });
        }
    }

    /// <summary>Checks every personal file again, so a file moved or deleted since the list was shown is flagged.</summary>
    private void RecheckCustomFiles()
    {
        foreach (LocalVideoItem item in _custom)
        {
            item.Refresh();
        }

        RefreshCustomStatus();
    }

    private void RefreshCustomStatus()
    {
        var problems = _custom.Where(c => c.IsProblem).Select(c => (Path: c.Path, Problem: c.StatusText)).ToList();
        EmptyCustom.Visibility = _custom.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int missing = _custom.Count(c => c.Status == LocalFileStatus.Missing);
        RemoveMissingButton.Visibility = missing > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_custom.Count == 0)
        {
            CustomStatus.Text = "No videos added.";
            CustomStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        }
        else if (problems.Count == 0)
        {
            CustomStatus.Text = $"{_custom.Count} video(s) ready. If Windows cannot play one, the saver logs the reason and skips it.";
            CustomStatus.SetResourceReference(TextBlock.ForegroundProperty, "Ok");
        }
        else
        {
            CustomStatus.Text = $"{_custom.Count - problems.Count} of {_custom.Count} video(s) ready. Problem: {Path.GetFileName(problems[0].Path)} - {problems[0].Problem}";
            CustomStatus.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        }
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
