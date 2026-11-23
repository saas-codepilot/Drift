using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Drift.Appearance;

/// <summary>
/// Drift's colour picker panel: a saturation/brightness square, a hue bar, HEX and RGB entry, preset palettes, the user's saved custom colours and a reset button.
/// It is the only colour picker in the app. <see cref="ColorField"/> hosts it in a popup next to a swatch.
/// </summary>
internal sealed class ColorPickerPanel : StackPanel
{
    private const double SquareW = 248, SquareH = 150, HueH = 16;
    private readonly Canvas _square = new() { Width = SquareW, Height = SquareH, Cursor = Cursors.Cross, ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Rectangle _squareHue = new() { Width = SquareW, Height = SquareH };
    private readonly Ellipse _squareThumb = new() { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false, Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.9 } };
    private readonly Canvas _hueBar = new() { Width = SquareW, Height = HueH, Cursor = Cursors.Hand, Background = Brushes.Transparent };
    private readonly Rectangle _hueThumb = new() { Width = 5, Height = HueH + 4, Stroke = Brushes.White, StrokeThickness = 2, RadiusX = 2, RadiusY = 2, IsHitTestVisible = false, Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9 } };
    private readonly Border _newSwatch = new() { Height = 30, CornerRadius = new CornerRadius(8, 0, 0, 8), BorderThickness = new Thickness(1) };
    private readonly Border _oldSwatch = new() { Height = 30, CornerRadius = new CornerRadius(0, 8, 8, 0), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = "The colour you started with. Click to go back to it." };
    private readonly WrapPanel _presetWrap = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly WrapPanel _customWrap = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly ComboBox _paletteBox = new() { Margin = new Thickness(0, 14, 0, 0) };
    private double _h, _s, _v = 1;
    private bool _updating;
    private Color _original;

    public ColorPickerPanel(Color start, Color original)
    {
        Width = SquareW;
        _original = original;

        _squareHue.Fill = new SolidColorBrush(Colors.Red);
        _square.Children.Add(_squareHue);
        _square.Children.Add(new Rectangle
        {
            Width = SquareW, Height = SquareH, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(1, 0)),
        });
        _square.Children.Add(new Rectangle
        {
            Width = SquareW, Height = SquareH, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, new Point(0, 0), new Point(0, 1)),
        });
        _square.Children.Add(_squareThumb);
        Drag(_square, p => { _s = Math.Clamp(p.X / SquareW, 0, 1); _v = 1 - Math.Clamp(p.Y / SquareH, 0, 1); Commit(); });
        Children.Add(new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = _square, Width = SquareW, Height = SquareH });

        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(ColorPalette.FromHsv(i * 60, 1, 1), i / 6.0));
        _hueBar.Children.Add(new Border { Width = SquareW, Height = HueH, CornerRadius = new CornerRadius(8), Background = rainbow, IsHitTestVisible = false });
        _hueBar.Children.Add(_hueThumb);
        Canvas.SetTop(_hueThumb, -2);
        Drag(_hueBar, p => { _h = Math.Clamp(p.X / SquareW, 0, 1) * 360; if (_h >= 360) _h = 359.999; Commit(); });
        _hueBar.Margin = new Thickness(0, 10, 0, 0);
        Children.Add(_hueBar);

        // before / after
        var compare = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        compare.ColumnDefinitions.Add(new ColumnDefinition());
        compare.ColumnDefinitions.Add(new ColumnDefinition());
        _newSwatch.SetResourceReference(Border.BorderBrushProperty, "Line");
        _oldSwatch.SetResourceReference(Border.BorderBrushProperty, "Line");
        _newSwatch.ToolTip = "The new colour";
        _oldSwatch.MouseLeftButtonUp += (_, _) => SetColor(_original, raise: true);
        Grid.SetColumn(_oldSwatch, 1);
        compare.Children.Add(_newSwatch);
        compare.Children.Add(_oldSwatch);
        Children.Add(compare);

        // HEX and RGB
        var entry = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        entry.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.9, GridUnitType.Star) });
        for (int i = 0; i < 3; i++) entry.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        HexBox = new TextBox { MaxLength = 9, ToolTip = "HEX colour, such as #6CB1FF", VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        HexBox.TextChanged += (_, _) => { if (!_updating && ColorPalette.TryParse(HexBox.Text, out Color c)) SetColor(c, raise: true, fromText: true); };
        entry.Children.Add(HexBox);
        for (int i = 0; i < 3; i++)
        {
            int channel = i;
            var box = new TextBox { MaxLength = 3, ToolTip = new[] { "Red", "Green", "Blue" }[i] + " (0 to 255)", VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, i == 2 ? 0 : 4, 0) };
            box.TextChanged += (_, _) =>
            {
                if (_updating || !int.TryParse(box.Text, out int n) || n < 0 || n > 255) return;
                Color c = Current;
                SetColor(Color.FromRgb(channel == 0 ? (byte)n : c.R, channel == 1 ? (byte)n : c.G, channel == 2 ? (byte)n : c.B), raise: true, fromText: true);
            };
            Grid.SetColumn(box, i + 1);
            entry.Children.Add(box);
            RgbBoxes[i] = box;
        }

        Children.Add(entry);
        var labels = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.9, GridUnitType.Star) });
        for (int i = 0; i < 3; i++) labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string[] names = { "HEX", "R", "G", "B" };
        for (int i = 0; i < 4; i++)
        {
            var t = new TextBlock { Text = names[i], FontSize = 10.5, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Subtle");
            Grid.SetColumn(t, i);
            labels.Children.Add(t);
        }

        Children.Add(labels);

        // preset palettes
        foreach (PaletteSet set in ColorPalette.Presets) _paletteBox.Items.Add(set.Name);
        _paletteBox.SelectedIndex = 0;
        _paletteBox.SelectionChanged += (_, _) => FillPresets();
        Children.Add(Caption("Palettes", _paletteBox));
        Children.Add(_presetWrap);
        FillPresets();

        // custom colours
        var customHead = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var save = new Button { Content = "+ Save", Padding = new Thickness(10, 2, 10, 2), MinHeight = 24, MinWidth = 0, FontSize = 11.5, ToolTip = "Save this colour to your custom colours" };
        save.Click += (_, _) => { AppearanceService.Shared.RememberColor(ColorPalette.ToHex(Current)); FillCustom(); };
        DockPanel.SetDock(save, Dock.Right);
        customHead.Children.Add(save);
        var head = new TextBlock { Text = "Custom colours", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        head.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        customHead.Children.Add(head);
        Children.Add(customHead);
        Children.Add(_customWrap);
        FillCustom();

        // reset / done
        var buttons = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        ResetButton = new Button { Content = "Reset", Padding = new Thickness(14, 2, 14, 2), MinWidth = 0, ToolTip = "Go back to the default colour" };
        ResetButton.Click += (_, _) => ResetRequested?.Invoke();
        DoneButton = new Button { Content = "Done", Padding = new Thickness(18, 2, 18, 2), MinWidth = 0 };
        if (Application.Current?.TryFindResource("PrimaryButton") is Style primary) DoneButton.Style = primary;
        DoneButton.Click += (_, _) => DoneRequested?.Invoke();
        DockPanel.SetDock(DoneButton, Dock.Right);
        buttons.Children.Add(DoneButton);
        buttons.Children.Add(ResetButton);
        Children.Add(buttons);

        SetColor(start, raise: false);
    }

    internal TextBox HexBox { get; }

    internal TextBox[] RgbBoxes { get; } = new TextBox[3];

    internal Button ResetButton { get; }

    internal Button DoneButton { get; }

    public event Action<Color>? ColorChanged;

    public event Action? ResetRequested;

    public event Action? DoneRequested;

    public Color Current => ColorPalette.FromHsv(_h, _s, _v);

    /// <summary>Shows the colour that the picker started from (the right half of the comparison swatch).</summary>
    public void SetOriginal(Color c)
    {
        _original = c;
        _oldSwatch.Background = ColorPalette.Brush(c);
    }

    public void SetColor(Color c, bool raise, bool fromText = false)
    {
        (double h, double s, double v) = ColorPalette.ToHsv(c);
        // Greys have no hue of their own; keep the hue the user was on so the bar does not jump to red.
        _h = s < 0.001 || v < 0.001 ? _h : h;
        _s = s;
        _v = v;
        Refresh(fromText);
        if (raise) ColorChanged?.Invoke(Current);
    }

    private void Commit()
    {
        Refresh(false);
        ColorChanged?.Invoke(Current);
    }

    private void Refresh(bool fromText)
    {
        Color c = Current;
        ((SolidColorBrush)_squareHue.Fill).Color = ColorPalette.FromHsv(_h, 1, 1);
        Canvas.SetLeft(_squareThumb, _s * SquareW - 7);
        Canvas.SetTop(_squareThumb, (1 - _v) * SquareH - 7);
        Canvas.SetLeft(_hueThumb, _h / 360.0 * SquareW - 2.5);
        _newSwatch.Background = ColorPalette.Brush(c);
        _oldSwatch.Background = ColorPalette.Brush(_original);
        if (fromText) return;
        _updating = true;
        HexBox.Text = ColorPalette.ToHex(c);
        RgbBoxes[0].Text = c.R.ToString();
        RgbBoxes[1].Text = c.G.ToString();
        RgbBoxes[2].Text = c.B.ToString();
        _updating = false;
    }

    private void FillPresets()
    {
        _presetWrap.Children.Clear();
        PaletteSet set = ColorPalette.Presets[Math.Max(0, _paletteBox.SelectedIndex)];
        foreach (string hex in set.Colors) _presetWrap.Children.Add(Chip(hex, null));
    }

    private void FillCustom()
    {
        _customWrap.Children.Clear();
        IReadOnlyList<string> saved = AppearanceService.Shared.Settings.CustomColors;
        if (saved.Count == 0)
        {
            var none = new TextBlock { Text = "Nothing saved yet. Press + Save to keep this colour.", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Width = SquareW };
            none.SetResourceReference(TextBlock.ForegroundProperty, "Subtle");
            _customWrap.Children.Add(none);
            return;
        }

        foreach (string hex in saved.ToList()) _customWrap.Children.Add(Chip(hex, () => { AppearanceService.Shared.ForgetColor(hex); FillCustom(); }));
    }

    private Border Chip(string hex, Action? remove)
    {
        Color c = ColorPalette.Parse(hex, "#808080");
        var chip = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 6, 6), Background = ColorPalette.Brush(c), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = hex + (remove is null ? "" : "  (right-click to remove)") };
        chip.SetResourceReference(Border.BorderBrushProperty, "Line");
        chip.MouseLeftButtonUp += (_, _) => SetColor(c, raise: true);
        if (remove is not null) chip.MouseRightButtonUp += (_, _) => remove();
        return chip;
    }

    private static StackPanel Caption(string text, FrameworkElement control)
    {
        var p = new StackPanel();
        var t = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        control.Margin = new Thickness(0);
        p.Children.Add(t);
        p.Children.Add(control);
        return p;
    }

    private static void Drag(Canvas surface, Action<Point> at)
    {
        surface.MouseLeftButtonDown += (_, e) => { surface.CaptureMouse(); at(e.GetPosition(surface)); e.Handled = true; };
        surface.MouseMove += (_, e) => { if (surface.IsMouseCaptured) at(e.GetPosition(surface)); };
        surface.MouseLeftButtonUp += (_, _) => surface.ReleaseMouseCapture();
    }
}

