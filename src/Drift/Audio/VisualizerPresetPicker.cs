using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Drift.Audio;

/// <summary>
/// The preset gallery: every built-in and custom preset as a small card with a colour swatch and its name, grouped by category and filterable by the surface
/// it suits. Choosing a card applies the preset to the one shared look (so the edge visualizer, the floating window and the Island strip all change), exactly
/// like the Presets list in Audio Studio does. The cards wrap, so nothing overlaps at any width.
/// </summary>
internal sealed class VisualizerPresetPicker : Border
{
    private const string FlatTemplate =
        "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"Button\">" +
        "<Border Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\" CornerRadius=\"8\" Padding=\"{TemplateBinding Padding}\"><ContentPresenter/></Border></ControlTemplate>";

    private static ControlTemplate? s_template;
    private readonly AudioStudio _studio;
    private readonly Brush? _fg, _fgDim;
    private readonly bool _compact;
    private readonly WrapPanel _chips = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly WrapPanel _cards = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _empty = new() { Text = "No preset in this group suits that surface.", FontSize = 11.5, Visibility = Visibility.Collapsed, Margin = new Thickness(2, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private string _category = "";
    private VisualizerSurface? _surface;
    private bool _attached;

    public VisualizerPresetPicker(AudioStudio studio, Brush? fg = null, Brush? fgDim = null, bool compact = false)
    {
        _studio = studio;
        _fg = fg;
        _fgDim = fgDim;
        _compact = compact;
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, MaxHeight = compact ? 150 : 280, Content = _cards,
        };
        var root = new StackPanel();
        root.Children.Add(_chips);
        root.Children.Add(_scroll);
        root.Children.Add(_empty);
        Child = root;
        if (_fgDim is not null) _empty.Foreground = _fgDim; else _empty.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        Rebuild();
    }

    /// <summary>The group shown ("" for all of them).</summary>
    public string Category
    {
        get => _category;
        set
        {
            _category = value ?? "";
            Rebuild();
        }
    }

    /// <summary>Only presets whose shape suits this surface (null shows all).</summary>
    public VisualizerSurface? Surface
    {
        get => _surface;
        set
        {
            _surface = value;
            Rebuild();
        }
    }

    /// <summary>The cards that are shown, in order; each button's Tag is the preset's name.</summary>
    public IReadOnlyList<Button> Cards => _cards.Children.OfType<Button>().ToList();

    /// <summary>The category buttons; each button's Tag is the category ("" for All).</summary>
    public IReadOnlyList<Button> Chips => _chips.Children.OfType<Button>().ToList();

    public string SelectedName => _studio.Settings.Visualizer.Preset;

    /// <summary>Subscribes to preset changes made elsewhere (Audio Studio, the Island, the floating window's menu). Called when the picker is shown.</summary>
    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _studio.VisualizerChanged += OnChanged;
        Rebuild();
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _studio.VisualizerChanged -= OnChanged;
    }

    private void OnChanged() => Dispatcher.BeginInvoke(new Action(Rebuild));

    /// <summary>Applies a preset exactly as choosing it in the Presets list does. Returns false for an unknown name.</summary>
    public bool Choose(string name)
    {
        bool ok = _studio.ApplyVisualizerPreset(name);
        Rebuild();
        return ok;
    }

    public void Rebuild()
    {
        VisualizerSettings v = _studio.Settings.Visualizer;
        _chips.Children.Clear();
        AddChip("", "All");
        foreach (string c in PresetCategories.All)
            if (c != PresetCategories.Mine || v.Custom.Count > 0) AddChip(c, c);

        _cards.Children.Clear();
        IEnumerable<string> categories = _category.Length > 0 ? new[] { _category } : PresetCategories.All;
        foreach (string category in categories)
        {
            foreach (VisualizerPreset p in VisualizerPresetCatalog.InCategory(v, category))
            {
                if (_surface is { } s && !VisualizerPresetCatalog.Suits(p, s)) continue;
                _cards.Children.Add(Card(v, p));
            }
        }

        _empty.Visibility = _cards.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// A category label. In the Island it uses the Island's own colours; in Audio Studio it follows the app theme (fixed white text was invisible on the
    /// Light theme's pale background).
    /// </summary>
    private TextBlock ChipLabel(string label, bool on)
    {
        var text = new TextBlock { Text = label, FontSize = 11, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal };
        Brush? island = on ? _fg : _fgDim;
        if (island is not null) text.Foreground = island;
        else text.SetResourceReference(TextBlock.ForegroundProperty, on ? "Text" : "Muted");
        return text;
    }

    private void AddChip(string key, string label)
    {
        bool on = _category == key;
        var b = new Button
        {
            Content = ChipLabel(label, on),
            Template = Template(), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 4, 4), Cursor = System.Windows.Input.Cursors.Hand, Focusable = !_compact, Tag = key, // reachable with Tab in Audio Studio; the Island never takes the keyboard
            Background = on ? new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)) : Brushes.Transparent, BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80)),
        };
        System.Windows.Automation.AutomationProperties.SetName(b, label + " presets");
        b.Click += (_, _) => Category = key;
        _chips.Children.Add(b);
    }

    private Button Card(VisualizerSettings v, VisualizerPreset p)
    {
        bool selected = string.Equals(p.Name, v.Preset, StringComparison.OrdinalIgnoreCase);
        string[] sw = VisualizerPresetCatalog.Swatch(p);
        var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i < sw.Length; i++) gradient.GradientStops.Add(new GradientStop(Parse(sw[i]), sw.Length == 1 ? 0 : i / (double)(sw.Length - 1)));
        gradient.Freeze();
        var name = new TextBlock { Text = p.Name, FontSize = _compact ? 11 : 12, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) };
        if (_fg is not null) name.Foreground = _fg;
        var style = new TextBlock { Text = VisualizerSettings.Styles.FirstOrDefault(x => x.Key == p.Style).Label ?? p.Style, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis };
        if (_fgDim is not null) style.Foreground = _fgDim; else style.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var stack = new StackPanel();
        stack.Children.Add(new Border { Height = _compact ? 14 : 20, CornerRadius = new CornerRadius(5), Background = gradient });
        stack.Children.Add(name);
        stack.Children.Add(style);
        var b = new Button
        {
            Content = stack, Template = Template(), Tag = p.Name, Width = _compact ? 100 : 124, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(7, 7, 7, 6), Focusable = true,
            Cursor = System.Windows.Input.Cursors.Hand, BorderThickness = new Thickness(selected ? 2 : 1),
            BorderBrush = selected ? _fg ?? new SolidColorBrush(Color.FromRgb(0x4F, 0x7C, 0xFF)) : new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80)),
            Background = selected ? new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80)) : Brushes.Transparent,
            ToolTip = p.Name + " - " + VisualizerPresetCatalog.BlurbOf(v, p.Name) + "\n" + SuitsText(p),
        };
        System.Windows.Automation.AutomationProperties.SetName(b, selected ? p.Name + ", selected" : p.Name);
        string chosen = p.Name;
        b.Click += (_, _) => Choose(chosen);
        return b;
    }

    private static string SuitsText(VisualizerPreset p)
    {
        var fits = Enum.GetValues<VisualizerSurface>().Where(s => VisualizerPresetCatalog.Suits(p, s)).Select(s => s.ToString());
        return "Suits: " + string.Join(", ", fits);
    }

    private static Color Parse(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { return Colors.Gray; }
    }

    private static ControlTemplate Template() => s_template ??= (ControlTemplate)XamlReader.Parse(FlatTemplate);
}
