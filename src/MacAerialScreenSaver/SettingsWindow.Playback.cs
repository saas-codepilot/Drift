using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using MacAerialScreenSaver.Library;
using MacAerialScreenSaver.Playback;

namespace MacAerialScreenSaver;

/// <summary>The cinematic playback settings: transitions, picture, quality list, audio, shuffle and recovery.</summary>
public partial class SettingsWindow
{
    private readonly PlayHistory _history = PlayHistory.Load();
    private readonly ObservableCollection<PlaybackVideoRow> _videoRows = new();
    private readonly HashSet<string> _silent = new(StringComparer.OrdinalIgnoreCase);
    private readonly TransitionPreview _transitionPreview = new();
    private bool _playbackReady;

    private void InitPlaybackStudio()
    {
        foreach (TransitionStyle t in TransitionStyles.All)
        {
            TransitionBox.Items.Add(new ComboBoxItem { Content = t.Name, Tag = t.Id });
        }

        foreach ((string id, string name, _) in DisplayModes.All)
        {
            DisplayBox.Items.Add(new ComboBoxItem { Content = name, Tag = id });
        }

        SelectByTag(TransitionBox, _settings.TransitionStyle);
        SelectByTag(DisplayBox, _settings.FitMode);
        SelectByTag(OrderBox, _settings.PlayOrder);
        SelectNearestByTag(MinClipBox, _settings.MinClipSeconds);
        SelectNearestByTag(MaxClipBox, _settings.MaxClipSeconds);

        BindSlider(CropXSlider, CropXLabel, _settings.CropX, v => $"{v:0}%");
        BindSlider(CropYSlider, CropYLabel, _settings.CropY, v => $"{v:0}%");
        BindSlider(BrightnessSlider, BrightnessLabel, _settings.Brightness, v => $"{v:0}%");
        BindSlider(ContrastSlider, ContrastLabel, _settings.Contrast, v => $"{v:0}%");
        BindSlider(SaturationSlider, SaturationLabel, _settings.Saturation, v => $"{v:0}%");
        BindSlider(WarmthSlider, WarmthLabel, _settings.Warmth, v => v <= 0 ? "Off" : $"{v:0}%");
        BindSlider(SpeedSlider, SpeedLabel, _settings.PlaybackSpeed, v => Math.Abs(v - 1) < 0.001 ? "Normal" : $"{v:0.00}x");

        AudioFadeCheck.IsChecked = _settings.AudioFade;
        AutoRecoverCheck.IsChecked = _settings.AutoRecover;
        PreviewHost.Content = _transitionPreview;
        foreach (string id in _settings.SilentVideoIds)
        {
            _silent.Add(id);
        }

        TransitionBox.SelectionChanged += (_, _) => UpdatePlaybackHints();
        DisplayBox.SelectionChanged += (_, _) => UpdatePlaybackHints();
        OrderBox.SelectionChanged += (_, _) => UpdatePlaybackHints();
        ShuffleCheck.Checked += (_, _) => UpdatePlaybackHints();
        ShuffleCheck.Unchecked += (_, _) => UpdatePlaybackHints();
        FadeSlider.ValueChanged += (_, _) => UpdatePlaybackHints();
        VolumeSlider.ValueChanged += (_, _) => UpdatePlaybackHints();
        MuteCheck.Checked += (_, _) => UpdatePlaybackHints();
        MuteCheck.Unchecked += (_, _) => UpdatePlaybackHints();
        Activated += (_, _) =>
        {
            if (_playbackReady)
            {
                BuildVideoRows();
            }
        };

        _playbackReady = true;
        UpdatePlaybackHints();
        BuildVideoRows();
    }

