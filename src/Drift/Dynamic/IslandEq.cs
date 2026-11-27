using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Drift.Audio;

namespace Drift.Dynamic;

/// <summary>
/// One equalizer slider for the Island, drawn flat in the Island's colours: vertical for a band, horizontal for the preamp. Unlike the volume and seek bars it
/// reports the value while it is being dragged, so the sound changes live. Double-click puts it back to 0 dB; the wheel moves it a step.
/// </summary>
internal sealed class IslandEqBand : FrameworkElement
{
    public const double Step = 0.5;
    private const double Pad = 7;
    private readonly bool _horizontal;
    private readonly Brush _fg;
    private double _value;
    private bool _dragging;

    public IslandEqBand(bool horizontal, Brush fg, double min = EqBands.MinGain, double max = EqBands.MaxGain)
    {
        _horizontal = horizontal;
        _fg = fg;
        Minimum = min;
        Maximum = max;
        if (horizontal) Height = 20; else Height = 84;
        Cursor = Cursors.Hand;
        Focusable = false;
        SnapsToDevicePixels = true;
    }

    public double Minimum { get; }
    public double Maximum { get; }

    /// <summary>Raised on every change the user makes, including while dragging.</summary>
    public event Action<double>? Changing;

    public bool IsDragging => _dragging;

    public double Value
    {
        get => _value;
        set
        {
            double v = Math.Clamp(double.IsNaN(value) ? 0 : value, Minimum, Maximum);
            if (_dragging || Math.Abs(v - _value) < 1e-9) return; // the drag wins over a refresh
            _value = v;
            InvalidateVisual();
        }
    }

    /// <summary>What a click or drag at a position along the control means, in dB (snapped to half a dB).</summary>
    internal double ValueAtFraction(double fractionFromLow)
    {
        double f = Math.Clamp(fractionFromLow, 0, 1);
        return Math.Round((Minimum + f * (Maximum - Minimum)) / Step) * Step;
    }

    /// <summary>Sets the value as the user would and reports it (used by tests, which cannot move the real mouse).</summary>
    internal void SimulateUserSet(double db)
    {
        double v = Math.Clamp(db, Minimum, Maximum);
        _value = v;
        InvalidateVisual();
        Changing?.Invoke(v);
    }

    private double FractionAt(Point p)
    {
        double len = (_horizontal ? ActualWidth : ActualHeight) - 2 * Pad;
        if (len <= 0) return 0.5;
        return _horizontal ? (p.X - Pad) / len : 1 - (p.Y - Pad) / len; // up is more gain
    }

    private void Apply(Point p)
    {
        double v = ValueAtFraction(FractionAt(p));
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v;
        InvalidateVisual();
        Changing?.Invoke(v);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            SimulateUserSet(0);
            return;
        }

        _dragging = true;
        CaptureMouse();
        Apply(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) Apply(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_dragging) return;
        Apply(e.GetPosition(this));
        _dragging = false;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = false; // capture taken away (a window change, Alt+Tab): never stay stuck in a drag
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        double v = Math.Clamp(_value + (e.Delta > 0 ? 1 : -1), Minimum, Maximum);
        if (Math.Abs(v - _value) < 1e-9) return;
        SimulateUserSet(v);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var track = new SolidColorBrush(Color.FromArgb(0x44, 0x80, 0x80, 0x80));
        double f = (_value - Minimum) / (Maximum - Minimum);
        double zero = (0 - Minimum) / (Maximum - Minimum);
        if (_horizontal)
        {
            double len = w - 2 * Pad, y = h / 2;
            dc.DrawRoundedRectangle(track, null, new Rect(Pad, y - 2, len, 4), 2, 2);
            double x0 = Pad + zero * len, x1 = Pad + f * len;
            dc.DrawRoundedRectangle(_fg, null, new Rect(Math.Min(x0, x1), y - 2, Math.Abs(x1 - x0), 4), 2, 2);
            dc.DrawEllipse(_fg, null, new Point(x1, y), 5, 5);
        }
        else
        {
            double len = h - 2 * Pad, x = w / 2;
            dc.DrawRoundedRectangle(track, null, new Rect(x - 2, Pad, 4, len), 2, 2);
            double y0 = Pad + (1 - zero) * len, y1 = Pad + (1 - f) * len;
            dc.DrawRoundedRectangle(_fg, null, new Rect(x - 2, Math.Min(y0, y1), 4, Math.Abs(y1 - y0)), 2, 2);
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x88, 0x80, 0x80, 0x80)), 1), new Point(x - 6, y0), new Point(x + 6, y0));
            dc.DrawEllipse(_fg, null, new Point(x, y1), 5, 5);
        }
    }
}

