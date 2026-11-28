using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Drift.Appearance;

/// <summary>A small "type a name" dialog that follows the Drift theme.</summary>
internal sealed class TextPrompt : Window
{
    private readonly TextBox _box = new() { MinWidth = 280, Margin = new Thickness(0, 8, 0, 0), MaxLength = 40 };
    private readonly TextBlock _error = new() { Foreground = Brushes.IndianRed, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

    public TextPrompt(string title, string label, string initial, Func<string, string?> validate)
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
        stack.Children.Add(new TextBlock { Text = label });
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
/// The Theme &amp; Appearance page: choose Dark, Light or a custom theme, edit its colours with the Drift colour picker, see the result live on real
/// controls, and style the Favourites icon. Everything is saved to appearance.json (and the Dark/Light choice to settings.json).
/// </summary>
internal sealed class AppearanceView : UserControl
{
    private readonly AppearanceService _svc;
    private readonly ComboBox _themeBox = CreateThemeBox();

    private static ComboBox CreateThemeBox()
    {
        var box = new ComboBox { MinWidth = 220 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Theme");
        return box;
    }
    private readonly Dictionary<string, ColorField> _fields = new();
    private readonly Slider _opacity = new() { Minimum = 40, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, MinWidth = 180 };
    private readonly Slider _glow = new() { Minimum = 0, Maximum = 150, TickFrequency = 5, IsSnapToTickEnabled = true, MinWidth = 180 };
    private readonly TextBlock _opacityLabel = new(), _glowLabel = new(), _themeNote = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _colourRows = new();
    private readonly Button _newButton = new() { Content = "New theme" }, _dupButton = new() { Content = "Duplicate" }, _renameButton = new() { Content = "Rename" }, _deleteButton = new() { Content = "Delete" }, _restoreButton = new() { Content = "Restore default theme" }, _customiseButton = new() { Content = "Customise this theme" };

    private readonly WrapPanel _styleRow = new();
    private readonly List<RadioButton> _styleButtons = new();
    private readonly TextBox _customGlyph = new() { Width = 70, MaxLength = 8, HorizontalContentAlignment = HorizontalAlignment.Center, ToolTip = "Type any symbol or emoji" };
    private readonly ColorField _activeColour = new("", HeartSettings.DefaultActive);
    private readonly ColorField _inactiveColour = new("", "", allowEmpty: true);
    private readonly Slider _size = new() { Minimum = 70, Maximum = 180, TickFrequency = 5, IsSnapToTickEnabled = true, MinWidth = 180 };
    private readonly TextBlock _sizeLabel = new();
    private readonly CheckBox _glowCheck = new() { Content = "Soft glow when it is a favourite" }, _popCheck = new() { Content = "Slightly larger when it is a favourite" };
    private readonly TextBlock _heartOff = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _heartOn = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private bool _loading;

    public AppearanceView() : this(AppearanceService.Shared)
    {
    }

    public AppearanceView(AppearanceService service)
    {
        _svc = service;
        Content = Build();
        Refresh();
        Loaded += (_, _) => _svc.Changed += OnServiceChanged;
        Unloaded += (_, _) => _svc.Changed -= OnServiceChanged;
    }

    // ---- test hooks ----
    internal ComboBox ThemeBox => _themeBox;
    internal IReadOnlyDictionary<string, ColorField> Fields => _fields;
    internal Slider OpacitySlider => _opacity;
    internal Slider GlowSlider => _glow;
    internal IReadOnlyList<RadioButton> StyleButtons => _styleButtons;
    internal TextBox CustomGlyphBox => _customGlyph;
    internal ColorField ActiveColourField => _activeColour;
    internal ColorField InactiveColourField => _inactiveColour;
    internal Slider SizeSlider => _size;
    internal Button NewButton => _newButton;
    internal Button DuplicateButton => _dupButton;
    internal Button DeleteButton => _deleteButton;
    internal Button RestoreButton => _restoreButton;
    internal Button CustomiseButton => _customiseButton;
    internal CheckBox GlowCheck => _glowCheck;
    internal TextBlock HeartPreviewOn => _heartOn;
    internal TextBlock HeartPreviewOff => _heartOff;
    internal Panel ColourRows => _colourRows;

    private const string DarkItem = "Dark", LightItem = "Light";

    private UIElement Build()
    {
        var page = new StackPanel { Margin = new Thickness(4, 6, 14, 30), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };

        // ---------- theme ----------
        var theme = Card("Theme", "Choose how Drift looks everywhere: the gallery, settings, widgets and dialogs.");
        var pick = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        _themeBox.SelectionChanged += OnThemePicked;
        pick.Children.Add(_themeBox);
        Gap(pick, _newButton);
        Gap(pick, _dupButton);
        Gap(pick, _renameButton);
        Gap(pick, _deleteButton);
        Gap(pick, _restoreButton);
        theme.Children.Add(pick);
        _themeNote.Margin = new Thickness(0, 10, 0, 0);
        _themeNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        theme.Children.Add(_themeNote);
        _newButton.ToolTip = "Make a new custom theme from the look you have now";
        _dupButton.ToolTip = "Copy the selected custom theme";
        _renameButton.ToolTip = "Rename the selected custom theme";
        _deleteButton.ToolTip = "Delete the selected custom theme (the app goes back to Dark)";
        _restoreButton.ToolTip = "Switch back to the default Dark theme. Your custom themes are kept.";
        _newButton.Click += (_, _) => NewTheme();
        _dupButton.Click += (_, _) => DuplicateTheme();
        _renameButton.Click += (_, _) => RenameTheme();
        _deleteButton.Click += (_, _) => DeleteTheme();
        _restoreButton.Click += (_, _) => { _svc.RestoreDefault(); Refresh(); };
        page.Children.Add(theme.Parent as UIElement ?? theme);

        // ---------- colours + live preview, side by side when there is room ----------
        var cols = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });

        var colours = Card("Colours", "Click a swatch to open the picker, or type a HEX colour. Changes apply to the whole app at once.");
        _colourRows.Margin = new Thickness(0, 12, 0, 0);
        AddColourRow("Accent", "Accent", "Buttons, links and highlights.", t => t.Accent, (t, v) => t.Accent = v);
        AddColourRow("Background", "Background", "The window behind everything.", t => t.Background, (t, v) => t.Background = v);
        AddColourRow("Surface", "Surface", "Panels, cards and dialogs.", t => t.Surface, (t, v) => t.Surface = v);
        AddColourRow("Text", "Text", "Main text and icons.", t => t.Text, (t, v) => t.Text = v);
        AddColourRow("Border", "Border", "Outlines and dividers.", t => t.Border, (t, v) => t.Border = v);
        AddColourRow("Highlight", "Highlight", "Selected items and the active tab.", t => t.Highlight, (t, v) => t.Highlight = v);
        colours.Children.Add(_colourRows);

        var sliders = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        sliders.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        sliders.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sliders.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sliders.RowDefinitions.Add(new RowDefinition());
        sliders.RowDefinitions.Add(new RowDefinition());
        SliderRow(sliders, 0, "Panel transparency", _opacity, _opacityLabel, "How see-through panels are. 100% is solid.");
        SliderRow(sliders, 1, "Background glow", _glow, _glowLabel, "The soft coloured light behind the window.");
        _opacity.ValueChanged += (_, _) => { _opacityLabel.Text = _opacity.Value.ToString("0") + "%"; Edit(t => t.SurfaceOpacity = _opacity.Value / 100); };
        _glow.ValueChanged += (_, _) => { _glowLabel.Text = _glow.Value.ToString("0") + "%"; Edit(t => t.GlowStrength = _glow.Value / 100); };
        colours.Children.Add(sliders);

        _customiseButton.Margin = new Thickness(0, 14, 0, 0);
        _customiseButton.HorizontalAlignment = HorizontalAlignment.Left;
        _customiseButton.Click += (_, _) => { _svc.CreateTheme("My " + (ThemeManager.Current == ThemeManager.Light ? "light" : "dark") + " theme"); Refresh(); };
        colours.Children.Add(_customiseButton);
        Grid.SetColumn(colours.Parent as UIElement ?? colours, 0);
        cols.Children.Add(colours.Parent as UIElement ?? colours);

        UIElement preview = BuildPreview();
        Grid.SetColumn(preview, 2);
        cols.Children.Add(preview);
        page.Children.Add(cols);

        // ---------- favourites icon ----------
        page.Children.Add(BuildHeart());

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = page };
    }