    private static void SelectByTag(ComboBox box, string tag)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, tag, StringComparison.OrdinalIgnoreCase))
                           ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }

    private static void SelectNearestByTag(ComboBox box, int value)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().OrderBy(i => Math.Abs(int.Parse((string)i.Tag, System.Globalization.CultureInfo.InvariantCulture) - value)).FirstOrDefault();
    }

    private static int TagValue(ComboBox box) =>
        box.SelectedItem is ComboBoxItem { Tag: string t } && int.TryParse(t, out int v) ? v : 0;

    private static string TagText(ComboBox box, string fallback) =>
        box.SelectedItem is ComboBoxItem { Tag: string t } ? t : fallback;

    private static void BindSlider(Slider slider, TextBlock label, double value, Func<double, string> format)
    {
        slider.Value = Math.Clamp(value, slider.Minimum, slider.Maximum);
        label.Text = format(slider.Value);
        slider.ValueChanged += (_, _) => label.Text = format(slider.Value);
    }

    private void UpdatePlaybackHints()
    {
        if (!_playbackReady)
        {
            return;
        }

        string transition = TagText(TransitionBox, TransitionStyles.Crossfade);
        TransitionHint.Text = TransitionStyles.All.First(t => t.Id == TransitionStyles.Normalize(transition)).Description;
        FadeSlider.IsEnabled = transition != TransitionStyles.Cut;
        if (transition == TransitionStyles.Cut)
        {
            FadeLabel.Text = "Not used";
        }
        else
        {
            UpdateFadeLabel();
        }

        string mode = DisplayModes.Normalize(TagText(DisplayBox, DisplayModes.Fill), true);
        DisplayHint.Text = DisplayModes.All.First(m => m.Id == mode).Description;
        bool crops = mode is DisplayModes.Fill or DisplayModes.SmartCrop;
        CropXSlider.IsEnabled = crops;
        CropYSlider.IsEnabled = crops;

        bool shuffle = ShuffleCheck.IsChecked == true;
        OrderBox.IsEnabled = shuffle;
        OrderHint.Text = !shuffle
            ? "Videos play in the order of your playlist, then start again."
            : TagText(OrderBox, PlayOrders.Smart) == PlayOrders.Smart
                ? "Plays every video once before any repeats, avoids videos shown recently (also between sessions) and never puts the same one twice in a row."
                : "Plays every video once in a random order before any repeats.";

        var preview = new SaverSettings { Muted = MuteCheck.IsChecked == true, Volume = VolumeSlider.Value, SilentVideoIds = _silent.ToList() };
        AudioState.Text = AudioPlan.StateText(preview);
    }

    private void BuildVideoRows()
    {
        foreach (PlaybackVideoRow row in _videoRows)
        {
            if (row.Silent)
            {
                _silent.Add(row.Id);
            }
            else
            {
                _silent.Remove(row.Id);
            }
        }

        _videoRows.Clear();
        foreach (LibraryItemViewModel vm in _library.Items.Where(i => i.State == ItemState.Ready))
        {
            ClipQuality? q = vm.Quality;
            _videoRows.Add(PlaybackVideoRow.Create(vm.Id, vm.Title, _library.LocalPathOf(vm), vm.PixelWidth, vm.PixelHeight, q?.Fps ?? 0, q?.Codec, _history, _silent.Contains(vm.Id)));
        }

        foreach (LocalVideoItem item in _custom)
        {
            string id = "file:" + item.Path;
            _videoRows.Add(PlaybackVideoRow.Create(id, item.FileName, item.Path, 0, 0, 0, null, _history, _silent.Contains(id)));
        }

        VideoRows.ItemsSource = _videoRows;
        VideoRowsEmpty.Visibility = _videoRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Copies the playback controls into the settings object (called when saving).</summary>
    private void SavePlaybackStudio()
    {
        _settings.TransitionStyle = TransitionStyles.Normalize(TagText(TransitionBox, TransitionStyles.Crossfade));
        _settings.FitMode = TagText(DisplayBox, DisplayModes.Fill);
        _settings.PlayOrder = TagText(OrderBox, PlayOrders.Smart);
        _settings.MinClipSeconds = TagValue(MinClipBox);
        _settings.MaxClipSeconds = TagValue(MaxClipBox);
        _settings.CropX = CropXSlider.Value;
        _settings.CropY = CropYSlider.Value;
        _settings.Brightness = BrightnessSlider.Value;
        _settings.Contrast = ContrastSlider.Value;
        _settings.Saturation = SaturationSlider.Value;
        _settings.Warmth = WarmthSlider.Value;
        _settings.PlaybackSpeed = SpeedSlider.Value;
        _settings.AudioFade = AudioFadeCheck.IsChecked == true;
        _settings.AutoRecover = AutoRecoverCheck.IsChecked == true;
        foreach (PlaybackVideoRow row in _videoRows)
        {
            if (row.Silent)
            {
                _silent.Add(row.Id);
            }
            else
            {
                _silent.Remove(row.Id);
            }
        }

        _settings.SilentVideoIds = _silent.ToList();
    }

    private void OnPreviewTransitionClick(object sender, RoutedEventArgs e) =>
        _transitionPreview.Play(TagText(TransitionBox, TransitionStyles.Crossfade), FadeSlider.Value);

    private void OnResetLookClick(object sender, RoutedEventArgs e)
    {
        BrightnessSlider.Value = 100;
        ContrastSlider.Value = 100;
        SaturationSlider.Value = 100;
        WarmthSlider.Value = 0;
        CropXSlider.Value = 50;
        CropYSlider.Value = 50;
        SpeedSlider.Value = 1.0;
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        ClearHistoryButton.Content = "Cleared";
    }
}