/// <summary>
/// A swatch + HEX box that opens the Drift colour picker. Typing a colour or using the picker both end up in <see cref="HexBox"/>, so code that
/// already reads or writes the box keeps working. An "automatic" field (<c>allowEmpty</c>) may be empty, shown as a striped swatch.
/// </summary>
internal sealed class ColorField : StackPanel
{
    private readonly Popup _popup;
    private ColorPickerPanel? _panel;
    private bool _syncing;

    public ColorField(string initial = "", string defaultValue = "", bool allowEmpty = false)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        DefaultValue = defaultValue;
        AllowEmpty = allowEmpty;

        Swatch = new Border { Width = 30, Height = 26, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Click to choose a colour" };
        Swatch.SetResourceReference(Border.BorderBrushProperty, "Line");
        Swatch.MouseLeftButtonUp += (_, _) => Open();
        HexBox = new TextBox { Width = 84, MaxLength = 9, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = allowEmpty ? "A colour such as #FFD166. Empty = automatic." : "A colour such as #FFD166." };
        HexBox.TextChanged += (_, _) => OnTyped();
        Children.Add(Swatch);
        Children.Add(HexBox);

        _popup = new Popup { PlacementTarget = Swatch, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade };
        Children.Add(_popup);
        HexBox.Text = initial ?? "";
        UpdateSwatch();
    }

