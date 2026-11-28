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
}
