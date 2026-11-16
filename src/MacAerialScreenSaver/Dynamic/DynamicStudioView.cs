using System.Windows;
using System.Windows.Controls;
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
    private CheckBox _enabled = new(), _expanded = new(), _autoHide = new(), _hideNoMedia = new(), _art = new(), _progress = new(), _src = new();
    private Slider _scale = new(), _opacity = new(), _radius = new(), _seconds = new(), _px = new(), _py = new();

    public DynamicStudioView()
    {
        _s = IslandStore.Load();
        _preview = new IslandView(_s, PreviewSend, ChooseSource);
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
                RefreshPreview();
            }
            else
            {
                _timer.Stop();
            }
        };
        Unloaded += (_, _) => _timer.Stop();
        LoadControls();
    }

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
            mini.ApplyPreset(preset);
            mini.Scale = 0.72;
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
        _preview.Restyle();
        QueueSave();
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
            Child = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.UpOnly, MaxWidth = 760, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = _preview, Margin = new Thickness(30) },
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

        _enabled = Check("Show the Dynamic Island in the screen saver", v => _s.Enabled = v);
        root.Children.Add(_enabled);
        root.Children.Add(Muted("Off by default. It appears on the main monitor, above the video and widgets."));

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

        root.Children.Add(Section("Position"));
        _px = SliderRow(root, "Across", 0, 1, 0.01, v => _s.PositionX = v, v => (int)Math.Round(v * 100) + "%");
        _py = SliderRow(root, "Down", 0, 1, 0.01, v => _s.PositionY = v, v => (int)Math.Round(v * 100) + "%");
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
            LoadControls();
            QueueSave();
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
            _preview.Restyle();
            QueueSave();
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
            _preview.Restyle();
            UpdateMap();
            QueueSave();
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
            _px.Value = _s.PositionX;
            _py.Value = _s.PositionY;
        }
        finally
        {
            _loading = false;
        }

        MarkSelectedPreset();
        UpdateMap();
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

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }
}