    public TextBox HexBox { get; }

    public Border Swatch { get; }

    public string DefaultValue { get; set; }

    public bool AllowEmpty { get; }

    /// <summary>The current colour as "#RRGGBB", or "" when automatic.</summary>
    public string Value => ColorPalette.TryParse(HexBox.Text, out Color c) ? ColorPalette.ToHex(c) : "";

    /// <summary>The picker panel, built on first use (so a settings page with many fields stays light).</summary>
    internal ColorPickerPanel Panel => EnsurePanel();

    public bool IsOpen => _popup.IsOpen;

    /// <summary>Raised when a valid colour is typed or picked (or cleared on an automatic field).</summary>
    public event Action<string>? ValueChanged;

    public void SetValue(string hex) => HexBox.Text = hex ?? "";

    public void Open()
    {
        ColorPickerPanel panel = EnsurePanel();
        Color start = ColorPalette.TryParse(HexBox.Text, out Color c) ? c : ColorPalette.Parse(DefaultValue, "#6CB1FF");
        _syncing = true;
        panel.SetColor(start, raise: false);
        panel.SetOriginal(start);
        _syncing = false;
        panel.ResetButton.ToolTip = DefaultValue.Length == 0 ? "Clear the colour (automatic)" : "Go back to the default colour " + DefaultValue;
        _popup.IsOpen = true;
    }

