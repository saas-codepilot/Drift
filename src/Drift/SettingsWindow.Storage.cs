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
}