    private UIElement BuildPreview()
    {
        StackPanel p = Card("Live preview", "Real Drift controls, using the colours above.");
        p.Margin = new Thickness(0);
        var sample = new Border { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(16), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) };
        sample.SetResourceReference(Border.BackgroundProperty, "Panel");
        sample.SetResourceReference(Border.BorderBrushProperty, "Line");
        var inner = new StackPanel();
        var title = new TextBlock { Text = "Cinematic Worlds", FontSize = 17, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var sub = new TextBlock { Text = "Muted text sits quietly under the title.", Margin = new Thickness(0, 3, 0, 0) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        var primary = new Button { Content = "Primary", Margin = new Thickness(0, 0, 8, 8) };
        if (Application.Current?.TryFindResource("PrimaryButton") is Style ps) primary.Style = ps;
        buttons.Children.Add(primary);
        buttons.Children.Add(new Button { Content = "Button", Margin = new Thickness(0, 0, 8, 8) });
        var disabled = new Button { Content = "Disabled", IsEnabled = false, Margin = new Thickness(0, 0, 8, 8) };
        buttons.Children.Add(disabled);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        row.Children.Add(new CheckBox { Content = "A checkbox", IsChecked = true, Margin = new Thickness(0, 0, 16, 0) });
        row.Children.Add(new RadioButton { Content = "A radio", IsChecked = true });
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = 60, Margin = new Thickness(0, 10, 0, 0) };
        var box = new TextBox { Text = "A text box", Margin = new Thickness(0, 10, 0, 0) };
        var combo = new ComboBox { Margin = new Thickness(0, 10, 0, 0) };
        combo.Items.Add("A drop-down");
        // Samples that show how the theme looks; named so a screen reader says what they are.
        System.Windows.Automation.AutomationProperties.SetName(slider, "Sample slider");
        System.Windows.Automation.AutomationProperties.SetName(box, "Sample text box");
        System.Windows.Automation.AutomationProperties.SetName(combo, "Sample drop-down");
        combo.SelectedIndex = 0;
        inner.Children.Add(title);
        inner.Children.Add(sub);
        inner.Children.Add(buttons);
        inner.Children.Add(row);
        inner.Children.Add(slider);
        inner.Children.Add(box);
        inner.Children.Add(combo);
        sample.Child = inner;
        p.Children.Add(sample);
        return p.Parent as UIElement ?? p;
    }

