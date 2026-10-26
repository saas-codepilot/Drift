using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace MacAerialScreenSaver;

/// <summary>Lets the user choose the video file, mute audio, and try the saver.</summary>
public partial class SettingsWindow : Window
{
    private readonly SaverSettings _settings;
    private string? _selectedPath;

    public SettingsWindow()
    {
        InitializeComponent();

        _settings = SettingsStore.Load();
        _selectedPath = _settings.VideoPaths.FirstOrDefault();

        MuteCheck.IsChecked = _settings.Muted;
        VolumeSlider.Value = _settings.Volume;
        VolumeSlider.IsEnabled = !_settings.Muted;

        // Hooked up after the initial values are set, so setting them does not trigger the handler.
        MuteCheck.Checked += OnMuteChanged;
        MuteCheck.Unchecked += OnMuteChanged;

        RefreshVideoStatus();
    }

    private void OnMuteChanged(object sender, RoutedEventArgs e)
    {
        VolumeSlider.IsEnabled = MuteCheck.IsChecked != true;
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a video for the screen saver",
            Filter = VideoSupport.OpenFileDialogFilter,
            CheckFileExists = true,
            Multiselect = false,
        };

        TrySetInitialFolder(dialog);

        if (dialog.ShowDialog(this) == true)
        {
            _selectedPath = dialog.FileName;
            RefreshVideoStatus();
        }
    }

    private void TrySetInitialFolder(OpenFileDialog dialog)
    {
        try
        {
            string? folder = string.IsNullOrWhiteSpace(_selectedPath) ? null : Path.GetDirectoryName(_selectedPath);
            if (folder is not null && Directory.Exists(folder))
            {
                dialog.InitialDirectory = folder;
            }
        }
        catch (ArgumentException)
        {
            // Bad stored path: just let the dialog open in its default folder.
        }
    }

    private void RefreshVideoStatus()
    {
        VideoPathBox.Text = _selectedPath ?? string.Empty;

        VideoCheckResult result = VideoSupport.Check(_selectedPath);
        if (result == VideoCheckResult.Ok)
        {
            string size = VideoSupport.FormatFileSize(new FileInfo(_selectedPath!).Length);
            VideoStatusText.Text = $"Ready ({size}). If Windows cannot play it, the saver will show an error message and log the details.";
            VideoStatusText.Foreground = Brushes.DarkGreen;
        }
        else
        {
            VideoStatusText.Text = VideoSupport.Describe(result);
            VideoStatusText.Foreground = Brushes.Firebrick;
        }
    }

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

    private void OnTrialClick(object sender, RoutedEventArgs e)
    {
        var window = new Trial.TrialWindow { Owner = this };
        window.ShowDialog();
    }

    private bool TrySave()
    {
        VideoCheckResult result = VideoSupport.Check(_selectedPath);
        if (result != VideoCheckResult.Ok)
        {
            MessageBox.Show(
                this,
                VideoSupport.Describe(result),
                "Choose a video first",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        _settings.VideoPaths = new List<string> { _selectedPath! };
        _settings.Muted = MuteCheck.IsChecked == true;
        _settings.Volume = VolumeSlider.Value;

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

        AppLog.Info($"Settings saved. Video: {_selectedPath}, muted: {_settings.Muted}, volume: {_settings.Volume:0.00}");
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
            Process.Start(new ProcessStartInfo { FileName = exePath, Arguments = "/s", UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Error("Could not start the test run", ex);
            MessageBox.Show(this, $"The test could not be started: {ex.Message}", "Cannot start test",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
