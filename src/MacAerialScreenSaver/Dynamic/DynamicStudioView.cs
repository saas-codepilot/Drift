using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// The Dynamic Studio tab: a preset gallery on the left, a large live preview in the middle and the customisation inspector on the right.
/// It edits dynamic-island.json only. The preview shows the real media session when one is running; otherwise it shows labelled sample data.
/// </summary>
internal sealed class DynamicStudioView : Grid
{
    private sealed record SourceItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly IslandSettings _s;
    private readonly MediaSessionService _service = MediaSessionService.Shared;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DateTime _sampleStart = DateTime.UtcNow;
    private readonly Dictionary<string, Border> _cards = new();
    private IslandView _preview;
    private Border _stage = new();
    private TextBlock _status = new(), _capsText = new();
    private ComboBox _sources = new();
    private Ellipse _dot = new();
    private Canvas _map = new();
    private bool _loading;
    private bool _usingSample;
    private string _sourceKey = "";
    private CheckBox _desktop = new(), _startup = new(), _fullscreen = new(), _border = new(), _shadow = new();
    private TextBox _startHex = new(), _endHex = new(), _styleName = new();
    private Border _startSwatch = new(), _endSwatch = new();
    private WrapPanel _savedPanel = new();
    private TextBlock _desktopNote = new();
    private readonly Dictionary<string, Border> _swatches = new();
    private Slider _angle = new(), _dx = new(), _dy = new();
    private CheckBox _lyricsCheck = new(), _shortcutOn = new();
    private Button _shortcutButton = new();
    private TextBlock _shortcutNote = new();
    private bool _recording;
    private CheckBox _enabled = new(), _expanded = new(), _autoHide = new(), _hideNoMedia = new(), _art = new(), _progress = new(), _src = new();
    private Slider _scale = new(), _opacity = new(), _radius = new(), _seconds = new(), _px = new(), _py = new();