/// <summary>
/// The equalizer inside the expanded Island: on/off, the preset, the preamp and all ten bands. It has no sound code of its own: every change goes through
/// <see cref="AudioStudio.EditEqualizer"/>, the same call Audio Studio uses, so the one filter engine and the one saved setting are shared and either place
/// shows the other's changes.
/// </summary>
internal sealed class IslandEqPanel : Border
{
    private readonly AudioStudio _studio;
    private readonly Brush _fg, _fgDim;
    private readonly Action? _interacted;
    private readonly Button _power, _prev, _next, _reset;
    private readonly TextBlock _powerText = new(), _presetName = new(), _preampValue = new();
    private readonly TextBlock _dot = new() { Text = "●", FontSize = 10, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly IslandEqBand _preamp;
    private readonly IslandEqBand[] _bands = new IslandEqBand[EqBands.Count];
    private readonly TextBlock[] _bandValues = new TextBlock[EqBands.Count];
    private readonly Grid _bandGrid = new();
    private bool _attached;

    public IslandEqPanel(AudioStudio studio, Brush fg, Brush fgDim, Func<ControlTemplate> template, Action? interacted = null)
    {
        _studio = studio;
        _fg = fg;
        _fgDim = fgDim;
        _interacted = interacted;
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(10, 8, 10, 8);
        Margin = new Thickness(0, 10, 0, 0);
        Background = new SolidColorBrush(Color.FromArgb(0x22, 0x80, 0x80, 0x80));

        Button Make(UIElement content, string tip, string automation, Action click, Thickness pad)
        {
            var b = new Button { Content = content, Template = template(), Padding = pad, Cursor = Cursors.Hand, Focusable = false, ToolTip = tip, Background = Brushes.Transparent };
            System.Windows.Automation.AutomationProperties.SetName(b, automation);
            b.Click += (_, _) =>
            {
                _interacted?.Invoke();
                click();
            };
            return b;
        }

        _powerText.FontSize = 11;
        var powerRow = new StackPanel { Orientation = Orientation.Horizontal };
        powerRow.Children.Add(_dot);
        powerRow.Children.Add(_powerText);
        _power = Make(powerRow, "Turn the equalizer on or off (the same switch as in Audio Studio)", "Equalizer", Toggle, new Thickness(9, 4, 9, 4));
        _prev = Make(Glyph("‹"), "Previous preset", "Previous equalizer preset", () => Step(-1), new Thickness(8, 2, 8, 2));
        _next = Make(Glyph("›"), "Next preset", "Next equalizer preset", () => Step(1), new Thickness(8, 2, 8, 2));
        _reset = Make(new TextBlock { Text = "Reset", FontSize = 11, Foreground = _fg }, "Put the sliders back to how the selected preset was saved", "Reset equalizer", Reset, new Thickness(8, 4, 8, 4));
        _presetName.FontSize = 12;
        _presetName.Foreground = _fg;
        _presetName.TextTrimming = TextTrimming.CharacterEllipsis;
        _presetName.VerticalAlignment = VerticalAlignment.Center;
        _presetName.TextAlignment = TextAlignment.Center;

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 40 });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var stepper = new Grid { Margin = new Thickness(6, 0, 6, 0) };
        stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_prev, 0);
        Grid.SetColumn(_presetName, 1);
        Grid.SetColumn(_next, 2);
        stepper.Children.Add(_prev);
        stepper.Children.Add(_presetName);
        stepper.Children.Add(_next);
        Grid.SetColumn(_power, 0);
        Grid.SetColumn(stepper, 1);
        Grid.SetColumn(_reset, 2);
        header.Children.Add(_power);
        header.Children.Add(stepper);
        header.Children.Add(_reset);

        var preampRow = new Grid { Margin = new Thickness(2, 8, 2, 0) };
        preampRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        preampRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        preampRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 44 });
        var preampLabel = new TextBlock { Text = "Preamp", FontSize = 11, Foreground = _fgDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        _preamp = new IslandEqBand(true, _fg);
        _preamp.Changing += db => Edit(s => s.PreampDb = db);
        System.Windows.Automation.AutomationProperties.SetName(_preamp, "Equalizer preamp");
        _preampValue.FontSize = 11;
        _preampValue.Foreground = _fgDim;
        _preampValue.TextAlignment = TextAlignment.Right;
        _preampValue.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(preampLabel, 0);
        Grid.SetColumn(_preamp, 1);
        Grid.SetColumn(_preampValue, 2);
        preampRow.Children.Add(preampLabel);
        preampRow.Children.Add(_preamp);
        preampRow.Children.Add(_preampValue);

        _bandGrid.Margin = new Thickness(0, 8, 0, 0);
        for (int i = 0; i < EqBands.Count; i++)
        {
            _bandGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int band = i;
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
            _bandValues[i] = new TextBlock { FontSize = 9, Foreground = _fgDim, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.None };
            _bands[i] = new IslandEqBand(false, _fg);
            _bands[i].Changing += db => Edit(s => s.Bands[band] = db);
            System.Windows.Automation.AutomationProperties.SetName(_bands[i], EqBands.Labels[i] + " hertz band");
            var label = new TextBlock { Text = EqBands.Labels[i], FontSize = 9, Foreground = _fgDim, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
            col.Children.Add(_bandValues[i]);
            col.Children.Add(_bands[i]);
            col.Children.Add(label);
            Grid.SetColumn(col, i);
            _bandGrid.Children.Add(col);
        }

        var root = new StackPanel();
        root.Children.Add(header);
        root.Children.Add(preampRow);
        root.Children.Add(_bandGrid);
        Child = root;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        Refresh();
    }

    private TextBlock Glyph(string text) => new() { Text = text, FontSize = 18, Foreground = _fg, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -3, 0, 0) };

    internal IReadOnlyList<IslandEqBand> Bands => _bands;
    internal IslandEqBand Preamp => _preamp;
    internal Button PowerButton => _power;
    internal Button PreviousPresetButton => _prev;
    internal Button NextPresetButton => _next;
    internal Button ResetButton => _reset;
    internal string PresetText => _presetName.Text;
    internal string PowerText => _powerText.Text;

    /// <summary>Starts following changes made elsewhere (Audio Studio). Called when the panel is shown.</summary>
    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _studio.EqEdited += OnEdited;
        Refresh();
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _studio.EqEdited -= OnEdited;
    }

    private void OnEdited(object? origin)
    {
        if (ReferenceEquals(origin, this)) return;
        Dispatcher.BeginInvoke(new Action(Refresh));
    }

    /// <summary>Raised after the user changed something here (the Island uses it to redraw its EQ ON/OFF button at once).</summary>
    public event Action? Edited;

    private void Edit(Action<EqSettings> change)
    {
        _interacted?.Invoke();
        _studio.EditEqualizer(change, this);
        Refresh();
        Edited?.Invoke();
    }

    private void Toggle() => Edit(s => s.Enabled = !s.Enabled);

    private void Reset() => Edit(EqPresets.Reset);

    private void Step(int by)
    {
        EqSettings s = _studio.Settings.Equalizer;
        List<string> names = EqPresets.Names(s).ToList();
        int at = Math.Max(0, names.FindIndex(n => string.Equals(n, s.Preset, StringComparison.OrdinalIgnoreCase)));
        string next = names[((at + by) % names.Count + names.Count) % names.Count];
        Edit(e => EqPresets.Apply(e, next));
    }

    /// <summary>Redraws everything from the saved equalizer settings.</summary>
    public void Refresh()
    {
        EqSettings s = _studio.Settings.Equalizer;
        bool on = s.Enabled;
        _powerText.Text = on ? "EQ ON" : "EQ OFF";
        _powerText.Foreground = on ? _fg : _fgDim;
        _powerText.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        _dot.Text = on ? "●" : "○";
        _dot.Foreground = on ? _fg : _fgDim;
        _power.Background = on ? new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)) : Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(_power, on ? "Equalizer, on" : "Equalizer, off");
        _presetName.Text = EqPresets.IsModified(s) ? s.Preset + " *" : s.Preset;
        _presetName.ToolTip = EqPresets.IsModified(s) ? "The sliders were changed from the \"" + s.Preset + "\" preset" : s.Preset;
        _preamp.Value = s.PreampDb;
        _preampValue.Text = FormattableString.Invariant($"{s.PreampDb:+0.#;-0.#;0} dB");
        for (int i = 0; i < EqBands.Count; i++)
        {
            _bands[i].Value = s.Bands[i];
            _bandValues[i].Text = FormattableString.Invariant($"{s.Bands[i]:+0.#;-0.#;0}");
        }

        _bandGrid.Opacity = on ? 1 : 0.5; // still adjustable while off, like in Audio Studio, but plainly not in effect
        _reset.IsEnabled = EqPresets.IsModified(s);
        _reset.Opacity = _reset.IsEnabled ? 1 : 0.45;
    }
}

