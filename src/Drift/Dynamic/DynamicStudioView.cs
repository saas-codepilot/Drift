using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drift.Widgets;

using Drift.Appearance;

namespace Drift.Dynamic;

/// <summary>
/// The Dynamic Studio tab: a preset gallery on the left, a large live preview in the middle and the customisation inspector on the right.
/// It edits dynamic-island.json only. The preview shows the real media session when one is running; otherwise it shows labelled sample data.
/// </summary>
internal sealed partial class DynamicStudioView : Grid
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
    private ComboBox _desktopMonitor = new();
    private List<MonitorInfo> _monitorChoices = new();
    private readonly Dictionary<string, Border> _swatches = new();
    private Slider _angle = new(), _dx = new(), _dy = new();
    private CheckBox _lyricsCheck = new(), _compactLyricsCheck = new(), _shortcutOn = new();
    private Button _shortcutButton = new();
    private CheckBox _artTheme = new(), _lrclib = new(), _musix = new();
    private ComboBox _script = new();
    private PasswordBox _keyBox = new();
    private TextBlock _keyNote = new(), _fixNote = new(), _serverNote = new();
    private TextBox _customServer = new(), _fixTitle = new(), _fixArtist = new();
    private TextBlock _shortcutNote = new();
    private PlayPauseShortcutRow? _playPause;
    private TrackPopupRow? _popup;
    private QuietHoursRow? _quiet;
    private FocusModeRow? _focus;

    internal PlayPauseShortcutRow? PlayPauseRow => _playPause;
    internal TrackPopupRow? PopupRow => _popup;
    internal QuietHoursRow? QuietRow => _quiet;
    internal FocusModeRow? FocusRow => _focus;
    private bool _recording;
    private CheckBox _enabled = new(), _expanded = new(), _autoHide = new(), _hideNoMedia = new(), _art = new(), _progress = new(), _src = new();
    private Slider _expW = new(), _lyrH = new(), _compW = new(), _compH = new();
    private LyricsPanel? _stylePreview;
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
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });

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
            mini.LyricsInCompact = false;
            mini.Opacity = 0.95;
            var view = new IslandView(mini, (_, _) => Task.CompletedTask, _ => { }) { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center };
            view.Update(new[] { IslandSample.Create(DateTime.UtcNow) }, IslandSample.Create(DateTime.UtcNow), DateTime.UtcNow, true);

            var text = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var name = new TextBlock { Text = preset.Name, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            text.Children.Add(name);
            text.Children.Add(Muted(preset.Description));

            var stack = new StackPanel();
            stack.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromRgb(0x2A, 0x3A, 0x5C), Color.FromRgb(0x4A, 0x2F, 0x6B), 45), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 14, 8, 14), Child = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = view } }); // a wide preset (the Slim Bar) shrinks to fit its card instead of running off it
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
            UpdateAdStatus();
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
        _desktop = new CheckBox { Content = new TextBlock { Text = "Desktop Mode: float on the Windows desktop", TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 3, 0, 3) };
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
        _startup = new CheckBox { Content = new TextBlock { Text = "Start Drift with Windows", TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(18, 0, 0, 3) };
        _startup.SetResourceReference(Control.ForegroundProperty, "Text");
        _startup.Checked += (_, _) => { if (!_loading) StartupRequested?.Invoke(true); };
        _startup.Unchecked += (_, _) => { if (!_loading) StartupRequested?.Invoke(false); };
        root.Children.Add(_startup);
        _fullscreen = Check("Step aside for full-screen apps and games", v => _s.DesktopHideInFullscreen = v);
        _fullscreen.Margin = new Thickness(18, 0, 0, 6);
        root.Children.Add(_fullscreen);
        root.Children.Add(Muted("Desktop Mode: show the Island on this monitor"));
        _desktopMonitor = new ComboBox { Margin = new Thickness(18, 0, 0, 6), ToolTip = "Which monitor the desktop Island floats on. If that monitor is unplugged, it moves to the main one." };
        System.Windows.Automation.AutomationProperties.SetName(_desktopMonitor, "Monitor for the desktop Island");
        _desktopMonitor.SelectionChanged += (_, _) =>
        {
            if (_loading || _desktopMonitor.SelectedIndex < 0) return;
            _s.DesktopMonitor = _desktopMonitor.SelectedIndex == 0 || _desktopMonitor.SelectedIndex > _monitorChoices.Count ? "" : _monitorChoices[_desktopMonitor.SelectedIndex - 1].Key;
            Edited();
            DesktopIslandController.Shared.WorkAreaMaybeChanged(); // moves the running Island at once
        };
        root.Children.Add(_desktopMonitor);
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

        BuildFavouriteAndAdControls(root);

        root.Children.Add(Section("Look"));
        _scale = SliderRow(root, "Size", IslandSettings.MinScale, IslandSettings.MaxScale, 0.05, v => _s.Scale = v, v => (int)Math.Round(v * 100) + "%");
        _expW = SliderRow(root, "Width (expanded)", IslandSizes.MinExpandedWidth, IslandSizes.MaxExpandedWidth, 4, v => _s.ExpandedWidth = Math.Round(v), v => (int)Math.Round(v) + " px");
        _lyrH = SliderRow(root, "Lyrics height", IslandSizes.MinLyricsHeight, IslandSizes.MaxLyricsHeight, 4, v => _s.LyricsHeight = Math.Round(v), v => (int)Math.Round(v) + " px");
        _compW = SliderRow(root, "Width (collapsed)", IslandSizes.MinCompactWidth, IslandSizes.MaxCompactWidth, 4, v => _s.CompactWidth = Math.Round(v), v => (int)Math.Round(v) + " px");
        _compH = SliderRow(root, "Height (collapsed)", 0, IslandSizes.MaxCompactExtra, 1, v => _s.CompactExtraHeight = Math.Round(v), v => "+" + (int)Math.Round(v) + " px");
        root.Children.Add(Muted("Width and height are set separately from Size. On the Island itself, drag the corner grip: sideways changes the width, up and down changes the lyrics height (hold Shift to scale everything together)."));
        var resetSize = SmallButton("Reset sizes", "Back to the preset's own width and the standard lyrics height", () =>
        {
            _s.ExpandedWidth = 0;
            _s.CompactWidth = 0;
            _s.LyricsHeight = IslandSizes.DefaultLyricsHeight;
            _s.CompactExtraHeight = 0;
            LoadControls();
            Edited();
        });
        resetSize.HorizontalAlignment = HorizontalAlignment.Left;
        root.Children.Add(resetSize);
        _opacity = SliderRow(root, "Opacity", 0.4, 1, 0.02, v => _s.Opacity = v, v => (int)Math.Round(v * 100) + "%");
        _radius = SliderRow(root, "Corner radius", 6, 40, 1, v => _s.CornerRadius = v, v => ((int)v).ToString());
        _art = Check("Show artwork", v => _s.ShowArtwork = v);
        root.Children.Add(_art);
        _progress = Check("Show progress bar", v => _s.ShowProgress = v);
        root.Children.Add(_progress);
        _src = Check("Show source name and switcher", v => _s.ShowSource = v);
        root.Children.Add(_src);

        BuildLyricsControls(root);

        root.Children.Add(Section("Show / hide shortcut"));
        _shortcutOn = new CheckBox { Content = new TextBlock { Text = "Use a global shortcut to show and hide the Island", TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 3, 0, 3) };
        _shortcutOn.SetResourceReference(Control.ForegroundProperty, "Text");
        void ShortcutOnChanged(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            ShowShortcutResult(IslandShortcut.SetEnabled(_s, _shortcutOn.IsChecked == true));
        }

        _shortcutOn.Checked += ShortcutOnChanged;
        _shortcutOn.Unchecked += ShortcutOnChanged;
        root.Children.Add(_shortcutOn);
        var shortcutRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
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
        root.Children.Add(Muted("Works while Drift runs in the tray (Desktop Mode on or off) and during the screen saver. It only shows or hides the Island; it never stops the saver or the music. It needs Ctrl, Alt or the Windows key in it."));

        root.Children.Add(Section("Play / pause shortcut"));
        _playPause = new PlayPauseShortcutRow(() => _s);
        root.Children.Add(_playPause);
        root.Children.Add(Muted("Plays or pauses the same song the Island shows (the source chosen above, else what is playing), from any program. It works while Drift runs in the tray. It needs Ctrl, Alt or the Windows key in it, and it must differ from the show / hide shortcut."));

        root.Children.Add(Section("Track change popup"));
        _popup = new TrackPopupRow(() => _s);
        root.Children.Add(_popup);
        root.Children.Add(Muted("When a different song starts, the Island opens with its artwork, title and artist, then goes back to compact by itself. It never closes an Island you opened yourself, and it stays quiet during quiet hours and Focus Mode."));

        root.Children.Add(Section("Quiet hours"));
        _quiet = new QuietHoursRow(() => _s);
        root.Children.Add(_quiet);
        root.Children.Add(Muted("Music, lyrics and the Island itself keep working; only the popups and the extra visual effects rest. The times can cross midnight, such as 22:00 to 07:00."));

        root.Children.Add(Section("Focus Mode"));
        _focus = new FocusModeRow(() => _s);
        root.Children.Add(_focus);

        root.Children.Add(Section("Gradient"));
        _artTheme = Check("Automatic artwork theme: colours follow the artwork of the song playing", v => _s.AutoArtworkTheme = v);
        root.Children.Add(_artTheme);
        root.Children.Add(Muted("The Island's gradient is made from the dominant and a matching second colour of the current artwork and fades when the song changes. Songs without artwork use the gradient you saved below. Picking a gradient or colours below switches this off; turn it on again here."));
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

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root, Focusable = false, Padding = new Thickness(0, 0, 8, 0), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>A look setting changed: repaint the preview and the running desktop Island, and save shortly.</summary>
    // ---- favourites and ads ----

    private CheckBox _favCheck = new(), _adCheck = new(), _adAutoCheck = new();
    private TextBlock _adStatus = new();

    private void BuildFavouriteAndAdControls(StackPanel root)
    {
        root.Children.Add(Section("Favourites"));
        _favCheck = Check("Show a heart button on the Island", v => _s.ShowFavouriteButton = v);
        root.Children.Add(_favCheck);
        root.Children.Add(Muted("The heart saves the playing song in the Favourites tab, where you choose the download format. Only freely licensed songs can be downloaded; nothing is taken from YouTube or Spotify."));

        root.Children.Add(Section("Ads on YouTube"));
        _adCheck = Check("Ad helper: let the browser extension tell the Island when a YouTube ad plays", v =>
        {
            _s.AdHelper = v;
            AdBridge.Apply(_s);
        });
        root.Children.Add(_adCheck);
        _adAutoCheck = Check("Press YouTube's own Skip button automatically as soon as it appears", v =>
        {
            _s.AdAutoSkip = v;
            AdBridge.Apply(_s);
        });
        root.Children.Add(_adAutoCheck);
        _adStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        _adStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_adStatus);
        var install = SmallButton("Install the Chrome extension", "Unpacks the helper and opens its folder", () =>
        {
            try
            {
                string folder = ExtensionInstaller.Extract();
                ExtensionInstaller.OpenFolder(folder);
                _adStatus.Text = "Helper unpacked to " + folder + ". Now open chrome://extensions (Edge: edge://extensions), switch on Developer mode, press Load unpacked and choose that folder, then reload your YouTube tab.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
            {
                _adStatus.Text = "The helper could not be unpacked: " + ex.Message;
            }
        });
        install.HorizontalAlignment = HorizontalAlignment.Left;
        root.Children.Add(install);
        root.Children.Add(Muted("When an ad plays the Island shows \"Advertisement\" and a Skip ad button, so you do not have to switch back to the YouTube tab. The helper can only press YouTube's own Skip button: it cannot skip ads that YouTube does not allow you to skip (YouTube Premium removes those), and it does not block ads. It only talks to Drift on this computer."));
    }

    private void UpdateAdStatus()
    {
        if (!_s.AdHelper)
        {
            _adStatus.Text = "The ad helper is off.";
            return;
        }

        AdBridgeServer? server = AdBridge.Server;
        if (server is { IsRunning: false, Problem: { } problem}) _adStatus.Text = problem;
        else if (AdMonitor.Shared.Connected(DateTime.UtcNow)) _adStatus.Text = "The browser extension is connected" + (AdMonitor.Shared.Current(DateTime.UtcNow) is not null ? " - an ad is playing now." : ".");
        else _adStatus.Text = "Waiting for the browser extension. Install it with the button below and reload your YouTube tab.";
    }

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }
}
