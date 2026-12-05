using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Drift.Audio;

/// <summary>The response curve of the equalizer, drawn from the settings (what the ten sliders add up to across 20 Hz to 20 kHz).</summary>
internal sealed class EqCurve : FrameworkElement
{
    private readonly Func<EqSettings> _settings;

    public EqCurve(Func<EqSettings> settings)
    {
        _settings = settings;
        MinHeight = 90;
    }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, 110);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        Brush line = TryFindResource("Line") as Brush ?? Brushes.Gray;
        Brush accent = TryFindResource("Accent") as Brush ?? Brushes.DeepSkyBlue;
        var gridPen = new Pen(line, 1);
        for (int db = -12; db <= 12; db += 6) dc.DrawLine(gridPen, new Point(0, Y(db, h)), new Point(w, Y(db, h)));
        EqSettings s = _settings();
        var geo = new StreamGeometry();
        using (StreamGeometryContext g = geo.Open())
        {
            const int points = 120;
            for (int i = 0; i <= points; i++)
            {
                double f = 20 * Math.Pow(1000, i / (double)points); // 20 Hz .. 20 kHz
                double db = Math.Clamp(EqEngine.ResponseDb(s, f), -18, 18);
                var p = new Point(i / (double)points * w, Y(db, h));
                if (i == 0) g.BeginFigure(p, false, false);
                else g.LineTo(p, true, true);
            }
        }

        geo.Freeze();
        dc.DrawGeometry(null, new Pen(accent, 2.2) { LineJoin = PenLineJoin.Round }, geo);
    }

    private static double Y(double db, double h) => h / 2 - Math.Clamp(db, -18, 18) / 18 * (h / 2 - 4);
}

/// <summary>A small "type a name" window used for saving and renaming presets.</summary>
internal sealed class NamePrompt : Window
{
    private readonly TextBox _box = new() { MinWidth = 280, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _error = new() { Foreground = Brushes.IndianRed, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

    public NamePrompt(string title, string initial, Func<string, string?> validate)
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        Title = title;
        ThemeManager.Attach(this);
        SetResourceReference(BackgroundProperty, "WindowBg");
        SetResourceReference(ForegroundProperty, "Text");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _box.Text = initial;
        _box.MaxLength = EqPresets.MaxNameLength;
        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        ok.Click += (_, _) =>
        {
            string? problem = validate(_box.Text);
            if (problem is null) DialogResult = true;
            else _error.Text = problem;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel { Margin = new Thickness(20) };
        stack.Children.Add(new TextBlock { Text = "Preset name" });
        stack.Children.Add(_box);
        stack.Children.Add(_error);
        stack.Children.Add(buttons);
        Content = stack;
        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    public string Value => _box.Text.Trim();
}

/// <summary>
/// Drift Audio Studio: the equalizer and the live visualizer. Everything here is honest about its reach: the equalizer processes the sound of
/// Drift's own player; for the whole of Windows it can export the same ten bands to Equalizer APO, which the user installs separately.
/// </summary>
internal sealed class AudioStudioView : Grid
{
    private readonly AudioStudio _studio;
    private readonly VisualizerModes _modes;
    private readonly Func<IReadOnlyList<AudioApp>> _listApps;
    private readonly ComboBox _source = new();
    private readonly List<AudioSourceSelection> _sourceChoices = new();
    private readonly TextBlock _sourceStatus = new(), _bpmText = new(), _bpmNote = new();
    private readonly Button _refreshSources = new();
    private readonly ComboBox _vpreset = new();
    private readonly Button _vSave = new(), _vSaveAs = new(), _vDuplicate = new(), _vRename = new(), _vDelete = new(), _vReset = new();
    private readonly TextBlock _vModified = new(), _vMessage = new();
    private readonly CheckBox _floatOn = new(), _floatTop = new(), _edgeOn = new(), _edgeAll = new(), _edgeHide = new();
    private readonly Slider _floatOpacity = new(), _edgeOpacity = new(), _edgeCoverage = new();
    private readonly Slider[] _band = new Slider[EqBands.Count];
    private readonly TextBlock[] _bandValue = new TextBlock[EqBands.Count];
    private readonly Slider _preamp = new();
    private readonly TextBlock _preampValue = new();
    private readonly CheckBox _enabled = new(), _prevent = new();
    private readonly ComboBox _preset = new();
    private readonly TextBlock _modified = new(), _message = new(), _playerStatus = new(), _apoStatus = new(), _vizStatus = new();
    private readonly EqCurve _curve;
    private readonly Button _save = new(), _saveAs = new(), _rename = new(), _delete = new(), _reset = new();
    private readonly DriftPlayer _player;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly ComboBox _style = new(), _color = new(), _perf = new();
    private readonly CheckBox _artwork = new(), _island = new(), _battery = new();
    private readonly Appearance.ColorField _single = new("#4F7CFF", "#4F7CFF"), _custom1 = new("#FF4F8B", "#FF4F8B"), _custom2 = new("#FFD166", "#FFD166"), _custom3 = new("#4FD1FF", "#4FD1FF");
    private readonly StackPanel _singleRow = new() { Orientation = Orientation.Horizontal }, _customRow = new() { Orientation = Orientation.Horizontal };
    private readonly Slider _sens = new(), _smooth = new(), _speed = new(), _minHz = new(), _maxHz = new(), _beat = new();
    private readonly Dictionary<Slider, TextBlock> _values = new();
    private readonly Button _playPause = new();
    private bool _loading;

    /// <summary>The preset gallery (every preset as a card, by group); it applies a preset exactly like the Presets list below it.</summary>
    internal VisualizerPresetPicker PresetPicker { get; }

    internal ComboBox SurfaceFilterBox { get; } = new() { MinWidth = 200 };

    public VisualizerControl Preview { get; }

    public AudioStudioView(AudioStudio? studio = null, VisualizerModes? modes = null, Func<IReadOnlyList<AudioApp>>? listApps = null)
    {
        _listApps = listApps ?? WindowsAudioSessions.ListApps;
        _studio = studio ?? AudioStudio.Shared;
        AudioStudio own = _studio;
        PresetPicker = new VisualizerPresetPicker(_studio);
        _modes = modes ?? (studio is null ? VisualizerModes.Shared : new VisualizerModes(own, () => MonitorHelper.GetMonitors(), (m, c) => new FloatingVisualizerWindow(own, m, c), () => new EdgeVisualizerWindow(own)));
        _player = new DriftPlayer(_studio.Eq);
        _curve = new EqCurve(() => _studio.Settings.Equalizer);
        Preview = new VisualizerControl { Settings = _studio.Settings.Visualizer, Height = 240, ArtworkOverride = null, EdgeCoverage = () => _studio.Settings.Edge.Coverage };

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Equalizer", Content = Scroll(BuildEqualizer()) });
        tabs.Items.Add(new TabItem { Header = "Visualizer", Content = Scroll(BuildVisualizer()) });
        Children.Add(tabs);
        Load();
        RefreshSources();

        _tick.Tick += (_, _) =>
        {
            UpdatePlayerStatus();
            UpdateSourceStatus();
        };
        VisibleTimer.Bind(this, _tick); // the status lines only need updating while they can be seen
        Loaded += (_, _) =>
        {
            _studio.VisualizerChanged += OnVisualizerChanged;
            _studio.EqEdited += OnEqEdited;
            _modes.Changed += OnVisualizerChanged;
            Load();
            RefreshSources();
        };
        Unloaded += (_, _) =>
        {
            _studio.VisualizerChanged -= OnVisualizerChanged;
            _studio.EqEdited -= OnEqEdited;
            _modes.Changed -= OnVisualizerChanged;
            _player.Stop();
            _studio.SaveNow();
        };
        _player.Error += msg => Dispatcher.BeginInvoke(new Action(() => _playerStatus.Text = msg));
        _player.Stopped += () => Dispatcher.BeginInvoke(new Action(UpdatePlayerStatus));
    }

    // ---- small builders ----
    private static ScrollViewer Scroll(UIElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

    private TextBlock Title(string text)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(0, 18, 0, 6) };
        t.SetResourceReference(StyleProperty, "SectionTitle");
        return t;
    }

    private TextBlock Note(string text, double top = 4)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private static Button Btn(Button b, string text, Action click, string tip = "")
    {
        b.Content = text;
        b.Margin = new Thickness(0, 0, 8, 6);
        if (tip.Length > 0) b.ToolTip = tip;
        b.Click += (_, _) => click();
        return b;
    }

    private static Button Btn(string text, Action click, string tip = "") => Btn(new Button(), text, click, tip);

    private CheckBox Check(CheckBox c, string text, Action<bool> set)
    {
        c.Content = text;
        c.Margin = new Thickness(0, 4, 0, 4);
        c.Click += (_, _) =>
        {
            if (!_loading) set(c.IsChecked == true);
        };
        return c;
    }

    private Grid SliderRow(Slider s, string label, double min, double max, double step, Func<double, string> format, Action<double> set)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        System.Windows.Automation.AutomationProperties.SetName(s, label); // read as its label, e.g. "Sensitivity"
        s.Minimum = min;
        s.Maximum = max;
        s.SmallChange = step;
        s.LargeChange = step * 5;
        s.VerticalAlignment = VerticalAlignment.Center;
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 64, TextAlignment = TextAlignment.Right, Margin = new Thickness(10, 0, 0, 0) };
        _values[s] = value;
        s.ValueChanged += (_, e) =>
        {
            value.Text = format(e.NewValue);
            if (_loading) return;
            set(e.NewValue);
        };
        SetColumn(name, 0);
        SetColumn(s, 1);
        SetColumn(value, 2);
        row.Children.Add(name);
        row.Children.Add(s);
        row.Children.Add(value);
        _fmt[s] = format;
        return row;
    }

