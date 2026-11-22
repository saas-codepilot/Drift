using System.IO;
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
    private CheckBox _lyricsCheck = new(), _compactLyricsCheck = new(), _shortcutOn = new();
    private Button _shortcutButton = new();
    private CheckBox _artTheme = new(), _lrclib = new(), _musix = new();
    private ComboBox _script = new();
    private PasswordBox _keyBox = new();
    private TextBlock _keyNote = new(), _fixNote = new(), _serverNote = new();
    private TextBox _customServer = new(), _fixTitle = new(), _fixArtist = new();
    private TextBlock _shortcutNote = new();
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
        _startup = new CheckBox { Content = new TextBlock { Text = "Start AeroScape with Windows", TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(18, 0, 0, 3) };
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
        root.Children.Add(Muted("Works while AeroScape runs in the tray (Desktop Mode on or off) and during the screen saver. It only shows or hides the Island; it never stops the saver or the music. It needs Ctrl, Alt or the Windows key in it."));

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

    // ---- lyrics: sources, key, script, correction ----

    private Button SmallButton(string text, string tip, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    private void BuildLyricsControls(StackPanel root)
    {
        root.Children.Add(Section("Lyrics"));
        _lyricsCheck = Check("Show lyrics in the expanded Island", v => _s.ShowLyrics = v);
        root.Children.Add(_lyricsCheck);
        _compactLyricsCheck = Check("Show the current lyric line instead of the title when collapsed", v => _s.LyricsInCompact = v);
        root.Children.Add(_compactLyricsCheck);
        _autoHideLyricsCheck = Check("Close the lyrics area when a song has no lyrics", v => _s.AutoHideEmptyLyrics = v);
        root.Children.Add(_autoHideLyricsCheck);
        root.Children.Add(Muted("Collapsed Island: how the lyric line looks (the song title keeps its normal look)."));
        _cSize = SliderRow(root, "Collapsed lyric size", IslandSettings.MinCompactLyricsSize, IslandSettings.MaxCompactLyricsSize, 1, v => _s.CompactLyricsSize = Math.Round(v), v => (int)Math.Round(v) + " px");
        _cFont = FontBox(v => _s.CompactLyricsFont = v);
        var fontRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        fontRow.Children.Add(new TextBlock { Text = "Collapsed font", Width = 124, VerticalAlignment = VerticalAlignment.Center });
        fontRow.Children.Add(_cFont);
        root.Children.Add(fontRow);
        _cWeight = new ComboBox { MinWidth = 140, Items = { "Light", "Normal", "Semibold", "Bold" } };
        _cWeight.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.CompactLyricsWeight = new[] { "light", "normal", "semibold", "bold" }[Math.Max(0, _cWeight.SelectedIndex)];
            Edited();
        };
        var weightRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        weightRow.Children.Add(new TextBlock { Text = "Collapsed weight", Width = 124, VerticalAlignment = VerticalAlignment.Center });
        weightRow.Children.Add(_cWeight);
        root.Children.Add(weightRow);
        _cItalic = Check("Italic collapsed lyric line", v => _s.CompactLyricsItalic = v);
        root.Children.Add(_cItalic);
        root.Children.Add(ColourRow("Collapsed colour", v => _s.CompactLyricsColor = v, out _cColor, out _cColorSwatch));

        var scriptRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        scriptRow.Children.Add(new TextBlock { Text = "Show lyrics as", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        _script = new ComboBox { MinWidth = 170, Items = { "Original", "اردو رسم الخط (Urdu script)", "Roman (Latin letters)" }, SelectedIndex = 0 };
        _script.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.LyricsDisplay = IslandSettings.ScriptKey(_script.SelectedIndex == 1 ? LyricsScript.Urdu : _script.SelectedIndex == 2 ? LyricsScript.Roman : LyricsScript.Original);
            Edited();
        };
        scriptRow.Children.Add(_script);
        root.Children.Add(scriptRow);
        root.Children.Add(Muted("Hindi (Devanagari), Punjabi (Gurmukhi) and Roman Hindi lyrics can be shown in Urdu script; Hindi, Punjabi and Urdu lyrics can be shown in Roman letters. This writes the same words in other letters (transliteration, not translation), runs on this computer, and can be switched in the Island without fetching again. Urdu is spelled by a built-in dictionary of common words plus sound rules, so rare words and names can differ from standard Urdu spelling."));

        BuildLyricsTextControls(root);

        root.Children.Add(Section("Lyrics sources (tried in this order)"));
        _lrclib = Check("LRCLIB (lrclib.net): free, open, no key; has synced lyrics", v => _s.LyricsLrclib = v);
        root.Children.Add(_lrclib);
        _musix = Check("Musixmatch (official API): needs your own API key", v => _s.LyricsMusixmatch = v);
        root.Children.Add(_musix);
        var keyRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 2, 0, 2) };
        _keyBox = new PasswordBox { Width = 170, MaxLength = 128, ToolTip = "Your Musixmatch API key. It is stored encrypted for your Windows account, never in the settings file." };
        keyRow.Children.Add(_keyBox);
        keyRow.Children.Add(new Border { Width = 8 });
        keyRow.Children.Add(SmallButton("Save key", "Store the key encrypted for this Windows account", () => SaveKey(_keyBox.Password)));
        keyRow.Children.Add(SmallButton("Remove key", "Delete the saved key", () => SaveKey("")));
        root.Children.Add(keyRow);
        _keyNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(18, 0, 0, 4) };
        _keyNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_keyNote);
        UpdateKeyNote();
        root.Children.Add(Muted("Musixmatch is not built in with a key: you create a developer account at developer.musixmatch.com and paste your own key. Their plans decide how much of each lyric is returned and whether commercial use is allowed (AeroScape could not check those terms from here - please read them). Its lyrics carry its copyright line, are shown as plain text and are never saved to disk. Until a key is saved this source is skipped and is not reported as a failure."));
        var serverRow = new StackPanel { Margin = new Thickness(0, 4, 0, 2) };
        serverRow.Children.Add(new TextBlock { Text = "Another LRCLIB-compatible server (optional, https)" });
        _customServer = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "For example your own LRCLIB server" };
        _customServer.TextChanged += (_, _) =>
        {
            if (_loading) return;
            string text = _customServer.Text.Trim();
            bool ok = text.Length == 0 || LyricsProviders.IsAcceptableServer(text, out _);
            _serverNote.Text = ok ? "" : "Use an https:// address (http:// works only for this computer).";
            if (ok)
            {
                _s.LyricsCustomServer = text;
                Edited();
            }
        };
        serverRow.Children.Add(_customServer);
        root.Children.Add(serverRow);
        _serverNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        _serverNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_serverNote);

        root.Children.Add(Section("Correct the song"));
        root.Children.Add(Muted("If lyrics are wrong or missing because the player reports an odd title (YouTube titles often do), tell AeroScape which song it is. This is remembered for that track."));
        _fixTitle = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), ToolTip = "Song title" };
        _fixArtist = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), ToolTip = "Artist" };
        root.Children.Add(new TextBlock { Text = "Song title" });
        root.Children.Add(_fixTitle);
        root.Children.Add(new TextBlock { Text = "Artist" });
        root.Children.Add(_fixArtist);
        var fixRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
        fixRow.Children.Add(SmallButton("Use what is playing", "Fill the boxes from the track playing now", FillFixFromPlaying));
        fixRow.Children.Add(SmallButton("Search with this", "Look for lyrics for this title and artist", ApplyFix));
        fixRow.Children.Add(SmallButton("Back to automatic", "Forget the correction for this track", ClearFix));
        fixRow.Children.Add(SmallButton("Search again", "Ask every source again", RetryNow));
        fixRow.Children.Add(SmallButton("Import .lrc…", "Use a lyrics file (.lrc or .txt) from this computer for the song playing now", ImportLrc));
        fixRow.Children.Add(SmallButton("Remove imported", "Forget the imported file for the song playing now and search online again", RemoveLrc));
        fixRow.Children.Add(SmallButton("Clear saved lyrics", "Delete the lyrics AeroScape saved on this computer", ClearCache));
        root.Children.Add(fixRow);
        _fixNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 4) };
        _fixNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_fixNote);
        root.Children.Add(Muted("Privacy: while the expanded Island shows lyrics, the song's title, artist, album and length are sent to the sources switched on above (lrclib.net and, with your key, Musixmatch). Nothing else is sent. LRCLIB results are saved on this computer so a song is looked up once; use Clear saved lyrics to delete them."));
    }

    internal string KeyNote => _keyNote.Text;

    internal string FixNote => _fixNote.Text;

    private void UpdateKeyNote() => _keyNote.Text = SecretStore.Has(LyricsProviders.MusixmatchKeyName)
        ? "A key is saved (encrypted for this Windows account)."
        : "No key saved - Musixmatch is skipped.";

    internal void SaveKey(string key)
    {
        bool ok = SecretStore.Set(LyricsProviders.MusixmatchKeyName, key);
        _keyBox.Clear();
        UpdateKeyNote();
        if (!ok) _keyNote.Text = "The key could not be saved.";
        LyricsService.Shared.Reset();
    }

    internal void FillFixFromPlaying()
    {
        MediaSessionInfo? t = LyricsService.Shared.CurrentTrack;
        if (t is null)
        {
            _fixNote.Text = "Nothing is playing in the expanded Island yet. Open the Island, play a song, then try again.";
            return;
        }

        _fixTitle.Text = t.Title;
        _fixArtist.Text = t.Artist;
        _fixNote.Text = "";
    }

    internal void ApplyFix()
    {
        MediaSessionInfo? t = LyricsService.Shared.CurrentTrack;
        if (t is null)
        {
            _fixNote.Text = "Nothing is playing in the expanded Island yet.";
            return;
        }

        if (_fixTitle.Text.Trim().Length == 0)
        {
            _fixNote.Text = "Type the song title first.";
            return;
        }

        LyricsService.Shared.SetOverride(t, _fixTitle.Text.Trim(), _fixArtist.Text.Trim());
        _fixNote.Text = "Searching with the corrected song…";
    }

    private void ClearFix()
    {
        if (LyricsService.Shared.CurrentTrack is { } t) LyricsService.Shared.ClearOverride(t);
        _fixNote.Text = "Using the song as the player reports it.";
    }

    private void ImportLrc()
    {
        if (LyricsService.Shared.CurrentTrack is not { } t) { _fixNote.Text = "Play a song first, then import its lyrics file."; return; }
        _fixNote.Text = LyricsImportDialog.Pick(t) ? "Imported: these lyrics are now used for this song." : "Nothing imported.";
    }

    private void RemoveLrc()
    {
        if (LyricsService.Shared.CurrentTrack is not { } t) return;
        _fixNote.Text = LyricsService.Shared.HasLocal(t) ? "Imported lyrics removed; searching online again." : "No imported file for this song.";
        if (LyricsService.Shared.HasLocal(t)) LyricsService.Shared.RemoveLocal(t);
    }

    private void RetryNow()
    {
        if (LyricsService.Shared.CurrentTrack is { } t) LyricsService.Shared.Retry(t);
        _fixNote.Text = "Searching again…";
    }

    private void ClearCache()
    {
        LyricsDiskCache.Shared.Clear();
        LyricsService.Shared.Reset();
        _fixNote.Text = "Saved lyrics deleted.";
    }

    private TextBlock Section(string text)
    {
        var t = new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private CheckBox Check(string text, Action<bool> set)
    {
        var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 3, 0, 3) }; // long labels wrap instead of running off the panel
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
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124) });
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
            IslandPreset sizePreset = IslandPresets.Find(_s.Preset);
            _expW.Value = IslandSizes.ExpandedWidth(_s, sizePreset);
            _lyrH.Value = _s.LyricsHeight;
            _compW.Value = IslandSizes.CompactWidth(_s, sizePreset);
            _compH.Value = _s.CompactExtraHeight;
            LoadLyricsText();
            _opacity.Value = _s.Opacity;
            _radius.Value = _s.CornerRadius;
            _art.IsChecked = _s.ShowArtwork;
            _progress.IsChecked = _s.ShowProgress;
            _src.IsChecked = _s.ShowSource;
            _lyricsCheck.IsChecked = _s.ShowLyrics;
            _compactLyricsCheck.IsChecked = _s.LyricsInCompact;
            _autoHideLyricsCheck.IsChecked = _s.AutoHideEmptyLyrics;
            _cSize.Value = _s.CompactLyricsSize;
            SelectFont(_cFont, _s.CompactLyricsFont);
            _cWeight.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "light", "normal", "semibold", "bold" }, _s.CompactLyricsWeight));
            _cItalic.IsChecked = _s.CompactLyricsItalic;
            _cColor.Text = _s.CompactLyricsColor;
            _favCheck.IsChecked = _s.ShowFavouriteButton;
            _adCheck.IsChecked = _s.AdHelper;
            _adAutoCheck.IsChecked = _s.AdAutoSkip;
            UpdateAdStatus();
            _artTheme.IsChecked = _s.ArtworkThemeActive;
            _script.SelectedIndex = _s.ScriptMode == LyricsScript.Urdu ? 1 : _s.ScriptMode == LyricsScript.Roman ? 2 : 0;
            _lrclib.IsChecked = _s.LyricsLrclib;
            _musix.IsChecked = _s.LyricsMusixmatch;
            _customServer.Text = _s.LyricsCustomServer;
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
            { _s.GradientChosenByUser = true; _s.AutoArtworkTheme = false; }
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
                { _s.GradientChosenByUser = true; _s.AutoArtworkTheme = false; }
                Edited();
            };
            return box;
        }

        var colours = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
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

            { _s.GradientChosenByUser = true; _s.AutoArtworkTheme = false; }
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
        root.Children.Add(Muted("When an ad plays the Island shows \"Advertisement\" and a Skip ad button, so you do not have to switch back to the YouTube tab. The helper can only press YouTube's own Skip button: it cannot skip ads that YouTube does not allow you to skip (YouTube Premium removes those), and it does not block ads. It only talks to AeroScape on this computer."));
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

    // ---- lyrics text style ----

    private CheckBox _autoHideLyricsCheck = new(), _cItalic = new();
    private Slider _cSize = new();
    private ComboBox _cFont = new(), _cWeight = new();
    private TextBox _cColor = new();
    private Border _cColorSwatch = new();
    private ComboBox _lFont = new(), _lUrduFont = new(), _lWeight = new(), _lAlign = new();
    private Slider _lSize = new(), _lSpacing = new(), _lContext = new(), _lOtherOpacity = new(), _lPanel = new();
    private CheckBox _lItalic = new(), _lShadow = new(), _lAnimate = new();
    private TextBox _lColor = new(), _lOtherColor = new();
    private Border _lColorSwatch = new(), _lOtherSwatch = new();
    private static string[]? s_fonts;

    private static string[] InstalledFonts() => s_fonts ??= System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private ComboBox FontBox(Action<string> set)
    {
        var box = new ComboBox { MinWidth = 170, MaxDropDownHeight = 320 };
        box.Items.Add("Automatic");
        foreach (string f in InstalledFonts()) box.Items.Add(f);
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not string name) return;
            set(box.SelectedIndex == 0 ? "" : name);
            Edited();
        };
        return box;
    }

    private static void SelectFont(ComboBox box, string value)
    {
        if (value.Length == 0) { box.SelectedIndex = 0; return; }
        int i = box.Items.IndexOf(value);
        if (i < 0) { box.Items.Insert(1, value); i = 1; } // a font from another computer keeps its name rather than silently resetting
        box.SelectedIndex = i;
    }

    private Panel ColourRow(string label, Action<string> set, out TextBox box, out Border swatch)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        var name = new TextBlock { Text = label, Width = 124, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var tb = new TextBox { Width = 84, MaxLength = 7, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "A colour such as #FFD166. Empty = automatic (follows the Island's colours)." };
        var sw = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) };
        sw.SetResourceReference(Border.BorderBrushProperty, "Line");
        tb.TextChanged += (_, _) =>
        {
            bool empty = tb.Text.Trim().Length == 0;
            bool ok = ColorMath.TryParse(tb.Text, out System.Windows.Media.Color c);
            sw.Background = ok ? new SolidColorBrush(c) : Brushes.Transparent;
            tb.BorderBrush = ok || empty ? null : Brushes.IndianRed;
            if (_loading || !(ok || empty)) return;
            set(empty ? "" : ColorMath.ToHex(c));
            Edited();
        };
        var auto = SmallButton("Automatic", "Follow the Island's own text colours", () => tb.Text = "");
        row.Children.Add(name);
        row.Children.Add(tb);
        row.Children.Add(sw);
        row.Children.Add(auto);
        box = tb;
        swatch = sw;
        return row;
    }

    private void BuildLyricsTextControls(StackPanel root)
    {
        root.Children.Add(Section("Lyrics text"));
        root.Children.Add(Muted("Everything about how the lyrics look. Changes show at once in the preview below and in the Island."));

        Panel Labelled(string text, FrameworkElement control)
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var name = new TextBlock { Text = text, Width = 124, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(name);
            row.Children.Add(control);
            return row;
        }

        _lFont = FontBox(v => _s.LyricsText.Font = v);
        root.Children.Add(Labelled("Font", _lFont));
        _lUrduFont = FontBox(v => _s.LyricsText.UrduFont = v);
        root.Children.Add(Labelled("Urdu font", _lUrduFont));
        _lSize = SliderRow(root, "Size", LyricsStyle.MinSize, LyricsStyle.MaxSize, 1, v => _s.LyricsText.Size = v, v => (int)Math.Round(v) + " pt");
        _lWeight = new ComboBox { MinWidth = 140, Items = { "Light", "Normal", "Semibold", "Bold" } };
        _lWeight.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.LyricsText.Weight = new[] { "light", "normal", "semibold", "bold" }[Math.Max(0, _lWeight.SelectedIndex)];
            Edited();
        };
        root.Children.Add(Labelled("Weight", _lWeight));
        _lItalic = Check("Italic", v => _s.LyricsText.Italic = v);
        root.Children.Add(_lItalic);
        _lAlign = new ComboBox { MinWidth = 140, Items = { "Left", "Centre", "Right" } };
        _lAlign.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.LyricsText.Align = new[] { "left", "center", "right" }[Math.Max(0, _lAlign.SelectedIndex)];
            Edited();
        };
        root.Children.Add(Labelled("Alignment", _lAlign));
        _lSpacing = SliderRow(root, "Line spacing", LyricsStyle.MinSpacing, LyricsStyle.MaxSpacing, 0.05, v => _s.LyricsText.LineSpacing = v, v => v.ToString("0.00") + "x");
        _lContext = SliderRow(root, "Lines around", 0, LyricsStyle.MaxContext, 1, v => _s.LyricsText.ContextLines = (int)Math.Round(v), v => ((int)Math.Round(v)).ToString());
        root.Children.Add(ColourRow("Current line colour", v => _s.LyricsText.Color = v, out _lColor, out _lColorSwatch));
        root.Children.Add(ColourRow("Other lines colour", v => _s.LyricsText.OtherColor = v, out _lOtherColor, out _lOtherSwatch));
        _lOtherOpacity = SliderRow(root, "Other lines opacity", 0.2, 1, 0.05, v => _s.LyricsText.OtherOpacity = v, v => (int)Math.Round(v * 100) + "%");
        _lShadow = Check("Soft shadow behind the text", v => _s.LyricsText.Shadow = v);
        root.Children.Add(_lShadow);
        _lAnimate = Check("Fade the line in when it changes", v => _s.LyricsText.Animate = v);
        root.Children.Add(_lAnimate);
        _lPanel = SliderRow(root, "Panel background", 0, LyricsStyle.MaxPanelOpacity, 0.05, v => _s.LyricsText.PanelOpacity = v, v => (int)Math.Round(v * 100 / LyricsStyle.MaxPanelOpacity) + "%");
        root.Children.Add(Muted("How many lines show around the current one is limited by the lyrics height (set under Look), and the Island's collapsed pill always shows one line."));

        var reset = SmallButton("Reset lyrics text", "Back to the standard look", () =>
        {
            _s.LyricsText = new LyricsStyle();
            LoadControls();
            Edited();
        });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        root.Children.Add(reset);

        var fg = TryFindResource("Text") as Brush ?? Brushes.White;
        var dim = TryFindResource("Muted") as Brush ?? Brushes.Gray;
        _stylePreview = new LyricsPanel(fg, dim, _s.LyricsText, _s.LyricsHeight) { Margin = new Thickness(0, 8, 0, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
        root.Children.Add(Muted("Preview (sample words, not a real song):"));
        root.Children.Add(_stylePreview);
    }

    private void LoadLyricsText()
    {
        LyricsStyle t = _s.LyricsText;
        SelectFont(_lFont, t.Font);
        SelectFont(_lUrduFont, t.UrduFont);
        _lSize.Value = t.Size;
        _lWeight.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "light", "normal", "semibold", "bold" }, t.Weight));
        _lItalic.IsChecked = t.Italic;
        _lAlign.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "left", "center", "right" }, t.Align));
        _lSpacing.Value = t.LineSpacing;
        _lContext.Value = t.ContextLines;
        _lColor.Text = t.Color;
        _lOtherColor.Text = t.OtherColor;
        _lOtherOpacity.Value = t.OtherOpacity;
        _lShadow.IsChecked = t.Shadow;
        _lAnimate.IsChecked = t.Animate;
        _lPanel.Value = t.PanelOpacity;
        RefreshStylePreview();
    }

    private static readonly string[] SampleWords =
    {
        "Sample line one", "Sample line two", "Sample line three", "This line is being sung", "Sample line five", "Sample line six", "Sample line seven",
    };

    private void RefreshStylePreview()
    {
        if (_stylePreview is null) return;
        var lines = SampleWords.Select((w, i) => new LyricLine(TimeSpan.FromSeconds(i * 10), w)).ToList();
        _stylePreview.TextStyle = _s.LyricsText;
        _stylePreview.SetBodyHeight(_s.LyricsHeight);
        _stylePreview.Show(new LyricsState(LyricsStatus.Found, "style-preview", lines, "", "", "SAMPLE - style preview"), "style-preview", TimeSpan.FromSeconds(32));
    }

    private void Edited()
    {
        bool wasLoading = _loading;
        _loading = true;
        _artTheme.IsChecked = _s.ArtworkThemeActive; // a gradient picked by hand turns the artwork theme off
        _loading = wasLoading;
        _preview.Restyle();
        RefreshStylePreview();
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