/// <summary>
/// Visualizer presets inside the expanded Island: step through them or pick one from the gallery. Choosing one changes the one shared look, so the edge
/// visualizer, the floating window and the Island's own strip all follow at once.
/// </summary>
internal sealed class IslandPresetPanel : Border
{
    private readonly AudioStudio _studio;
    private readonly TextBlock _name = new();
    private readonly Action? _interacted;
    private bool _attached;

    public IslandPresetPanel(AudioStudio studio, Brush fg, Brush fgDim, Func<ControlTemplate> template, Action? interacted = null)
    {
        _studio = studio;
        _interacted = interacted;
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(10, 8, 10, 6);
        Margin = new Thickness(0, 10, 0, 0);
        Background = new SolidColorBrush(Color.FromArgb(0x22, 0x80, 0x80, 0x80));

        Button Arrow(string glyph, string tip, int by)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = glyph, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = fg, Margin = new Thickness(0, -3, 0, 0) },
                Template = template(), Padding = new Thickness(8, 2, 8, 2), Cursor = Cursors.Hand, Focusable = false, ToolTip = tip, Background = Brushes.Transparent,
            };
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            b.Click += (_, _) => StepBy(by);
            return b;
        }

        Prev = Arrow("‹", "Previous visualizer preset", -1);
        Next = Arrow("›", "Next visualizer preset", 1);
        _name.FontSize = 12;
        _name.Foreground = fg;
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _name.TextAlignment = TextAlignment.Center;
        _name.VerticalAlignment = VerticalAlignment.Center;
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(Prev, 0);
        Grid.SetColumn(_name, 1);
        Grid.SetColumn(Next, 2);
        head.Children.Add(Prev);
        head.Children.Add(_name);
        head.Children.Add(Next);
        Picker = new VisualizerPresetPicker(studio, fg, fgDim, compact: true) { Margin = new Thickness(0, 6, 0, 0) };
        var root = new StackPanel();
        root.Children.Add(head);
        root.Children.Add(Picker);
        Child = root;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        Refresh();
    }

    internal Button Prev { get; }
    internal Button Next { get; }
    internal VisualizerPresetPicker Picker { get; }
    internal string NameText => _name.Text;

    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _studio.VisualizerChanged += OnChanged;
        Picker.Attach();
        Refresh();
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _studio.VisualizerChanged -= OnChanged;
        Picker.Detach();
    }

    private void OnChanged() => Dispatcher.BeginInvoke(new Action(Refresh));

    private void StepBy(int by)
    {
        _interacted?.Invoke();
        _studio.ApplyVisualizerPreset(VisualizerPresets.Step(_studio.Settings.Visualizer, by));
        Refresh();
    }

    public void Refresh()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        _name.Text = VisualizerPresets.IsModified(v) ? v.Preset + " *" : v.Preset;
        Picker.Rebuild();
    }
}