    public void Close() => _popup.IsOpen = false;

    private ColorPickerPanel EnsurePanel()
    {
        if (_panel is not null) return _panel;
        _panel = new ColorPickerPanel(ColorPalette.Parse(HexBox.Text, DefaultValue.Length > 0 ? DefaultValue : "#6CB1FF"), ColorPalette.Parse(HexBox.Text, "#6CB1FF"));
        _panel.ColorChanged += c =>
        {
            if (_syncing) return;
            _syncing = true;
            HexBox.Text = ColorPalette.ToHex(c);
            _syncing = false;
        };
        _panel.ResetRequested += () =>
        {
            Reset();
            if (ColorPalette.TryParse(HexBox.Text, out Color c)) _panel!.SetColor(c, raise: false);
        };
        _panel.DoneRequested += Close;
        var frame = new Border { Padding = new Thickness(14), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Margin = new Thickness(10), Child = _panel, Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.5, Direction = 270 } };
        frame.SetResourceReference(Border.BackgroundProperty, "PopupBg");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        _popup.Child = frame;
        return _panel;
    }

    /// <summary>Back to the default colour (or to "automatic" when the default is empty).</summary>
    public void Reset() => HexBox.Text = DefaultValue;

    private void OnTyped()
    {
        UpdateSwatch();
        bool empty = HexBox.Text.Trim().Length == 0;
        bool ok = ColorPalette.TryParse(HexBox.Text, out Color c);
        HexBox.BorderBrush = ok || (empty && AllowEmpty) ? null : System.Windows.Media.Brushes.IndianRed;
        if (_panel is not null && ok && !_syncing)
        {
            _syncing = true;
            _panel.SetColor(c, raise: false, fromText: false);
            _syncing = false;
        }

        if (ok) ValueChanged?.Invoke(ColorPalette.ToHex(c));
        else if (empty && AllowEmpty) ValueChanged?.Invoke("");
    }

    private void UpdateSwatch()
    {
        if (ColorPalette.TryParse(HexBox.Text, out Color c))
        {
            Swatch.Background = ColorPalette.Brush(c);
            return;
        }

        // Automatic / invalid: a striped swatch.
        var stripes = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.25, 0.25), SpreadMethod = GradientSpreadMethod.Repeat };
        stripes.GradientStops.Add(new GradientStop(Color.FromRgb(0x55, 0x59, 0x66), 0));
        stripes.GradientStops.Add(new GradientStop(Color.FromRgb(0x55, 0x59, 0x66), 0.5));
        stripes.GradientStops.Add(new GradientStop(Color.FromRgb(0x2B, 0x2E, 0x39), 0.5));
        stripes.GradientStops.Add(new GradientStop(Color.FromRgb(0x2B, 0x2E, 0x39), 1));
        Swatch.Background = stripes;
    }
}