    private readonly Dictionary<Slider, Func<double, string>> _fmt = new();

    private static WrapPanel Wrap() => new() { Margin = new Thickness(0, 2, 0, 2) };

    // ---- equalizer ----
    private UIElement BuildEqualizer()
    {
        var root = new StackPanel { Margin = new Thickness(4, 8, 12, 24) };
        var head = new TextBlock { Text = "Drift Equalizer", FontSize = 20, FontWeight = FontWeights.SemiBold };
        root.Children.Add(head);

        var scope = new Border { Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 8, 0, 6) };
        scope.SetResourceReference(Border.BorderBrushProperty, "Line");
        var scopeText = new StackPanel();
        scopeText.Children.Add(new TextBlock { Text = "What this equalizer changes", FontWeight = FontWeights.SemiBold });
        scopeText.Children.Add(Note("Works now: the sound of Drift's own player below (any music file, or a test sound). The ten bands really filter that audio.", 6));
        scopeText.Children.Add(Note("Not changed: the sound of other programs (YouTube, Spotify, games). Windows only lets a driver change other programs' sound, and Drift does not install drivers or change your system. To equalize everything, install Equalizer APO yourself (free, open source) and use \"Export for Equalizer APO\" further down; it carries the same ten bands over."));
        scope.Child = scopeText;
        root.Children.Add(scope);

