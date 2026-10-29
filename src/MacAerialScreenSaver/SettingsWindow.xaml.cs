using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MacAerialScreenSaver.Library;
using Microsoft.Win32;

namespace MacAerialScreenSaver;

/// <summary>Library of downloadable videos, the user's own videos, and playback options.</summary>
public partial class SettingsWindow : Window
{
    private const string AllCategories = "All categories";

    private readonly SaverSettings _settings;
    private readonly LibraryService _library;
    private readonly ObservableCollection<string> _custom;
    private readonly CancellationTokenSource _refreshCts = new();
    private readonly ScreenSaverRegistration _scr = ScreenSaverRegistration.CreateDefault();
    private static readonly int[] IdleChoices = { 1, 2, 3, 5, 10, 15, 20, 30, 60 };

    public SettingsWindow()
    {
        InitializeComponent();

        _settings = SettingsStore.Load();
        _library = LibraryService.CreateDefault(_settings.LibraryVideoIds);
        _custom = new ObservableCollection<string>(_settings.VideoPaths);

        // Library tab
        var categories = new List<string> { AllCategories };
        categories.AddRange(_library.Categories);
        CategoryBox.ItemsSource = categories;
        CategoryBox.SelectedIndex = 0;
        ShowCategory(AllCategories);
        CategoryBox.SelectionChanged += (_, _) => ShowCategory(CategoryBox.SelectedItem as string ?? AllCategories);
        UpdateStorageText();

        // My videos tab
        CustomList.ItemsSource = _custom;
        IncludeCustomCheck.IsChecked = _settings.IncludeCustomVideos;
        RefreshCustomStatus();

        // Playback tab
        FadeSlider.Value = Math.Round(_settings.FadeSeconds * 2) / 2;
        UpdateFadeLabel();
        FadeSlider.ValueChanged += (_, _) => UpdateFadeLabel();
        FillRadio.IsChecked = _settings.FillScreen;
        FitRadio.IsChecked = !_settings.FillScreen;
        ShuffleCheck.IsChecked = _settings.Shuffle;
        AllMonitorsCheck.IsChecked = _settings.AllMonitors;
        MuteCheck.IsChecked = _settings.Muted;
        VolumeSlider.Value = _settings.Volume;
        VolumeSlider.IsEnabled = !_settings.Muted;

        // Windows screen saver tab
        IdleBox.ItemsSource = IdleChoices;
        IdleBox.SelectedItem = IdleChoices.OrderBy(c => Math.Abs(c - _settings.IdleMinutes)).First();
        RefreshScrStatus();

        // Hooked up after the initial values are set, so setting them does not trigger the handler.
        MuteCheck.Checked += OnMuteChanged;
        MuteCheck.Unchecked += OnMuteChanged;

        Loaded += async (_, _) => await RefreshInfoAsync();
        Closing += (_, _) =>
        {
            // A download that is still running is stopped; its partial file is kept so it can be resumed.
            _refreshCts.Cancel();
            _library.CancelAll();
        };
    }

    // ---- Library tab ----

    private void ShowCategory(string category)
    {
        LibraryList.ItemsSource = category == AllCategories
            ? _library.Items.ToList()
            : _library.Items.Where(i => string.Equals(i.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void UpdateStorageText() => StorageText.Text = _library.StorageText;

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
                if (!_custom.Contains(file, StringComparer.OrdinalIgnoreCase))
                {
                    _custom.Add(file);
                }
            }

            RefreshCustomStatus();
        }
    }

    private void OnRemoveCustomClick(object sender, RoutedEventArgs e)
    {
        foreach (string file in CustomList.SelectedItems.Cast<string>().ToList())
        {
            _custom.Remove(file);
        }

        RefreshCustomStatus();
    }

    private void RefreshCustomStatus()
    {
        var problems = _custom.Select(p => (Path: p, Problem: MediaFormats.Problem(p))).Where(x => x.Problem is not null).ToList();
        if (_custom.Count == 0)
        {
            CustomStatus.Text = "No videos added.";
            CustomStatus.Foreground = Brushes.Gray;
        }
        else if (problems.Count == 0)
        {
            CustomStatus.Text = $"{_custom.Count} video(s) ready. If Windows cannot play one, the saver logs the reason and skips it.";
            CustomStatus.Foreground = Brushes.DarkGreen;
        }
        else
        {
            CustomStatus.Text = $"{_custom.Count - problems.Count} of {_custom.Count} video(s) ready. Problem: {Path.GetFileName(problems[0].Path)} - {problems[0].Problem}";
            CustomStatus.Foreground = Brushes.Firebrick;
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

    private int SelectedIdleMinutes => IdleBox.SelectedItem is int m ? m : 5;

    private void RefreshScrStatus()
    {
        ScreenSaverStatus status = _scr.GetStatus();
        ScrStatusText.Text = status.Describe();
        ScrStatusText.Foreground = status.IsThisApp && status.Active && status.FileExists ? Brushes.DarkGreen : Brushes.Black;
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
        ScrResultText.Foreground = result.Ok ? Brushes.DarkGreen : Brushes.Firebrick;
        RefreshScrStatus();
    }

    private void OnRemoveScrClick(object sender, RoutedEventArgs e)
    {
        RegistrationResult result = _scr.Remove();
        ScrResultText.Text = result.Message;
        ScrResultText.Foreground = result.Ok ? Brushes.DarkGreen : Brushes.Firebrick;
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
        Close();
    }

    private bool TrySave()
    {
        List<string> libraryIds = _library.SelectedReadyIds().ToList();
        bool includeCustom = IncludeCustomCheck.IsChecked == true;
        bool anyCustom = includeCustom && _custom.Any(p => MediaFormats.Problem(p) is null);

        if (libraryIds.Count == 0 && !anyCustom)
        {
            MessageBox.Show(
                this,
                "Nothing to play yet. On the Library tab, download a video and tick 'Use in screen saver', or add your own video on the My videos tab.",
                "Choose a video first",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        _settings.LibraryVideoIds = libraryIds;
        _settings.VideoPaths = _custom.ToList();
        _settings.IncludeCustomVideos = includeCustom;
        _settings.FadeSeconds = FadeSlider.Value;
        _settings.FillScreen = FillRadio.IsChecked == true;
        _settings.Shuffle = ShuffleCheck.IsChecked == true;
        _settings.AllMonitors = AllMonitorsCheck.IsChecked == true;
        _settings.Muted = MuteCheck.IsChecked == true;
        _settings.Volume = VolumeSlider.Value;
        _settings.IdleMinutes = SelectedIdleMinutes;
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
                    $"fade {_settings.FadeSeconds:0.0}s, fill {_settings.FillScreen}, shuffle {_settings.Shuffle}, " +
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
