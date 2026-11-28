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

public partial class SettingsWindow
{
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
}