    private UIElement BuildHeart()
    {
        StackPanel p = Card("Favourites icon", "How the heart looks on the Dynamic Island. Saving, removing and downloading favourites work exactly as before.");
        var grid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        var left = new StackPanel();
        left.Children.Add(Muted("Style"));
        foreach (HeartStyle st in HeartIcon.Styles) _styleRow.Children.Add(StyleButton(st.Key, st.Name, st.Filled));
        _styleRow.Children.Add(StyleButton(HeartIcon.CustomKey, "Your own", "✨"));
        left.Children.Add(_styleRow);

        var custom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        custom.Children.Add(new TextBlock { Text = "Your own symbol or emoji", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        custom.Children.Add(_customGlyph);
        left.Children.Add(custom);
        _customGlyph.TextChanged += (_, _) =>
        {
            if (_loading) return;
            string g = HeartIcon.CleanGlyph(_customGlyph.Text);
            EditHeart(h =>
            {
                h.CustomGlyph = g;
                if (g.Length > 0) h.Style = HeartIcon.CustomKey;
                else if (h.Style == HeartIcon.CustomKey) h.Style = "heart";
            });
            if (g.Length > 0) SyncStyleButtons();
        };

        left.Children.Add(FieldRow("Colour when it is a favourite", _activeColour));
        left.Children.Add(FieldRow("Colour when it is not", _inactiveColour));
        _inactiveColour.HexBox.ToolTip = "Empty = follow the Island's own text colour";
        _activeColour.HexBox.TextChanged += (_, _) => { if (!_loading && ColorPalette.TryParse(_activeColour.HexBox.Text, out Color c)) EditHeart(h => h.ActiveColor = ColorPalette.ToHex(c)); };
        _inactiveColour.HexBox.TextChanged += (_, _) =>
        {
            if (_loading) return;
            if (_inactiveColour.HexBox.Text.Trim().Length == 0) EditHeart(h => h.InactiveColor = "");
            else if (ColorPalette.TryParse(_inactiveColour.HexBox.Text, out Color c)) EditHeart(h => h.InactiveColor = ColorPalette.ToHex(c));
        };

        var sz = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        sz.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        sz.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sz.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sz.RowDefinitions.Add(new RowDefinition());
        SliderRow(sz, 0, "Icon size", _size, _sizeLabel, "Makes the button larger too, so it is never cut off.");
        _size.ValueChanged += (_, _) => { _sizeLabel.Text = _size.Value.ToString("0") + "%"; EditHeart(h => h.Size = _size.Value / 100); };
        left.Children.Add(sz);

        _glowCheck.Margin = new Thickness(0, 10, 0, 0);
        _popCheck.Margin = new Thickness(0, 6, 0, 0);
        _glowCheck.Click += (_, _) => EditHeart(h => h.Glow = _glowCheck.IsChecked == true);
        _popCheck.Click += (_, _) => EditHeart(h => h.Pop = _popCheck.IsChecked == true);
        left.Children.Add(_glowCheck);
        left.Children.Add(_popCheck);

        var reset = new Button { Content = "Reset icon to default", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        reset.Click += (_, _) =>
        {
            HeartSettings d = new();
            EditHeart(h => { h.Style = d.Style; h.CustomGlyph = ""; h.ActiveColor = d.ActiveColor; h.InactiveColor = ""; h.Size = d.Size; h.Glow = d.Glow; h.Pop = d.Pop; });
            Refresh();
        };
        left.Children.Add(reset);
        grid.Children.Add(left);

        // live preview: two island-like chips
        var preview = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        preview.Children.Add(Muted("Preview"));
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        chips.Children.Add(Chip(_heartOff, "Not a favourite"));
        chips.Children.Add(Chip(_heartOn, "Favourite"));
        preview.Children.Add(chips);
        Grid.SetColumn(preview, 2);
        grid.Children.Add(preview);
        p.Children.Add(grid);
        var host = p.Parent as UIElement ?? p;
        ((FrameworkElement)host).Margin = new Thickness(0, 16, 0, 0);
        return host;
    }

    private static UIElement Chip(TextBlock icon, string caption)
    {
        var chip = new Border { Width = 110, Margin = new Thickness(0, 0, 12, 0), Padding = new Thickness(0, 12, 0, 10), CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0D)), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x30)) };
        var s = new StackPanel();
        icon.MinHeight = 44;
        s.Children.Add(icon);
        s.Children.Add(new TextBlock { Text = caption, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xBA, 0xC4)) });
        chip.Child = s;
        return chip;
    }

    private RadioButton StyleButton(string key, string name, string glyph)
    {
        var rb = new RadioButton { GroupName = "HeartStyle", Tag = key, Margin = new Thickness(0, 6, 8, 0), ToolTip = name };
        if (Application.Current?.TryFindResource("ChipRadio") is Style chip) rb.Style = chip;
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI Emoji"), FontSize = 17, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        rb.Content = content;
        rb.Checked += (_, _) =>
        {
            if (_loading) return;
            string k = key;
            if (k == HeartIcon.CustomKey && _svc.Heart.CustomGlyph.Length == 0)
            {
                // Nothing typed yet: a sparkle, so choosing "Your own" shows something straight away.
                _svc.Heart.CustomGlyph = "✨";
                _loading = true;
                _customGlyph.Text = "✨";
                _loading = false;
            }

            EditHeart(h => h.Style = k);
        };
        _styleButtons.Add(rb);
        return rb;
    }

    // ---- editing ----

    private void Edit(Action<ThemeColors> change)
    {
        if (_loading || _svc.Active is not { } t) return;
        change(t.Colors);
        t.Colors.Normalize();
        _svc.ColorsEdited();
    }

    private void EditHeart(Action<HeartSettings> change)
    {
        if (_loading) return;
        change(_svc.Heart);
        _svc.Heart.Normalize();
        _svc.HeartEdited();
        ShowHeartPreview();
    }

    private void AddColourRow(string key, string label, string hint, Func<ThemeColors, string> get, Action<ThemeColors, string> set)
    {
        string def = get(ThemeColors.DarkDefault());
        var field = new ColorField("", def);
        field.HexBox.TextChanged += (_, _) =>
        {
            if (_loading || !ColorPalette.TryParse(field.HexBox.Text, out Color c)) return;
            Edit(t => set(t, ColorPalette.ToHex(c)));
        };
        _fields[key] = field;
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var l = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold };
        l.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        name.Children.Add(l);
        name.ToolTip = hint;
        Grid.SetColumn(field, 1);
        row.Children.Add(name);
        row.Children.Add(field);
        _colourRows.Children.Add(row);
    }

    // ---- theme actions ----

    private void OnThemePicked(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _themeBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (tag == DarkItem) _svc.UseBuiltIn(ThemeManager.Dark);
        else if (tag == LightItem) _svc.UseBuiltIn(ThemeManager.Light);
        else _svc.UseCustom(tag);
        Refresh();
    }

    internal CustomTheme NewTheme(string? name = null)
    {
        CustomTheme? created = null;
        if (name is null)
        {
            var prompt = new TextPrompt("New theme", "Theme name", "My theme", n => ValidateName(n, null)) { Owner = Window.GetWindow(this) };
            if (prompt.ShowDialog() != true) return null!;
            name = prompt.Value;
        }

        created = _svc.CreateTheme(name);
        Refresh();
        return created;
    }

    internal void DuplicateTheme()
    {
        if (_svc.Active is { } t) _svc.Duplicate(t.Id);
        Refresh();
    }

    internal string? RenameTheme(string? name = null)
    {
        if (_svc.Active is not { } t) return "Select a custom theme first.";
        if (name is null)
        {
            var prompt = new TextPrompt("Rename theme", "Theme name", t.Name, n => ValidateName(n, t.Id)) { Owner = Window.GetWindow(this) };
            if (prompt.ShowDialog() != true) return null;
            name = prompt.Value;
        }

        string? problem = _svc.Rename(t.Id, name);
        Refresh();
        return problem;
    }

    internal void DeleteTheme(bool confirm = true)
    {
        if (_svc.Active is not { } t) return;
        if (confirm && MessageBox.Show(Window.GetWindow(this), $"Delete the theme \"{t.Name}\"? Drift goes back to the Dark theme.", "Delete theme", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _svc.Delete(t.Id);
        Refresh();
    }

    private string? ValidateName(string name, string? exceptId)
    {
        string n = name.Trim();
        if (n.Length == 0) return "Give the theme a name.";
        if (n.Length > 40) return "Keep the name under 40 characters.";
        if (string.Equals(n, DarkItem, StringComparison.OrdinalIgnoreCase) || string.Equals(n, LightItem, StringComparison.OrdinalIgnoreCase)) return "That name is used by a built-in theme.";
        return _svc.Settings.Themes.Any(x => x.Id != exceptId && string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase)) ? "A theme with that name already exists." : null;
    }

    // ---- showing the current state ----

    private void OnServiceChanged() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (!IsLoaded) return;
        // Another window (the header's Dark/Light switch) may have changed the theme.
        SyncThemeBox();
    }));

    internal void Refresh()
    {
        _loading = true;
        try
        {
            RebuildThemeBox();
            CustomTheme? t = _svc.Active;
            bool custom = t is not null;
            ThemeColors c = t?.Colors ?? (ThemeManager.Current == ThemeManager.Light ? ThemeColors.LightDefault() : ThemeColors.DarkDefault());
            _fields["Accent"].SetValue(c.Accent);
            _fields["Background"].SetValue(c.Background);
            _fields["Surface"].SetValue(c.Surface);
            _fields["Text"].SetValue(c.Text);
            _fields["Border"].SetValue(c.Border);
            _fields["Highlight"].SetValue(c.Highlight);
            _opacity.Value = Math.Round(c.SurfaceOpacity * 100);
            _glow.Value = Math.Round(c.GlowStrength * 100);
            _opacityLabel.Text = _opacity.Value.ToString("0") + "%";
            _glowLabel.Text = _glow.Value.ToString("0") + "%";
            _colourRows.IsEnabled = custom;
            _opacity.IsEnabled = _glow.IsEnabled = custom;
            _colourRows.Opacity = custom ? 1 : 0.55;
            _customiseButton.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
            _dupButton.IsEnabled = _renameButton.IsEnabled = _deleteButton.IsEnabled = custom;
            _restoreButton.IsEnabled = custom || ThemeManager.Current != ThemeManager.Dark;
            _themeNote.Text = custom
                ? $"Editing \"{t!.Name}\". Your changes are saved automatically."
                : $"{ThemeManager.Current} is a built-in theme. Press \"Customise this theme\" or \"New theme\" to make your own colours; the built-in themes are never changed.";

            HeartSettings h = _svc.Heart;
            _customGlyph.Text = h.CustomGlyph;
            _activeColour.SetValue(h.ActiveColor);
            _inactiveColour.SetValue(h.InactiveColor);
            _size.Value = Math.Round(h.Size * 100);
            _sizeLabel.Text = _size.Value.ToString("0") + "%";
            _glowCheck.IsChecked = h.Glow;
            _popCheck.IsChecked = h.Pop;
            SyncStyleButtons();
            ShowHeartPreview();
        }
        finally
        {
            _loading = false;
        }
    }

    private void SyncStyleButtons()
    {
        bool was = _loading;
        _loading = true;
        foreach (RadioButton rb in _styleButtons) rb.IsChecked = (string?)rb.Tag == _svc.Heart.Style;
        _loading = was;
    }

    private void RebuildThemeBox()
    {
        _themeBox.Items.Clear();
        _themeBox.Items.Add(new ComboBoxItem { Content = "Dark (built-in)", Tag = DarkItem });
        _themeBox.Items.Add(new ComboBoxItem { Content = "Light (built-in)", Tag = LightItem });
        foreach (CustomTheme t in _svc.Settings.Themes) _themeBox.Items.Add(new ComboBoxItem { Content = t.Name + " (custom)", Tag = t.Id });
        SyncThemeBox();
    }

    private void SyncThemeBox()
    {
        bool was = _loading;
        _loading = true;
        string want = _svc.Active?.Id ?? (ThemeManager.Current == ThemeManager.Light ? LightItem : DarkItem);
        foreach (ComboBoxItem item in _themeBox.Items.OfType<ComboBoxItem>().Where(i => (string?)i.Tag == want)) _themeBox.SelectedItem = item;
        _loading = was;
    }

    private void ShowHeartPreview()
    {
        HeartSettings h = _svc.Heart;
        Brush off = new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF7));
        HeartIcon.Apply(_heartOff, h, false, off, 30);
        HeartIcon.Apply(_heartOn, h, true, off, 30);
    }

    // ---- small layout helpers ----

    private static StackPanel Card(string title, string subtitle)
    {
        var card = new ContentControl { Padding = new Thickness(22, 18, 22, 20), Margin = new Thickness(0) };
        if (Application.Current?.TryFindResource("GlassPanel") is Style gp) card.Style = gp;
        var body = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var bar = new Border { Width = 4, Height = 18, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 10, 0) };
        bar.SetResourceReference(Border.BackgroundProperty, "Accent");
        head.Children.Add(bar);
        var t = new TextBlock { Text = title };
        if (Application.Current?.TryFindResource("CardTitle") is Style ct) t.Style = ct;
        head.Children.Add(t);
        body.Children.Add(head);
        var sub = new TextBlock { Text = subtitle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 4, 0, 0) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        body.Children.Add(sub);
        card.Content = body;
        // The card is reachable as body.Parent (the ContentControl).
        return body;
    }

    private static void Gap(Panel panel, FrameworkElement e)
    {
        e.Margin = new Thickness(8, 0, 0, 0);
        panel.Children.Add(e);
    }

    private static TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private static UIElement FieldRow(string label, UIElement field)
    {
        var row = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Grid.SetColumn(field, 1);
        row.Children.Add(t);
        row.Children.Add(field);
        return row;
    }

    private static void SliderRow(Grid grid, int row, string label, Slider slider, TextBlock value, string tip)
    {
        var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        slider.VerticalAlignment = VerticalAlignment.Center;
        slider.ToolTip = tip;
        var pill = new Border { Margin = new Thickness(12, 0, 0, 0), MinWidth = 52, Child = value };
        if (Application.Current?.TryFindResource("ValuePill") is Style vp) pill.Style = vp;
        value.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetRow(t, row);
        Grid.SetRow(slider, row);
        Grid.SetColumn(slider, 1);
        Grid.SetRow(pill, row);
        Grid.SetColumn(pill, 2);
        t.Margin = new Thickness(0, 5, 0, 5);
        slider.Margin = new Thickness(0, 5, 0, 5);
        pill.Margin = new Thickness(12, 5, 0, 5);
        grid.Children.Add(t);
        grid.Children.Add(slider);
        grid.Children.Add(pill);
    }
}