        var top = Wrap();
        top.Children.Add(Check(_enabled, "Equalizer on", v => Edit(s => s.Enabled = v)));
        _enabled.Margin = new Thickness(0, 4, 24, 4);
        top.Children.Add(new TextBlock { Text = "Preset", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _preset.MinWidth = 190;
        _preset.Margin = new Thickness(0, 0, 8, 0);
        _preset.SelectionChanged += (_, _) =>
        {
            if (_loading || _preset.SelectedItem is not string name) return;
            Edit(s => EqPresets.Apply(s, name));
            Load();
        };
        System.Windows.Automation.AutomationProperties.SetName(_preset, "Equalizer preset");
        top.Children.Add(_preset);
        _modified.VerticalAlignment = VerticalAlignment.Center;
        _modified.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        top.Children.Add(_modified);
        root.Children.Add(top);

        // The ten sliders (plus the preamp) stand upright: horizontal sliders turned a quarter turn.
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        for (int i = 0; i <= EqBands.Count; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 44 });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddColumn(grid, 0, "Preamp", _preamp, _preampValue, v => Edit(s => s.PreampDb = v));
        for (int i = 0; i < EqBands.Count; i++)
        {
            int band = i;
            _band[i] = new Slider();
            _bandValue[i] = new TextBlock();
            AddColumn(grid, i + 1, EqBands.Labels[i], _band[i], _bandValue[i], v => Edit(s => s.Bands[band] = v));
        }

        root.Children.Add(grid);
        root.Children.Add(Note("Drag a slider, or double-click it to set it back to 0 dB. Bands are in Hz; the preamp is the overall volume change.", 2));

        var curveBox = new Border { Margin = new Thickness(0, 8, 0, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = _curve, Height = 110 };
        curveBox.SetResourceReference(Border.BorderBrushProperty, "Line");
        root.Children.Add(curveBox);

        root.Children.Add(Check(_prevent, "Prevent clipping (lowers the volume by the biggest boost, so boosted bands do not crackle)", v => Edit(s => s.PreventClipping = v)));

        root.Children.Add(Title("My presets"));
        var buttons = Wrap();
        buttons.Children.Add(Btn(_save, "Save", SavePreset, "Save the sliders into the selected preset of yours"));
        buttons.Children.Add(Btn(_saveAs, "Save as new...", SaveAsNew, "Keep the sliders as a new preset with a name you choose"));
        buttons.Children.Add(Btn(_rename, "Rename...", RenamePreset, "Rename the selected preset of yours"));
        buttons.Children.Add(Btn(_delete, "Delete", DeletePreset, "Delete the selected preset of yours"));
        buttons.Children.Add(Btn(_reset, "Reset", () => { Edit(EqPresets.Reset); Load(); }, "Put the sliders back to how the selected preset was saved"));
        root.Children.Add(buttons);
        _message.TextWrapping = TextWrapping.Wrap;
        _message.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_message);

        root.Children.Add(Title("Drift Player: hear the equalizer"));
        root.Children.Add(Note("Plays through your default speakers or headphones with the equalizer in the chain. Move the sliders while it plays."));
        var player = Wrap();
        player.Children.Add(Btn("Choose a music file...", ChooseFile));
        player.Children.Add(Btn(_playPause, "Pause", () => { _player.TogglePause(); UpdatePlayerStatus(); }));
        player.Children.Add(Btn("Stop", () => _player.Stop()));
        player.Children.Add(Btn("Play a test sound", () => { _player.PlayNoise(); UpdatePlayerStatus(); }, "Pink noise, quiet: the clearest way to hear what each band does"));
        root.Children.Add(player);
        var volume = new Slider();
        root.Children.Add(SliderRow(volume, "Player volume", 0, 1, 0.05, v => $"{v * 100:0}%", v => _player.Volume = (float)v));
        volume.Value = _player.Volume;
        _playerStatus.TextWrapping = TextWrapping.Wrap;
        _playerStatus.Margin = new Thickness(0, 4, 0, 0);
        _playerStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_playerStatus);