    public DynamicStudioView()
    {
        _s = DesktopIslandController.Shared.Settings; // shared with the running desktop Island, so edits show up there live
        _preview = new IslandView(_s, PreviewSend, ChooseSource) { SendVolume = PreviewVolume };
        _preview.LyricsSource = track => LyricsService.Shared.Request(track, _s.ShowLyrics, DateTime.UtcNow);
        _preview.SettingsEdited += () => { LoadControls(); QueueSave(); };
        Margin = new Thickness(0);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

        Panel(0, BuildGallery());
        Panel(1, BuildStage());
        Panel(2, BuildInspector());

        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            IslandStore.Save(_s);
        };
        _timer.Tick += (_, _) => RefreshPreview();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _timer.Start();
                DesktopIslandController.Shared.Changed += OnDesktopChanged;
                OnDesktopChanged();
                RefreshPreview();
            }
            else
            {
                _timer.Stop();
                DesktopIslandController.Shared.Changed -= OnDesktopChanged;
            }
        };
        Unloaded += (_, _) => _timer.Stop();
        LoadControls();
    }

    /// <summary>The "Start with Windows" box was changed (it is the same setting as on the Settings tab).</summary>
    public event Action<bool>? StartupRequested;

    /// <summary>Raised when the user asks to try the Island in the real screen saver.</summary>
    public event Action? TestRequested;

    internal IslandSettings Settings => _s;
    internal IslandView Preview => _preview;
    internal int PresetCardCount => _cards.Count;

    private void Panel(int column, UIElement content)
    {
        // GlassPanel is a ContentControl style (the same surface as the Widget Studio panels).
        var panel = new ContentControl { Margin = new Thickness(column == 0 ? 0 : 8, 0, 0, 0), Padding = new Thickness(14), Content = content };
        if (TryFindResource("GlassPanel") is Style glass) panel.Style = glass;
        SetColumn(panel, column);
        Children.Add(panel);
    }

    private TextBlock Title(string text)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 8) };
        if (TryFindResource("SectionTitle") is Style st) t.Style = st;
        return t;
    }

    private TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    // ---- left: preset gallery ----

    private UIElement BuildGallery()
    {
        var root = new DockPanel();
        var head = new StackPanel();
        head.Children.Add(Title("Presets"));
        head.Children.Add(Muted("Pick a look. Your source, position and auto-hide settings stay as they are."));
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var list = new StackPanel();
        foreach (IslandPreset preset in IslandPresets.All)
        {
            var mini = _s.Clone();
            mini.GradientChosenByUser = false; // the gallery shows each preset's own look
            mini.ApplyPreset(preset);
            mini.Scale = 0.72;
            mini.ShowLyrics = false;
            mini.Opacity = 0.95;
            var view = new IslandView(mini, (_, _) => Task.CompletedTask, _ => { }) { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center };
            view.Update(new[] { IslandSample.Create(DateTime.UtcNow) }, IslandSample.Create(DateTime.UtcNow), DateTime.UtcNow, true);

            var text = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var name = new TextBlock { Text = preset.Name, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            text.Children.Add(name);
            text.Children.Add(Muted(preset.Description));

            var stack = new StackPanel();
            stack.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromRgb(0x2A, 0x3A, 0x5C), Color.FromRgb(0x4A, 0x2F, 0x6B), 45), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 14, 8, 14), Child = view });
            stack.Children.Add(text);

            var card = new Border { Child = stack, Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 10), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent, Tag = preset.Key };
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            card.MouseLeftButtonUp += (_, _) => ChoosePreset(preset);
            _cards[preset.Key] = card;
            list.Children.Add(card);
        }

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false });
        return root;
    }

    private void ChoosePreset(IslandPreset preset)
    {
        _s.ApplyPreset(preset);
        LoadControls();
        Edited();
    }

    private void MarkSelectedPreset()
    {
        foreach ((string key, Border card) in _cards)
        {
            if (string.Equals(key, _s.Preset, StringComparison.OrdinalIgnoreCase)) card.SetResourceReference(Border.BorderBrushProperty, "Accent");
            else card.SetResourceReference(Border.BorderBrushProperty, "Line");
        }
    }

    // ---- middle: large live preview ----

    private UIElement BuildStage()
    {
        var root = new DockPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var title = Title("Live preview");
        title.Margin = new Thickness(0);
        DockPanel.SetDock(title, Dock.Left);
        top.Children.Add(title);

        var modes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var compact = new RadioButton { Content = "Compact", GroupName = "islandMode", IsChecked = !_s.StartExpanded, Margin = new Thickness(0, 0, 6, 0) };
        var expanded = new RadioButton { Content = "Expanded", GroupName = "islandMode", IsChecked = _s.StartExpanded };
        if (TryFindResource("ChipRadio") is Style chip)
        {
            compact.Style = chip;
            expanded.Style = chip;
        }

        compact.Checked += (_, _) => _preview.Expanded = false;
        expanded.Checked += (_, _) => _preview.Expanded = true;
        _preview.ExpandedChanged += e => (e ? expanded : compact).IsChecked = true;
        modes.Children.Add(compact);
        modes.Children.Add(expanded);
        top.Children.Add(modes);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 10, 0, 0) };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        _stage = new Border
        {
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromRgb(0x1B, 0x2A, 0x4A), 0), new GradientStop(Color.FromRgb(0x3A, 0x24, 0x5E), 0.55), new GradientStop(Color.FromRgb(0x0F, 0x3B, 0x45), 1),
            }, 35),
            Child = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = _preview, Margin = new Thickness(30) },
            MinHeight = 320,
        };
        root.Children.Add(_stage);
        return root;
    }

    private Task PreviewSend(MediaCommand command, TimeSpan position)
    {
        if (_usingSample) return Task.CompletedTask; // sample data: there is no real app to command
        MediaSessionInfo? s = SourceChooser.Pick(_service.Poll(DateTime.UtcNow), _s.PreferredSourceId);
        return _service.SendAsync(s, command, position);
    }

    private Task PreviewVolume(double level)
    {
        if (_usingSample) return Task.CompletedTask;
        MediaSessionInfo? s = SourceChooser.Pick(_service.Poll(DateTime.UtcNow), _s.PreferredSourceId);
        return _service.SendAsync(s, MediaCommand.Volume, default, level);
    }

    private void ChooseSource(string id)
    {
        _s.PreferredSourceId = id;
        SelectSourceItem();
        QueueSave();
    }

    private void RefreshPreview()
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            IReadOnlyList<MediaSessionInfo> sessions = _service.Poll(now);
            MediaSessionInfo? selected = SourceChooser.Pick(sessions, _s.PreferredSourceId);
            _usingSample = selected is null;
            if (selected is null)
            {
                MediaSessionInfo sample = IslandSample.Create(_sampleStart);
                _preview.Update(new[] { sample }, sample, now, true);
                _status.Text = "No media source is running, so this shows SAMPLE data and the buttons do nothing. Start music or a video in Spotify, Chrome, Edge or a media player to preview the real thing.";
            }
            else
            {
                _preview.Update(sessions, selected, now, false);
                _status.Text = $"Live: {selected.Source} - the buttons and the progress bar control the real app (only what the app supports is enabled).";
            }

            FillSources(sessions, selected);
        }
        catch (Exception ex)
        {
            AppLog.Error("Dynamic Studio: preview update failed", ex);
        }
    }

    // ---- right: inspector ----

    private UIElement BuildInspector()
    {
        var root = new StackPanel();
        root.Children.Add(Title("Customise"));

        root.Children.Add(Section("Modes"));
        _desktop = new CheckBox { Content = "Desktop Mode: float on the Windows desktop", Margin = new Thickness(0, 3, 0, 3) };
        _desktop.SetResourceReference(Control.ForegroundProperty, "Text");
        void DesktopChanged(object s, RoutedEventArgs e)
        {
            if (_loading) return;
            DesktopIslandController.Shared.SetEnabled(_desktop.IsChecked == true);
        }

        _desktop.Checked += DesktopChanged;
        _desktop.Unchecked += DesktopChanged;
        root.Children.Add(_desktop);
        _desktopNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
        _desktopNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_desktopNote);
        _startup = new CheckBox { Content = "Start AeroScape with Windows", Margin = new Thickness(18, 0, 0, 3) };
        _startup.SetResourceReference(Control.ForegroundProperty, "Text");
        _startup.Checked += (_, _) => { if (!_loading) StartupRequested?.Invoke(true); };
        _startup.Unchecked += (_, _) => { if (!_loading) StartupRequested?.Invoke(false); };
        root.Children.Add(_startup);
        _fullscreen = Check("Step aside for full-screen apps and games", v => _s.DesktopHideInFullscreen = v);
        _fullscreen.Margin = new Thickness(18, 0, 0, 6);
        root.Children.Add(_fullscreen);
        _enabled = Check("Screensaver Mode: show the Island in the screen saver", v => _s.Enabled = v);
        root.Children.Add(_enabled);
        root.Children.Add(Muted("Both are off by default and work independently. Desktop Mode also has a tray menu item."));

        root.Children.Add(Section("Media source"));
        _sources = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
        _sources.SelectionChanged += (_, _) =>
        {
            if (_loading || _sources.SelectedItem is not SourceItem item) return;
            _s.PreferredSourceId = item.Id;
            QueueSave();
            RefreshCaps();
        };
        root.Children.Add(_sources);
        _capsText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
        _capsText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_capsText);

        root.Children.Add(Section("Behaviour"));
        _expanded = Check("Start expanded", v => _s.StartExpanded = v);
        root.Children.Add(_expanded);
        _hideNoMedia = Check("Hide while nothing is playing", v => _s.HideWhenNoMedia = v);
        root.Children.Add(_hideNoMedia);
        _autoHide = Check("Auto-hide after a few seconds", v => _s.AutoHide = v);
        root.Children.Add(_autoHide);
        _seconds = SliderRow(root, "Auto-hide after", 3, 60, 1, v => _s.AutoHideSeconds = (int)v, v => v + " s");
        root.Children.Add(Muted("A new track, or moving the mouse, brings it back. Moving the mouse never ends the screen saver."));

        root.Children.Add(Section("Look"));
        _scale = SliderRow(root, "Size", IslandSettings.MinScale, IslandSettings.MaxScale, 0.05, v => _s.Scale = v, v => (int)Math.Round(v * 100) + "%");
        _opacity = SliderRow(root, "Opacity", 0.4, 1, 0.02, v => _s.Opacity = v, v => (int)Math.Round(v * 100) + "%");
        _radius = SliderRow(root, "Corner radius", 6, 40, 1, v => _s.CornerRadius = v, v => ((int)v).ToString());
        _art = Check("Show artwork", v => _s.ShowArtwork = v);
        root.Children.Add(_art);
        _progress = Check("Show progress bar", v => _s.ShowProgress = v);
        root.Children.Add(_progress);
        _src = Check("Show source name and switcher", v => _s.ShowSource = v);
        root.Children.Add(_src);

        root.Children.Add(Section("Lyrics"));
        _lyricsCheck = Check("Show lyrics in the expanded Island", v => _s.ShowLyrics = v);
        root.Children.Add(_lyricsCheck);
        root.Children.Add(Muted("Lyrics come from lrclib.net, a free open lyrics database that needs no account or key. When the expanded Island is open, the song's title, artist, album and length are sent to it to find a match. Lyrics are shown only when title and artist both match; they scroll in time when the source has timestamps and the recording length matches, and otherwise show as plain text. Many songs have no entry."));

        root.Children.Add(Section("Show / hide shortcut"));
        _shortcutOn = new CheckBox { Content = "Use a global shortcut to show and hide the Island", Margin = new Thickness(0, 3, 0, 3) };
        _shortcutOn.SetResourceReference(Control.ForegroundProperty, "Text");
        void ShortcutOnChanged(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            ShowShortcutResult(IslandShortcut.SetEnabled(_s, _shortcutOn.IsChecked == true));
        }

        _shortcutOn.Checked += ShortcutOnChanged;
        _shortcutOn.Unchecked += ShortcutOnChanged;
        root.Children.Add(_shortcutOn);
        var shortcutRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        _shortcutButton = new Button { MinWidth = 150, Padding = new Thickness(12, 4, 12, 4), ToolTip = "Click, then press the new shortcut. Esc cancels." };
        _shortcutButton.Click += (_, _) => BeginRecording();
        _shortcutButton.PreviewKeyDown += OnShortcutKey;
        _shortcutButton.LostKeyboardFocus += (_, _) => EndRecording();
        var shortcutReset = new Button { Content = "Reset", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        shortcutReset.Click += (_, _) => ShowShortcutResult(IslandShortcut.Change(_s, ShortcutSpec.Default), true);
        shortcutRow.Children.Add(_shortcutButton);
        shortcutRow.Children.Add(shortcutReset);
        root.Children.Add(shortcutRow);
        _shortcutNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 4) };
        _shortcutNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_shortcutNote);
        root.Children.Add(Muted("Works while AeroScape runs in the tray (Desktop Mode on or off) and during the screen saver. It only shows or hides the Island; it never stops the saver or the music. It needs Ctrl, Alt or the Windows key in it."));

        root.Children.Add(Section("Gradient"));
        BuildStyleControls(root);

        root.Children.Add(Section("Position - screen saver"));
        _px = SliderRow(root, "Across", 0, 1, 0.01, v => _s.PositionX = v, v => (int)Math.Round(v * 100) + "%");
        _py = SliderRow(root, "Down", 0, 1, 0.01, v => _s.PositionY = v, v => (int)Math.Round(v * 100) + "%");
        root.Children.Add(Section("Position - desktop"));
        _dx = SliderRow(root, "Across", 0, 1, 0.01, v => _s.DesktopX = v, v => (int)Math.Round(v * 100) + "%");
        _dy = SliderRow(root, "Down", 0, 1, 0.01, v => _s.DesktopY = v, v => (int)Math.Round(v * 100) + "%");
        _map = new Canvas { Width = 160, Height = 90, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
        var screen = new Rectangle { Width = 160, Height = 90, RadiusX = 6, RadiusY = 6, StrokeThickness = 1 };
        screen.SetResourceReference(Shape.StrokeProperty, "Line");
        _dot = new Ellipse { Width = 12, Height = 6, Fill = Brushes.DeepSkyBlue };
        _map.Children.Add(screen);
        _map.Children.Add(_dot);
        root.Children.Add(_map);
        var reset = new Button { Content = "Reset position", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 0, 4) };
        reset.Click += (_, _) =>
        {
            _s.PositionX = 0.5;
            _s.PositionY = 0.04;
            _s.DesktopX = 0.5;
            _s.DesktopY = 0.05;
            LoadControls();
            Edited();
        };
        root.Children.Add(reset);
        root.Children.Add(Muted("In the screen saver you can also drag the Island, click it to expand or collapse, and press its X to hide it."));

        var test = new Button { Content = "Try it in the screen saver", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        if (TryFindResource("PrimaryButton") is Style primary) test.Style = primary;
        test.Click += (_, _) =>
        {
            IslandStore.Save(_s);
            TestRequested?.Invoke();
        };
        root.Children.Add(test);

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root, Focusable = false, Padding = new Thickness(0, 0, 8, 0) };
    }

    private TextBlock Section(string text)
    {
        var t = new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private CheckBox Check(string text, Action<bool> set)
    {
        var c = new CheckBox { Content = text, Margin = new Thickness(0, 3, 0, 3) };
        c.SetResourceReference(Control.ForegroundProperty, "Text");
        void Changed(object s, RoutedEventArgs e)
        {
            if (_loading) return;
            set(c.IsChecked == true);
            Edited();
        }

        c.Checked += Changed;
        c.Unchecked += Changed;
        return c;
    }

    private Slider SliderRow(Panel parent, string label, double min, double max, double step, Action<double> set, Func<double, string> format)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, VerticalAlignment = VerticalAlignment.Center };
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        value.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var pill = new Border { Child = value };
        if (TryFindResource("ValuePill") is Style vp) pill.Style = vp;
        pill.MinWidth = 56;
        pill.Margin = new Thickness(10, 0, 0, 0);
        slider.ValueChanged += (_, e) =>
        {
            value.Text = format(e.NewValue);
            if (_loading) return;
            set(e.NewValue);
            UpdateMap();
            Edited();
        };
        SetColumn(name, 0);
        SetColumn(slider, 1);
        SetColumn(pill, 2);
        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(pill);
        parent.Children.Add(grid);
        return slider;
    }

    private void BeginRecording()
    {
        _recording = true;
        _shortcutButton.Content = "Press the new shortcut...";
        _shortcutButton.Focus();
    }

    private void EndRecording()
    {
        if (!_recording) return;
        _recording = false;
        _shortcutButton.Content = _s.ToggleShortcut;
    }

    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            EndRecording();
            return;
        }

        ShortcutSpec? spec = ShortcutSpec.FromKey(key, Keyboard.Modifiers);
        if (spec is null) return; // only modifier keys so far
        _recording = false;
        ShowShortcutResult(IslandShortcut.Change(_s, spec), true);
        _shortcutButton.Content = _s.ToggleShortcut;
    }

    private void ShowShortcutResult(ShortcutResult result, bool showReset = false)
    {
        _shortcutNote.Text = result.Message;
        _shortcutNote.Foreground = result.Ok ? (Brush)TryFindResource("Muted") ?? Brushes.Gray : Brushes.OrangeRed;
        if (showReset) _shortcutButton.Content = _s.ToggleShortcut;
    }

    /// <summary>Test hook: the same path a key press in the recorder takes.</summary>
    internal ShortcutResult ApplyShortcutForTest(ShortcutSpec spec)
    {
        ShortcutResult result = IslandShortcut.Change(_s, spec);
        ShowShortcutResult(result, true);
        return result;
    }

    internal string ShortcutText => _shortcutButton.Content as string ?? "";

    internal string ShortcutNote => _shortcutNote.Text;

    private void LoadControls()
    {
        _loading = true;
        try
        {
            _enabled.IsChecked = _s.Enabled;
            _expanded.IsChecked = _s.StartExpanded;
            _hideNoMedia.IsChecked = _s.HideWhenNoMedia;
            _autoHide.IsChecked = _s.AutoHide;
            _seconds.Value = _s.AutoHideSeconds;
            _scale.Value = _s.Scale;
            _opacity.Value = _s.Opacity;
            _radius.Value = _s.CornerRadius;
            _art.IsChecked = _s.ShowArtwork;
            _progress.IsChecked = _s.ShowProgress;
            _src.IsChecked = _s.ShowSource;
            _lyricsCheck.IsChecked = _s.ShowLyrics;
            _shortcutOn.IsChecked = _s.ToggleShortcutEnabled;
            _shortcutButton.Content = _s.ToggleShortcut;
            _px.Value = _s.PositionX;
            _py.Value = _s.PositionY;
            _dx.Value = _s.DesktopX;
            _dy.Value = _s.DesktopY;
            _desktop.IsChecked = _s.DesktopEnabled;
            _fullscreen.IsChecked = _s.DesktopHideInFullscreen;
            _startup.IsChecked = StartupRegistration.IsEnabled();
            _angle.Value = _s.GradientAngle;
            _border.IsChecked = _s.ShowBorder;
            _shadow.IsChecked = _s.ShowShadow;
            _startHex.Text = _s.GradientStart;
            _endHex.Text = _s.GradientEnd;
        }
        finally
        {
            _loading = false;
        }

        MarkSelectedPreset();
        MarkSwatches();
        RefreshSaved();
        UpdateMap();
    }

    private void OnDesktopChanged()
    {
        _loading = true;
        try
        {
            _desktop.IsChecked = _s.DesktopEnabled;
        }
        finally
        {
            _loading = false;
        }

        bool running = DesktopIslandController.Shared.IsRunning;
        bool tray = !SettingsStore.Load().CloseToTray;
        _desktopNote.Text = (running ? "Running now. It only shows while something is playing (see \"Hide while nothing is playing\")." : "Not running.")
            + (tray ? " Note: 'Close to tray' is off in Settings, so closing AeroScape's window also stops the desktop Island." : " Closing this window keeps AeroScape (and the Island) running in the tray.");
    }

    private void BuildStyleControls(StackPanel root)
    {
        var swatches = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void AddSwatch(string key, string name, Brush fill, Action pick)
        {
            var b = new Border { Width = 38, Height = 26, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 6), Background = fill, BorderThickness = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = name };
            b.SetResourceReference(Border.BorderBrushProperty, "Line");
            b.MouseLeftButtonUp += (_, _) => pick();
            _swatches[key] = b;
            swatches.Children.Add(b);
        }

        AddSwatch(IslandGradients.FromPreset, "Preset surface (flat, no gradient)", new SolidColorBrush(Color.FromRgb(0x20, 0x22, 0x28)), () =>
        {
            _s.GradientKey = IslandGradients.FromPreset;
            _s.GradientChosenByUser = true;
            Edited();
        });
        foreach (IslandGradient g in IslandGradients.All)
        {
            IslandGradient gradient = g;
            (Point a, Point b) = IslandStyleResolver.Points(g.Angle);
            ColorMath.TryParse(g.Start, out Color c0);
            ColorMath.TryParse(g.End, out Color c1);
            AddSwatch(g.Key, g.Name, new LinearGradientBrush(c0, c1, 0) { StartPoint = a, EndPoint = b }, () =>
            {
                _s.ApplyGradient(gradient, byUser: true);
                LoadControls();
                Edited();
            });
        }

        root.Children.Add(swatches);

        TextBox Hex(Action<string> set, out Border swatch)
        {
            var box = new TextBox { Width = 84, MaxLength = 7, Margin = new Thickness(0, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
            var sw = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 14, 0), BorderThickness = new Thickness(1) };
            sw.SetResourceReference(Border.BorderBrushProperty, "Line");
            swatch = sw;
            box.TextChanged += (_, _) =>
            {
                bool ok = ColorMath.TryParse(box.Text, out Color c);
                if (ok) sw.Background = new SolidColorBrush(c);
                box.BorderBrush = ok ? null : Brushes.IndianRed;
                if (_loading || !ok) return;
                set(ColorMath.ToHex(c));
                _s.GradientKey = IslandGradients.Custom;
                _s.GradientChosenByUser = true;
                Edited();
            };
            return box;
        }

        var colours = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        colours.Children.Add(new TextBlock { Text = "From", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Foreground = Brushes.Gray });
        _startHex = Hex(v => _s.GradientStart = v, out _startSwatch);
        colours.Children.Add(_startHex);
        colours.Children.Add(_startSwatch);
        colours.Children.Add(new TextBlock { Text = "To", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Foreground = Brushes.Gray });
        _endHex = Hex(v => _s.GradientEnd = v, out _endSwatch);
        colours.Children.Add(_endHex);
        colours.Children.Add(_endSwatch);
        root.Children.Add(colours);
        root.Children.Add(Muted("Type a colour such as #FF7A59. Text, artwork and buttons switch between light and dark automatically so they stay readable on any gradient."));

        _angle = SliderRow(root, "Direction", 0, 360, 5, v =>
        {
            _s.GradientAngle = v;
            if (_s.GradientKey.Length > 0 && !string.Equals(_s.GradientKey, IslandGradients.Custom, StringComparison.OrdinalIgnoreCase) && IslandGradients.Find(_s.GradientKey) is { } g)
            {
                // Turning a built-in gradient keeps its colours and becomes a custom one.
                _s.GradientStart = g.Start;
                _s.GradientEnd = g.End;
                _s.GradientKey = IslandGradients.Custom;
            }

            _s.GradientChosenByUser = true;
        }, v => (int)v + "°");
        _border = Check("Subtle border", v => _s.ShowBorder = v);
        root.Children.Add(_border);
        _shadow = Check("Soft shadow", v => _s.ShowShadow = v);
        root.Children.Add(_shadow);

        var save = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
        var saveButton = new Button { Content = "Save style", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(saveButton, Dock.Right);
        _styleName = new TextBox { MaxLength = 24, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "A name for this style" };
        saveButton.Click += (_, _) =>
        {
            string name = _styleName.Text.Trim();
            if (name.Length == 0) return;
            _s.SavedStyles.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            _s.SavedStyles.Add(_s.ToCustomStyle(name));
            _styleName.Text = "";
            RefreshSaved();
            QueueSave();
        };
        save.Children.Add(saveButton);
        save.Children.Add(_styleName);
        root.Children.Add(save);
        _savedPanel = new WrapPanel();
        root.Children.Add(_savedPanel);
    }

    private void RefreshSaved()
    {
        _savedPanel.Children.Clear();
        foreach (IslandCustomStyle st in _s.SavedStyles.ToList())
        {
            IslandCustomStyle style = st;
            var apply = new Button { Content = style.Name, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 0, 4), ToolTip = "Use this saved style" };
            apply.Click += (_, _) =>
            {
                _s.ApplyCustomStyle(style);
                LoadControls();
                Edited();
            };
            var delete = new Button { Content = "×", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 4), ToolTip = "Delete this saved style" };
            delete.Click += (_, _) =>
            {
                _s.SavedStyles.Remove(style);
                RefreshSaved();
                QueueSave();
            };
            _savedPanel.Children.Add(apply);
            _savedPanel.Children.Add(delete);
        }
    }

    private void MarkSwatches()
    {
        foreach ((string key, Border b) in _swatches)
        {
            bool on = string.Equals(key, _s.GradientKey, StringComparison.OrdinalIgnoreCase);
            b.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Line");
        }
    }

    private void UpdateMap()
    {
        Canvas.SetLeft(_dot, Math.Clamp(_s.PositionX * 160 - 6, 0, 148));
        Canvas.SetTop(_dot, Math.Clamp(_s.PositionY * 90, 0, 84));
    }

    private void FillSources(IReadOnlyList<MediaSessionInfo> sessions, MediaSessionInfo? selected)
    {
        string key = string.Join("|", sessions.Select(s => s.Id)) + "#" + _s.PreferredSourceId;
        if (key != _sourceKey)
        {
            _sourceKey = key;
            _loading = true;
            try
            {
                _sources.Items.Clear();
                _sources.Items.Add(new SourceItem("", "Automatic - whatever is playing"));
                foreach (MediaSessionInfo s in sessions) _sources.Items.Add(new SourceItem(s.Id, s.Source + (s.Title.Length > 0 ? " - " + s.Title : "")));
                if (_s.PreferredSourceId.Length > 0 && sessions.All(s => !string.Equals(s.Id, _s.PreferredSourceId, StringComparison.OrdinalIgnoreCase)))
                {
                    _sources.Items.Add(new SourceItem(_s.PreferredSourceId, SourceNames.Friendly(_s.PreferredSourceId) + " (not running now)"));
                }
            }
            finally
            {
                _loading = false;
            }

            SelectSourceItem();
        }

        RefreshCaps(sessions, selected);
    }

    private void SelectSourceItem()
    {
        _loading = true;
        try
        {
            SourceItem? match = _sources.Items.OfType<SourceItem>().FirstOrDefault(i => string.Equals(i.Id, _s.PreferredSourceId, StringComparison.OrdinalIgnoreCase));
            _sources.SelectedItem = match ?? _sources.Items.OfType<SourceItem>().FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }
    }

    private void RefreshCaps() => RefreshCaps(_service.Poll(DateTime.UtcNow), SourceChooser.Pick(_service.Poll(DateTime.UtcNow), _s.PreferredSourceId));

    private void RefreshCaps(IReadOnlyList<MediaSessionInfo> sessions, MediaSessionInfo? selected)
    {
        if (sessions.Count == 0)
        {
            _capsText.Text = "No app is publishing a media session right now. Windows only lists apps that expose media controls.";
            return;
        }

        if (selected is null) return;
        string Yes(bool b) => b ? "yes" : "no";
        _capsText.Text = $"{sessions.Count} source(s) found. {selected.Source} reports - Play/Pause: {Yes(selected.Caps.CanTogglePlayPause)}, Previous: {Yes(selected.Caps.Previous)}, Next: {Yes(selected.Caps.Next)}, Seek: {Yes(selected.Caps.Seek)}. Anything marked 'no' is disabled on the Island.";
    }

    /// <summary>A look setting changed: repaint the preview and the running desktop Island, and save shortly.</summary>
    private void Edited()
    {
        _preview.Restyle();
        DesktopIslandController.Shared.Window?.Refresh();
        MarkSwatches();
        QueueSave();
    }

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }
}