        root.Children.Add(Title("All of Windows: Equalizer APO (optional, separate program)"));
        root.Children.Add(Note("Equalizer APO is a free, open-source system equalizer that you install yourself (it needs administrator rights and is not part of Drift). Drift only writes a text file with your ten bands; you add one line, Include: " + EqualizerApoExport.FileName + ", to Equalizer APO's config.txt. Drift never installs drivers and never edits that program's files."));
        var apo = Wrap();
        apo.Children.Add(Btn("Export for Equalizer APO...", ExportApo));
        apo.Children.Add(Btn("Copy settings", () =>
        {
            try { Clipboard.SetText(EqualizerApoExport.Build(_studio.Settings.Equalizer)); _apoStatus.Text = "Copied. Paste it into a text file for Equalizer APO."; }
            catch (System.Runtime.InteropServices.ExternalException) { _apoStatus.Text = "Windows would not let Drift use the clipboard just now. Try again."; }
        }));
        root.Children.Add(apo);
        _apoStatus.TextWrapping = TextWrapping.Wrap;
        _apoStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_apoStatus);
        string? folder = EqualizerApoExport.FindConfigFolder();
        _apoStatus.Text = folder is null ? "Equalizer APO was not found on this PC." : "Equalizer APO was found. Its config folder: " + folder;
        return root;
    }

    private void AddColumn(Grid grid, int column, string label, Slider slider, TextBlock value, Action<double> set)
    {
        slider.Minimum = EqBands.MinGain;
        slider.Maximum = EqBands.MaxGain;
        slider.SmallChange = 0.5;
        slider.LargeChange = 3;
        slider.Width = 150;
        slider.Height = 26;
        slider.LayoutTransform = new RotateTransform(-90);
        slider.HorizontalAlignment = HorizontalAlignment.Center;
        slider.VerticalAlignment = VerticalAlignment.Center;
        slider.ToolTip = "Double-click to set 0 dB";
        // Read as "Equalizer 1k" (or "Equalizer Preamp"), not as the tip text; the tip stays available as help.
        System.Windows.Automation.AutomationProperties.SetName(slider, "Equalizer " + label);
        System.Windows.Automation.AutomationProperties.SetHelpText(slider, "Double-click to set 0 dB");
        slider.MouseDoubleClick += (_, _) => slider.Value = 0;
        value.HorizontalAlignment = HorizontalAlignment.Center;
        value.Margin = new Thickness(0, 4, 0, 0);
        value.Text = "0 dB";
        slider.ValueChanged += (_, e) =>
        {
            double v = Math.Round(e.NewValue * 2) / 2;
            value.Text = FormattableString.Invariant($"{v:+0.#;-0.#;0} dB");
            if (_loading) return;
            set(v);
            UpdateEqState();
        };
        var name = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Grid.SetColumn(value, column);
        Grid.SetRow(value, 0);
        Grid.SetColumn(slider, column);
        Grid.SetRow(slider, 1);
        Grid.SetColumn(name, column);
        Grid.SetRow(name, 2);
        slider.Margin = new Thickness(0, 4, 0, 0);
        grid.Children.Add(value);
        grid.Children.Add(slider);
        grid.Children.Add(name);
        // A rotated slider keeps its layout width (150) in the cell's height after the transform: give the row the room.
    }

    private void Edit(Action<EqSettings> change)
    {
        _studio.EditEqualizer(change, this);
        UpdateEqState();
    }

    private void SavePreset()
    {
        EqSettings s = _studio.Settings.Equalizer;
        if (!s.Custom.Any(p => string.Equals(p.Name, s.Preset, StringComparison.OrdinalIgnoreCase))) { SaveAsNew(); return; }
        _message.Text = EqPresets.SaveCustom(s, s.Preset) ?? $"Saved \"{s.Preset}\".";
        _studio.Edited(this);
        Load();
    }

    private void SaveAsNew()
    {
        EqSettings s = _studio.Settings.Equalizer;
        var prompt = new NamePrompt("Save preset", "My preset", n => EqPresets.ValidateName(s, n)) { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() != true) return;
        _message.Text = EqPresets.SaveCustom(s, prompt.Value) ?? $"Saved \"{prompt.Value}\".";
        _studio.Edited(this);
        Load();
    }

    private void RenamePreset()
    {
        EqSettings s = _studio.Settings.Equalizer;
        string from = s.Preset;
        if (!s.Custom.Any(p => string.Equals(p.Name, from, StringComparison.OrdinalIgnoreCase))) { _message.Text = "Only your own presets can be renamed. Choose one of yours first, or save the sliders as a new preset."; return; }
        var prompt = new NamePrompt("Rename preset", from, n => EqPresets.ValidateName(s, n, from)) { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() != true) return;
        _message.Text = EqPresets.Rename(s, from, prompt.Value) ?? $"Renamed to \"{prompt.Value}\".";
        _studio.Edited(this);
        Load();
    }

    private void DeletePreset()
    {
        EqSettings s = _studio.Settings.Equalizer;
        string name = s.Preset;
        if (!s.Custom.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) { _message.Text = "Only your own presets can be deleted. The built-in presets always stay."; return; }
        if (MessageBox.Show(Window.GetWindow(this), $"Delete the preset \"{name}\"? The sliders stay as they are.", "Drift", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _message.Text = EqPresets.Delete(s, name) ?? $"Deleted \"{name}\".";
        _studio.Edited(this);
        Load();
    }

    private void ChooseFile()
    {
        var dialog = new OpenFileDialog { Title = "Choose a music file for Drift Player", Filter = "Music|*.mp3;*.flac;*.wav;*.ogg;*.opus;*.m4a;*.aac;*.wma|All files|*.*" };
        if (dialog.ShowDialog() != true) return;
        _player.PlayFile(dialog.FileName);
        UpdatePlayerStatus();
    }

    private void ExportApo()
    {
        string text = EqualizerApoExport.Build(_studio.Settings.Equalizer);
        string? folder = EqualizerApoExport.FindConfigFolder();
        var dialog = new SaveFileDialog { Title = "Export for Equalizer APO", FileName = EqualizerApoExport.FileName, Filter = "Text file|*.txt", InitialDirectory = folder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, text);
            _apoStatus.Text = "Saved. In Equalizer APO's config.txt add the line:  Include: " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _apoStatus.Text = "Could not save there (" + ex.Message + "). Choose a folder you can write to, such as Documents, and copy the file over.";
        }
    }

    private void UpdatePlayerStatus()
    {
        _playPause.Content = _player.IsPaused ? "Resume" : "Pause";
        if (!_player.IsPlaying) { if (_playerStatus.Text.StartsWith("Playing", StringComparison.Ordinal) || _playerStatus.Text.StartsWith("Paused", StringComparison.Ordinal)) _playerStatus.Text = "Stopped."; return; }
        string pos = _player.Duration > TimeSpan.Zero ? $"{_player.Position:m\\:ss} / {_player.Duration:m\\:ss}" : "";
        _playerStatus.Text = (_player.IsPaused ? "Paused: " : "Playing: ") + _player.Title + (pos.Length > 0 ? "  " + pos : "") + (_studio.Settings.Equalizer.Enabled ? "  (equalizer on)" : "  (equalizer off)");
    }

    private void UpdateEqState()
    {
        EqSettings s = _studio.Settings.Equalizer;
        bool custom = s.Custom.Any(p => string.Equals(p.Name, s.Preset, StringComparison.OrdinalIgnoreCase));
        _modified.Text = EqPresets.IsModified(s) ? "(changed from \"" + s.Preset + "\")" : "";
        _preampValue.Text = FormattableString.Invariant($"{s.PreampDb:+0.#;-0.#;0} dB");
        _save.IsEnabled = custom && EqPresets.IsModified(s);
        _rename.IsEnabled = custom;
        _delete.IsEnabled = custom;
        _reset.IsEnabled = EqPresets.IsModified(s);
        _curve.InvalidateVisual();
    }

    // ---- visualizer ----
    private UIElement BuildVisualizer()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        var root = new StackPanel { Margin = new Thickness(4, 8, 12, 24) };
        root.Children.Add(new TextBlock { Text = "Drift Visualizer", FontSize = 20, FontWeight = FontWeights.SemiBold });
        root.Children.Add(Note("Moves with the sound that is playing on this PC right now (YouTube, Spotify, anything). Drift listens through Windows' own loopback tap, turns the sound into frequency numbers in memory and draws them. Nothing is recorded, saved or sent anywhere, and the listening only runs while a visualizer is on screen."));

        root.Children.Add(Title("Audio source"));
        root.Children.Add(Note("What the visualizer and the tempo detector listen to: everything Windows plays, one application (a browser, Spotify, VLC...), or only the Drift Player. Listening to one application uses Windows' own per-application capture: nothing is installed and the application's sound is not changed."));
        var sourceRow = Wrap();
        _source.MinWidth = 320;
        System.Windows.Automation.AutomationProperties.SetName(_source, "Sound the visualizer listens to");
        _source.Margin = new Thickness(0, 0, 12, 6);
        _source.SelectionChanged += (_, _) =>
        {
            if (_loading || _source.SelectedIndex < 0 || _source.SelectedIndex >= _sourceChoices.Count) return;
            _studio.SelectSource(_sourceChoices[_source.SelectedIndex]); // the running visualizer switches over at once
            UpdateSourceStatus();
        };
        sourceRow.Children.Add(_source);
        sourceRow.Children.Add(Btn(_refreshSources, "Refresh list", RefreshSources, "Look again for applications that are playing sound"));
        root.Children.Add(sourceRow);
        _sourceStatus.TextWrapping = TextWrapping.Wrap;
        _sourceStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_sourceStatus);
        var bpmRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 2) };
        _bpmText.FontSize = 30;
        _bpmText.FontWeight = FontWeights.SemiBold;
        _bpmText.Text = "— BPM";
        _bpmText.VerticalAlignment = VerticalAlignment.Center;
        _bpmText.ToolTip = "The tempo found in the sound you are listening to. It appears after a few seconds of a steady beat and disappears when there is silence or no clear beat.";
        _bpmNote.Margin = new Thickness(16, 0, 0, 0);
        _bpmNote.VerticalAlignment = VerticalAlignment.Center;
        _bpmNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        bpmRow.Children.Add(_bpmText);
        bpmRow.Children.Add(_bpmNote);
        root.Children.Add(bpmRow);

        root.Children.Add(Title("Presets"));
        var surfaceRow = Wrap();
        var surfaceLabel = new TextBlock { Text = "Show presets that suit:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) };
        surfaceLabel.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        surfaceRow.Children.Add(surfaceLabel);
        SurfaceFilterBox.Items.Add("Any surface");
        foreach (VisualizerSurface sf in Enum.GetValues<VisualizerSurface>()) SurfaceFilterBox.Items.Add(sf == VisualizerSurface.Edge ? "Edge visualizer" : sf == VisualizerSurface.Floating ? "Floating mini visualizer" : "Dynamic Island");
        SurfaceFilterBox.SelectedIndex = 0;
        SurfaceFilterBox.Margin = new Thickness(0, 0, 0, 6);
        SurfaceFilterBox.SelectionChanged += (_, _) => PresetPicker.Surface = SurfaceFilterBox.SelectedIndex <= 0 ? null : (VisualizerSurface)(SurfaceFilterBox.SelectedIndex - 1);
        surfaceRow.Children.Add(SurfaceFilterBox);
        root.Children.Add(surfaceRow);
        PresetPicker.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(PresetPicker);
        var presetRow = Wrap();
        _vpreset.MinWidth = 200;
        System.Windows.Automation.AutomationProperties.SetName(_vpreset, "Visualizer preset");
        _vpreset.Margin = new Thickness(0, 0, 12, 6);
        _vpreset.SelectionChanged += (_, _) =>
        {
            if (_loading || _vpreset.SelectedItem is not string name) return;
            _studio.ApplyVisualizerPreset(name); // only the settings change; the audio listener keeps running
            Load();
        };
        presetRow.Children.Add(_vpreset);
        _vModified.VerticalAlignment = VerticalAlignment.Center;
        _vModified.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        presetRow.Children.Add(_vModified);
        root.Children.Add(presetRow);
        var presetButtons = Wrap();
        presetButtons.Children.Add(Btn(_vSave, "Save", SaveVizPreset, "Overwrite the selected preset of yours with the current look"));
        presetButtons.Children.Add(Btn(_vSaveAs, "Save as new...", SaveVizPresetAs, "Keep the current look as a new preset (typing the name of one of yours overwrites it)"));
        presetButtons.Children.Add(Btn(_vDuplicate, "Duplicate...", DuplicateVizPreset, "Make a copy of the selected preset (a built-in one too) that you can change"));
        presetButtons.Children.Add(Btn(_vRename, "Rename...", RenameVizPreset, "Rename the selected preset of yours"));
        presetButtons.Children.Add(Btn(_vDelete, "Delete", DeleteVizPreset, "Delete the selected preset of yours"));
        presetButtons.Children.Add(Btn(_vReset, "Reset", () => { VisualizerPresets.Reset(_studio.Settings.Visualizer); _studio.SaveSoon(); Load(); }, "Put the look back to how the selected preset was saved"));
        root.Children.Add(presetButtons);
        _vMessage.TextWrapping = TextWrapping.Wrap;
        _vMessage.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_vMessage);
        root.Children.Add(Note("Choosing a preset changes the picture below at once, with the sound still playing. The preview is the real thing: it moves with whatever is playing on this PC."));

        var previewBox = new Border { Margin = new Thickness(0, 10, 0, 8), CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0D, 0x14)), Height = 240, Child = Preview };
        root.Children.Add(previewBox);
        _vizStatus.TextWrapping = TextWrapping.Wrap;
        _vizStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_vizStatus);

        var row = Wrap();
        row.Children.Add(new TextBlock { Text = "Style", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach ((string _, string label) in VisualizerSettings.Styles) _style.Items.Add(label);
        _style.MinWidth = 190;
        _style.Margin = new Thickness(0, 0, 12, 0);
        _style.SelectionChanged += (_, _) =>
        {
            if (_loading || _style.SelectedIndex < 0) return;
            _studio.Settings.Visualizer.Style = VisualizerSettings.Styles[_style.SelectedIndex].Key;
            _studio.SaveSoon();
        };
        row.Children.Add(_style);
        row.Children.Add(Btn("Open fullscreen", () =>
        {
            var w = new VisualizerWindow { Owner = null };
            w.Show();
        }, "A full-screen visualizer. Esc closes it, the arrow keys change the style."));
        root.Children.Add(row);

        root.Children.Add(SliderRow(_sens, "Sensitivity", 0.25, 4, 0.05, x => $"{x:0.00}x", x => Vz(s => s.Sensitivity = x)));
        root.Children.Add(SliderRow(_smooth, "Smoothing", 0, 0.95, 0.05, x => $"{x * 100:0}%", x => Vz(s => s.Smoothing = x)));
        root.Children.Add(SliderRow(_minHz, "Lowest frequency", 20, 2000, 10, x => $"{x:0} Hz", x => Vz(s => s.MinHz = x)));
        root.Children.Add(SliderRow(_maxHz, "Highest frequency", 2000, 20000, 100, x => $"{x / 1000:0.0} kHz", x => Vz(s => s.MaxHz = x)));
        root.Children.Add(SliderRow(_speed, "Animation speed", 0.25, 3, 0.05, x => $"{x:0.00}x", x => Vz(s => s.Speed = x)));
        root.Children.Add(SliderRow(_beat, "Beat reaction", 0, 1, 0.05, x => $"{x * 100:0}%", x => Vz(s => s.BeatReaction = x)));

        var colours = Wrap();
        colours.Children.Add(new TextBlock { Text = "Colour mode", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach ((string _, string label) in VisualizerSettings.ColorModes) _color.Items.Add(label);
        _color.MinWidth = 170;
        _color.Margin = new Thickness(0, 0, 12, 0);
        _color.SelectionChanged += (_, _) =>
        {
            if (_loading || _color.SelectedIndex < 0) return;
            Vz(s => s.ColorMode = VisualizerSettings.ColorModes[_color.SelectedIndex].Key);
            ShowColourRows();
        };
        colours.Children.Add(_color);
        _singleRow.Children.Add(new TextBlock { Text = "Colour", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _singleRow.Children.Add(_single);
        _single.ValueChanged += hex =>
        {
            // A valid colour (typed, pasted or picked on the wheel) is used at once; half-typed text is left alone until it is complete.
            if (_loading || hex.Length == 0) return;
            Vz(s => s.SingleColor = hex);
        };
        colours.Children.Add(_singleRow);
        _customRow.Children.Add(new TextBlock { Text = "Low sounds", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        _customRow.Children.Add(_custom1);
        _customRow.Children.Add(new TextBlock { Text = "Middle", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) });
        _customRow.Children.Add(_custom2);
        _customRow.Children.Add(new TextBlock { Text = "High sounds", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) });
        _customRow.Children.Add(_custom3);
        _custom1.ValueChanged += hex => { if (!_loading && hex.Length > 0) Vz(s => s.CustomColor1 = hex); };
        _custom2.ValueChanged += hex => { if (!_loading && hex.Length > 0) Vz(s => s.CustomColor2 = hex); };
        _custom3.ValueChanged += hex => { if (!_loading && hex.Length > 0) Vz(s => s.CustomColor3 = hex); };
        colours.Children.Add(_customRow);
        root.Children.Add(colours);
        root.Children.Add(Check(_artwork, "Match the colours of the playing song's artwork (with the default Drift colours; the Island does not have to be showing)", x => Vz(s => s.ArtworkColors = x)));

        var perf = Wrap();
        perf.Children.Add(new TextBlock { Text = "Performance", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach (string label in new[] { "Smooth (60 fps)", "Balanced (30 fps)", "Power saver (20 fps, fewer details)" }) _perf.Items.Add(label);
        _perf.MinWidth = 260;
        _perf.SelectionChanged += (_, _) =>
        {
            if (_loading || _perf.SelectedIndex < 0) return;
            Vz(s =>
            {
                s.Fps = _perf.SelectedIndex == 0 ? 60 : _perf.SelectedIndex == 1 ? 30 : 20;
                s.PowerSaver = _perf.SelectedIndex == 2;
            });
        };
        perf.Children.Add(_perf);
        root.Children.Add(perf);

        root.Children.Add(Check(_battery, "Use power saver while on battery (laptops only; the Performance setting above applies when plugged in)", x => Vz(s => s.PowerSaverOnBattery = x)));
        root.Children.Add(Check(_island, "Show a mini visualizer in the expanded Dynamic Island", x => Vz(s => s.ShowInIsland = x)));
        root.Children.Add(Note("The mini visualizer sits above the Island's controls; everything else on the Island stays as it is.", 0));
        root.Children.Add(Title("On the desktop"));
        root.Children.Add(Note("Two more places to show the same live picture, using the same audio listener. Both stay on when this window is closed or minimised, and come back when Drift starts."));
        root.Children.Add(Check(_floatOn, "Floating mini visualizer (a small window you can drag and resize; right-click it for presets)", x => { _modes.SetFloating(x); Load(); }));
        root.Children.Add(SliderRow(_floatOpacity, "Floating opacity", 0.3, 1, 0.05, x => $"{x * 100:0}%", x => { _studio.Settings.Floating.Opacity = x; _studio.Settings.Floating.Normalize(); _studio.SaveSoon(); _modes.Apply(); }));
        root.Children.Add(Check(_floatTop, "Keep the floating visualizer on top of other windows", x => { _studio.Settings.Floating.AlwaysOnTop = x; _studio.SaveSoon(); _modes.Apply(); }));
        root.Children.Add(Check(_edgeOn, "Edge visualizer (a glow along the screen edges that reacts to the sound; clicks pass through it)", x => { _modes.SetEdge(x); Load(); }));
        root.Children.Add(Check(_edgeAll, "Edge visualizer on every monitor (off: only the main monitor)", x => { _studio.Settings.Edge.AllMonitors = x; _studio.SaveSoon(); _modes.Apply(); }));
        root.Children.Add(Check(_edgeHide, "Hide the edge visualizer while a full-screen app, game or video is in front (off: it stays on top of them; Drift's screen saver always hides it)", x => { _studio.Settings.Edge.HideInFullscreen = x; _studio.SaveSoon(); _modes.CheckFront(showAtOnce: true); }));
        root.Children.Add(SliderRow(_edgeCoverage, "How far the edge glow reaches into the screen", EdgeModeSettings.MinCoverage, EdgeModeSettings.MaxCoverage, 0.01, x => $"{x * 100:0}% of the screen", x => { _studio.Settings.Edge.Coverage = x; _studio.Settings.Edge.Normalize(); _studio.SaveSoon(); _modes.Apply(); }));
        root.Children.Add(SliderRow(_edgeOpacity, "Edge intensity", 0.2, 1, 0.05, x => $"{x * 100:0}%", x => { _studio.Settings.Edge.Opacity = x; _studio.Settings.Edge.Normalize(); _studio.SaveSoon(); _modes.Apply(); }));
        root.Children.Add(Note("The edge visualizer shows nothing while no sound is playing. Switch it off here if it is ever in the way."));
        _ = v;
        return root;
    }

    /// <summary>Fills the source list: system audio, the Drift Player, and every application that has an audio session (the saved one is kept even when it is not running).</summary>
    private void RefreshSources()
    {
        IReadOnlyList<AudioApp> apps;
        try { apps = _listApps(); } catch (Exception ex) { AppLog.Error("Listing the audio applications failed", ex); apps = Array.Empty<AudioApp>(); }
        AudioSourceSelection current = _studio.Settings.Source.ToSelection();
        _loading = true;
        try
        {
            _sourceChoices.Clear();
            _source.Items.Clear();
            void Add(AudioSourceSelection sel, string label)
            {
                _sourceChoices.Add(sel);
                _source.Items.Add(label);
            }

            Add(AudioSourceSelection.System, "System audio (everything Windows plays)");
            Add(AudioSourceSelection.Player, "Drift Player (the player in this window)");
            foreach (AudioApp app in apps) Add(AudioSourceSelection.ForApp(app.Key), app.Name + (app.Playing ? "  -  playing now" : "  -  quiet"));
            if (current.Kind == AudioSourceKind.App && !_sourceChoices.Contains(current)) Add(current, current.Label + "  -  not running");
            _source.SelectedIndex = Math.Max(0, _sourceChoices.IndexOf(current));
        }
        finally
        {
            _loading = false;
        }

        UpdateSourceStatus();
    }

    private void UpdateSourceStatus()
    {
        AudioAnalysisService a = _studio.Analysis;
        AudioFrame? frame = a.Latest;
        bool fresh = frame is not null && Environment.TickCount64 - frame.TickMs < 600;
        string label = a.Source.Label;
        if (a.Leases == 0) _sourceStatus.Text = $"Listening to {label} starts when a visualizer is on screen, and stops when the last one closes.";
        else if (a.Running) _sourceStatus.Text = fresh ? $"Listening to {label}." : $"Listening to {label}: no sound is coming from it right now.";
        else _sourceStatus.Text = a.Problem.Length > 0 ? a.Problem : $"Waiting for {label}...";
        double bpm = fresh ? frame!.Bpm : 0, confidence = fresh ? frame!.BpmConfidence : 0;
        _bpmText.Text = BpmDisplay.Format(bpm, confidence);
        _bpmNote.Text = BpmDisplay.Describe(bpm, confidence, fresh);
    }

    /// <summary>The one-colour box shows only in "One colour" mode and the three wheel colours only in "Custom spectrum" mode.</summary>
    private void ShowColourRows()
    {
        string mode = _studio.Settings.Visualizer.ColorMode;
        _singleRow.Visibility = mode == "single" ? Visibility.Visible : Visibility.Collapsed;
        _customRow.Visibility = mode == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnVisualizerChanged() => Dispatcher.BeginInvoke(new Action(Load));

    /// <summary>The Dynamic Island (or anything else) changed the equalizer: show it here. Changes made in this window are ignored (it already shows them).</summary>
    private void OnEqEdited(object? origin)
    {
        if (ReferenceEquals(origin, this)) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Load();
            UpdateEqState();
        }));
    }

    /// <summary>Redraws the equalizer controls from the saved settings; tests call this where the real window would receive the event on its dispatcher.</summary>
    internal void SyncEqualizerForTest()
    {
        Load();
        UpdateEqState();
    }

    private void Vz(Action<VisualizerSettings> change)
    {
        change(_studio.Settings.Visualizer);
        _studio.Settings.Visualizer.Normalize();
        _studio.SaveSoon();
        UpdateVizPresetState();
    }

    private void UpdateVizPresetState()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        bool custom = VisualizerPresets.IsCustom(v, v.Preset);
        bool modified = VisualizerPresets.IsModified(v);
        _vModified.Text = modified ? "(changed from \"" + v.Preset + "\")" : "";
        _vSave.IsEnabled = custom && modified;
        _vRename.IsEnabled = custom;
        _vDelete.IsEnabled = custom;
        _vReset.IsEnabled = modified;
    }

    private void SaveVizPreset()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        if (!VisualizerPresets.IsCustom(v, v.Preset)) { SaveVizPresetAs(); return; }
        _vMessage.Text = VisualizerPresets.SaveCustom(v, v.Preset) ?? $"Saved \"{v.Preset}\".";
        _studio.SaveSoon();
        Load();
    }

    private void SaveVizPresetAs()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        var prompt = new NamePrompt("Save preset", VisualizerPresets.IsBuiltIn(v.Preset) ? "My " + v.Preset : v.Preset, n => VisualizerPresets.ValidateName(v, n, n)) { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() != true) return;
        if (VisualizerPresets.IsCustom(v, prompt.Value)
            && MessageBox.Show(Window.GetWindow(this), $"Replace your preset \"{prompt.Value}\" with the current look?", "Drift", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _vMessage.Text = VisualizerPresets.SaveCustom(v, prompt.Value) ?? $"Saved \"{prompt.Value}\".";
        _studio.SaveSoon();
        Load();
    }

    private void DuplicateVizPreset()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        string from = v.Preset;
        var prompt = new NamePrompt("Duplicate preset", VisualizerPresets.SuggestCopyName(v, from), n => VisualizerPresets.ValidateName(v, n)) { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() != true) return;
        string? error = VisualizerPresets.Duplicate(v, from, prompt.Value);
        _vMessage.Text = error ?? $"Made \"{prompt.Value}\" from \"{from}\".";
        if (error is null) VisualizerPresets.Apply(v, prompt.Value);
        _studio.SaveSoon();
        Load();
    }

    private void RenameVizPreset()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        string from = v.Preset;
        if (!VisualizerPresets.IsCustom(v, from)) { _vMessage.Text = "Only your own presets can be renamed. Duplicate a built-in one first."; return; }
        var prompt = new NamePrompt("Rename preset", from, n => VisualizerPresets.ValidateName(v, n, from)) { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() != true) return;
        _vMessage.Text = VisualizerPresets.Rename(v, from, prompt.Value) ?? $"Renamed to \"{prompt.Value}\".";
        _studio.SaveSoon();
        Load();
    }

    private void DeleteVizPreset()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        string name = v.Preset;
        if (!VisualizerPresets.IsCustom(v, name)) { _vMessage.Text = "Only your own presets can be deleted. The built-in presets always stay."; return; }
        if (MessageBox.Show(Window.GetWindow(this), $"Delete the preset \"{name}\"? The picture stays as it is.", "Drift", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _vMessage.Text = VisualizerPresets.Delete(v, name) ?? $"Deleted \"{name}\".";
        _studio.SaveSoon();
        Load();
    }

    /// <summary>Reads the saved settings into every control (without writing them back).</summary>
    private void Load()
    {
        _loading = true;
        try
        {
            EqSettings s = _studio.Settings.Equalizer;
            _enabled.IsChecked = s.Enabled;
            _prevent.IsChecked = s.PreventClipping;
            _preset.Items.Clear();
            foreach (string name in EqPresets.Names(s)) _preset.Items.Add(name);
            _preset.SelectedItem = _preset.Items.Cast<string>().FirstOrDefault(n => string.Equals(n, s.Preset, StringComparison.OrdinalIgnoreCase));
            _preamp.Value = s.PreampDb;
            for (int i = 0; i < EqBands.Count; i++) _band[i].Value = s.Bands[i];

            VisualizerSettings v = _studio.Settings.Visualizer;
            _style.SelectedIndex = Math.Max(0, Array.FindIndex(VisualizerSettings.Styles, x => x.Key == v.Style));
            Set(_sens, v.Sensitivity);
            Set(_smooth, v.Smoothing);
            Set(_minHz, v.MinHz);
            Set(_maxHz, v.MaxHz);
            Set(_speed, v.Speed);
            Set(_beat, v.BeatReaction);
            _color.SelectedIndex = Math.Max(0, Array.FindIndex(VisualizerSettings.ColorModes, x => x.Key == v.ColorMode));
            _single.SetValue(v.SingleColor);
            _custom1.SetValue(v.CustomColor1);
            _custom2.SetValue(v.CustomColor2);
            _custom3.SetValue(v.CustomColor3);
            ShowColourRows();
            _artwork.IsChecked = v.ArtworkColors;
            _island.IsChecked = v.ShowInIsland;
            _battery.IsChecked = v.PowerSaverOnBattery;
            _perf.SelectedIndex = v.PowerSaver ? 2 : v.Fps <= 30 ? 1 : 0;
            _vpreset.Items.Clear();
            foreach (string name in VisualizerPresets.Names(v)) _vpreset.Items.Add(name);
            _vpreset.SelectedItem = _vpreset.Items.Cast<string>().FirstOrDefault(n => string.Equals(n, v.Preset, StringComparison.OrdinalIgnoreCase));
            PresetPicker.Rebuild();
            FloatingModeSettings fl = _studio.Settings.Floating;
            EdgeModeSettings eg = _studio.Settings.Edge;
            _floatOn.IsChecked = fl.Enabled;
            _floatTop.IsChecked = fl.AlwaysOnTop;
            Set(_floatOpacity, fl.Opacity);
            _edgeOn.IsChecked = eg.Enabled;
            _edgeAll.IsChecked = eg.AllMonitors;
            _edgeHide.IsChecked = eg.HideInFullscreen;
            Set(_edgeOpacity, eg.Opacity);
            Set(_edgeCoverage, eg.Coverage);
        }
        finally
        {
            _loading = false;
        }

        UpdateEqState();
        UpdateVizPresetState();
    }

    private void Set(Slider s, double value)
    {
        s.Value = value;
        if (_values.TryGetValue(s, out TextBlock? t) && _fmt.TryGetValue(s, out Func<double, string>? f)) t.Text = f(value);
    }

    // For the tests.
    internal IReadOnlyList<Slider> Bands => _band;
    internal Slider PreampSlider => _preamp;
    internal ComboBox PresetBox => _preset;
    internal CheckBox EnabledBox => _enabled;
    internal ComboBox StyleBox => _style;
    internal string Message => _message.Text;
    internal ComboBox SourceBox => _source;
    internal IReadOnlyList<AudioSourceSelection> SourceChoices => _sourceChoices;
    internal string SourceStatusText => _sourceStatus.Text;
    internal string BpmTextValue => _bpmText.Text;
    internal void RefreshSourcesForTest() => RefreshSources();
    internal void UpdateSourceStatusForTest() => UpdateSourceStatus();
    internal ComboBox VizPresetBox => _vpreset;
    internal string VizMessage => _vMessage.Text;
    internal CheckBox FloatingBox => _floatOn;
    internal CheckBox EdgeBox => _edgeOn;

    internal CheckBox EdgeHideBox => _edgeHide;

    internal CheckBox BatteryBox => _battery;

    internal Slider EdgeCoverageSlider => _edgeCoverage;

    internal bool CustomColourRowVisible => _customRow.Visibility == Visibility.Visible;

    internal bool SingleColourRowVisible => _singleRow.Visibility == Visibility.Visible;

    internal Appearance.ColorField[] CustomColourFields => new[] { _custom1, _custom2, _custom3 };

    internal ComboBox ColourModeBox => _color;
    internal TextBlock VizModifiedText => _vModified;
    internal Button VizSaveButton => _vSave;
    internal void SaveVizPresetForTest(string name)
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        _vMessage.Text = VisualizerPresets.SaveCustom(v, name) ?? $"Saved \"{name}\".";
        _studio.SaveSoon();
        Load();
    }
    internal void ReloadForTest() => Load();
    internal void SaveAsNewForTest(string name)
    {
        EqSettings s = _studio.Settings.Equalizer;
        _message.Text = EqPresets.SaveCustom(s, name) ?? $"Saved \"{name}\".";
        _studio.Edited(this);
        Load();
    }
}
