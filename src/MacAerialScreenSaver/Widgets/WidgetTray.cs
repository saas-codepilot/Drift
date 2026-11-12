using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MacAerialScreenSaver.Widgets;

/// <summary>Pure sizing rules for the editor's preview screen.</summary>
internal static class StageFit
{
    /// <summary>The largest screen-shaped rectangle with the given aspect ratio that fits the area (with a small margin). Null when the area is too small to draw in.</summary>
    public static (double W, double H)? Compute(double areaWidth, double areaHeight, double aspect)
    {
        if (double.IsNaN(areaWidth) || double.IsNaN(areaHeight) || areaWidth < 40 || areaHeight < 40 || aspect <= 0) return null;
        double w = Math.Min(areaWidth - 4, (areaHeight - 4) * aspect);
        return (w, w / aspect);
    }

    /// <summary>True when the current size differs from the wanted size. A size that was never set (NaN) always counts as different.</summary>
    public static bool NeedsResize(double currentW, double currentH, double wantedW, double wantedH) =>
        double.IsNaN(currentW) || double.IsNaN(currentH) || Math.Abs(currentW - wantedW) > 0.5 || Math.Abs(currentH - wantedH) > 0.5;
}

/// <summary>The groups of the gallery.</summary>
internal static class WidgetCategories
{
    public const string All = "All", Favourites = "Favourites", Recent = "Recent";

    public static readonly string[] Names = { All, Favourites, Recent, "Clocks", "Weather", "Music", "Calendar", "World Clock", "System", "Lifestyle", "Sun" };

    public static string Of(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock or WidgetKind.Date => "Clocks",
        WidgetKind.Weather => "Weather",
        WidgetKind.Music => "Music",
        WidgetKind.Calendar => "Calendar",
        WidgetKind.WorldClock => "World Clock",
        WidgetKind.SystemMonitor => "System",
        WidgetKind.Sunrise => "Sun",
        _ => "Lifestyle", // countdown, quote, stopwatch, focus timer
    };
}

/// <summary>One ready-made widget the user can add: its look (clock style or layout variant), and where and how big it is by default.</summary>
internal sealed record WidgetPreset(WidgetKind Kind, ClockStyle Style, string Name, string Variant = "")
{
    /// <summary>A stable key for favourites and recent entries.</summary>
    public string Key => $"{Kind}/{Style}/{Variant}";

    public string Category => WidgetCategories.Of(Kind);

    /// <summary>The style's own name inside its widget type's popup ("Flip", "Glass tiles", "Big day").</summary>
    public string StyleName => Kind switch
    {
        WidgetKind.Clock => ClockStyles.Name(Style),
        WidgetKind.Date => Style == ClockStyle.Stacked ? "Big day" : "Standard",
        _ => WidgetVariants.For(Kind).FirstOrDefault(v => v.Id == Variant)?.Name ?? Name,
    };

    /// <summary>A short description of the style when the registry has one (the data widgets' layouts do), otherwise empty.</summary>
    public string StyleNote => Kind is WidgetKind.Clock or WidgetKind.Date
        ? ""
        : WidgetVariants.For(Kind).FirstOrDefault(v => v.Id == Variant)?.Description ?? "";

    /// <summary>A new widget with this preset's look, size and position.</summary>
    public WidgetConfig Create()
    {
        WidgetConfig w = ClockStyles.Create(Kind, Style);
        if (Variant.Length > 0) ClockStyles.ApplyVariant(w, Variant);
        if (Kind == WidgetKind.Countdown && Variant == "anniversary")
        {
            w.CountdownTitle = "Anniversary";
            w.CountdownTarget = DateTime.Today.AddYears(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }

        return w;
    }

    public RectF DefaultRect => Create().Rect;

    public string Shape => $"Default size {DefaultRect.W * 100:0}% x {DefaultRect.H * 100:0}% of the screen, {LayoutMath.AnchorName(Nearest(DefaultRect)).ToLowerInvariant()}";

    /// <summary>The preset position closest to the middle of the rectangle.</summary>
    private static WidgetAnchor Nearest(RectF r)
    {
        double cx = r.X + r.W / 2, cy = r.Y + r.H / 2;
        string v = cy < 0.34 ? "Top" : cy > 0.66 ? "Bottom" : "Center";
        string h = cx < 0.34 ? "Left" : cx > 0.66 ? "Right" : "Center";
        if (v == "Center") return h == "Center" ? WidgetAnchor.Center : WidgetAnchor.Custom;
        return Enum.Parse<WidgetAnchor>(v + (h == "Center" ? "Center" : h));
    }

    private static IEnumerable<WidgetPreset> Variants(WidgetKind kind, string baseName, Func<WidgetVariants.Variant, string>? name = null) =>
        WidgetVariants.For(kind).Select(v => new WidgetPreset(kind, ClockStyle.Minimal, name?.Invoke(v) ?? baseName + ", " + v.Name.ToLowerInvariant(), v.Id));

    /// <summary>Every widget the gallery offers: clocks, dates, then every layout variant of every data widget.</summary>
    public static IReadOnlyList<WidgetPreset> All { get; } = ClockStyles.All
        .Select(s => new WidgetPreset(WidgetKind.Clock, s, ClockStyles.Name(s) + " clock"))
        .Concat(new[]
        {
            new WidgetPreset(WidgetKind.Date, ClockStyle.Minimal, "Date"),
            new WidgetPreset(WidgetKind.Date, ClockStyle.Stacked, "Date, big day"),
        })
        .Concat(Variants(WidgetKind.Weather, "Weather"))
        .Concat(Variants(WidgetKind.Music, "Music"))
        .Concat(Variants(WidgetKind.Calendar, "Calendar"))
        .Concat(Variants(WidgetKind.WorldClock, "World clock"))
        .Concat(Variants(WidgetKind.SystemMonitor, "System monitor"))
        .Concat(Variants(WidgetKind.Sunrise, "Sunrise and sunset"))
        .Concat(Variants(WidgetKind.Countdown, "Countdown", v => v.Id == "anniversary" ? "Anniversary" : "Countdown, " + v.Name.ToLowerInvariant()))
        .Concat(Variants(WidgetKind.Quote, "Quote"))
        .Concat(Variants(WidgetKind.Stopwatch, "Stopwatch"))
        .Concat(Variants(WidgetKind.FocusTimer, "Focus timer"))
        .ToList();

    /// <summary>The presets to show for a category and a search text (matches the name and the category, ignoring case).</summary>
    public static IReadOnlyList<WidgetPreset> Filter(string category, string? search, IReadOnlyCollection<string> favourites, IReadOnlyList<string> recent)
    {
        IEnumerable<WidgetPreset> list = All;
        if (category == WidgetCategories.Favourites) list = list.Where(p => favourites.Contains(p.Key));
        else if (category == WidgetCategories.Recent) list = recent.Select(k => All.FirstOrDefault(p => p.Key == k)).Where(p => p is not null).Select(p => p!);
        else if (category != WidgetCategories.All) list = list.Where(p => p.Category == category);
        string q = (search ?? "").Trim();
        if (q.Length > 0) list = list.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
        return list.ToList();
    }
}

/// <summary>The gallery: category buttons, a search box and one card per widget type. Clicking a card opens a popup with every style of that type.</summary>
internal sealed class WidgetTray : Border
{
    private const double CardMinWidth = 210, CardHeight = 186, PreviewHeight = 88;

    public event Action<WidgetPreset, bool>? Chosen;

    /// <summary>The star on a style was clicked.</summary>
    public event Action<string>? FavouriteToggled;

    private readonly ResponsiveGrid _grid = new() { MinItemWidth = CardMinWidth, ItemHeight = CardHeight, Gap = 12 };
    private readonly WrapPanel _categoryRow = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox _search = new() { Width = 220, Margin = new Thickness(0, 0, 12, 6), ToolTip = "Search widget types and styles, for example Flip or Glass tiles" };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
    private readonly List<WidgetHost> _hosts = new();
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string _theme = "";
    private string _category = WidgetCategories.All;
    private IReadOnlyCollection<string> _favourites = Array.Empty<string>();
    private IReadOnlyList<string> _recent = Array.Empty<string>();
    private WidgetStylePicker? _picker;
    private WidgetKind? _openKind;

    /// <summary>The cards currently shown, one per widget type (used by tests and by the layout check).</summary>
    internal IReadOnlyList<UIElement> Cards => _grid.Children.Cast<UIElement>().ToList();

    /// <summary>Shows every card with the given theme (empty = the plain preset look).</summary>
    public void SetTheme(string theme)
    {
        _theme = theme ?? "";
        Fill();
    }

    /// <summary>Updates the favourites and the recently used list (keys of <see cref="WidgetPreset.Key"/>).</summary>
    public void SetLists(IReadOnlyCollection<string> favourites, IReadOnlyList<string> recent)
    {
        // Rebuilding the cards is the expensive part, so only do it when something on screen changes.
        bool favouritesChanged = !_favourites.SequenceEqual(favourites);
        bool recentChanged = !_recent.SequenceEqual(recent);
        _favourites = favourites.ToList();
        _recent = recent.ToList();
        _picker?.SetFavourites(_favourites);
        bool affectsCards = _category == WidgetCategories.Favourites ? favouritesChanged : _category == WidgetCategories.Recent && recentChanged;
        if (affectsCards && _picker is null) Fill();
    }

    private void Fill()
    {
        _grid.Children.Clear();
        _hosts.Clear();
        IReadOnlyList<WidgetTypeMatch> shown = WidgetGallery.Filter(_category, _search.Text, _favourites, _recent);
        foreach (WidgetTypeMatch match in shown) _grid.Children.Add(Card(match));
        _count.Text = shown.Count == 0
            ? (_category == WidgetCategories.Favourites ? "No favourites yet. Open a widget and click the star on a style." : _category == WidgetCategories.Recent ? "Nothing used yet." : "No widget matches.")
            : shown.Count + (shown.Count == 1 ? " widget type" : " widget types");
    }

    public WidgetTray()
    {
        _search.TextChanged += (_, _) => Fill();
        foreach (string name in WidgetCategories.Names)
        {
            var button = new RadioButton { Content = name, GroupName = "widget-category", Margin = new Thickness(0, 0, 10, 2), IsChecked = name == _category, Cursor = System.Windows.Input.Cursors.Hand };
            string captured = name;
            button.Checked += (_, _) =>
            {
                _category = captured;
                Fill();
            };
            _categoryRow.Children.Add(button);
        }

        var searchRow = new StackPanel { Orientation = Orientation.Horizontal };
        searchRow.Children.Add(new TextBlock { Text = "Search", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) });
        searchRow.Children.Add(_search);
        searchRow.Children.Add(_count);
        Fill();
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 400, Content = _grid, Padding = new Thickness(0, 0, 8, 0) };
        Child = new StackPanel { Children = { searchRow, _categoryRow, scroll } };

        // One timer for all card previews, running only while the gallery is on screen.
        _timer.Tick += (_, _) =>
        {
            if (!IsVisible) return;
            foreach (WidgetHost h in _hosts) h.TickNow();
        };
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    private void Open(WidgetTypeMatch match)
    {
        if (_picker is not null) return;
        _openKind = match.Type.Kind;
        RefreshSelection();
        var picker = new WidgetStylePicker(match.Type, match.Matches, _theme, _favourites);
        _picker = picker;
        picker.Chosen += (preset, customize) => Chosen?.Invoke(preset, customize);
        picker.FavouriteToggled += key => FavouriteToggled?.Invoke(key);
        if (Window.GetWindow(this) is { IsLoaded: true } owner) picker.Owner = owner;
        else picker.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try
        {
            picker.ShowDialog();
        }
        finally
        {
            _picker = null;
            _openKind = null;
            Fill();
        }
    }

    private void RefreshSelection()
    {
        foreach (UIElement c in _grid.Children)
        {
            if (c is Border { Tag: WidgetTypeMatch m } b) ApplyCardStyle(b, m.Type.Kind == _openKind, b.IsMouseOver || b.IsKeyboardFocused);
        }
    }

    private static void ApplyCardStyle(Border card, bool selected, bool hot)
    {
        card.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : hot ? "GlassRimHover" : "GlassRim");
        card.BorderThickness = new Thickness(selected ? 2 : 1);
        card.SetResourceReference(Border.BackgroundProperty, hot || selected ? "GlassFill" : "CardGlassFill");
        card.Effect = selected ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55, Color = Color.FromRgb(0x3F, 0x8C, 0xFF) } : null;
    }

    /// <summary>One card for one widget type. Every card has the same size and the same parts: preview, title, count, one description line.</summary>
    private UIElement Card(WidgetTypeMatch match)
    {
        WidgetTypeInfo type = match.Type;
        WidgetPreset shownPreset = match.Matches.Count > 0 ? match.Matches[0] : type.Representative;
        Border chip = PresetPreview.Chip(shownPreset, _theme, PreviewHeight, _hosts);

        var title = new TextBlock { Text = type.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var count = new TextBlock { Text = type.CountText, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        count.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        string note = match.Matches.Count > 0 && (_search.Text.Trim().Length > 0 || _category is WidgetCategories.Favourites or WidgetCategories.Recent)
            ? (_category == WidgetCategories.Favourites ? "Favourite: " : _category == WidgetCategories.Recent ? "Used: " : "Matches: ") + string.Join(", ", match.Matches.Take(3).Select(p => p.StyleName)) + (match.Matches.Count > 3 ? " +" + (match.Matches.Count - 3) : "")
            : type.Description;
        var desc = new TextBlock { Text = note, FontSize = 11, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 30, ToolTip = note };
        desc.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var text = new StackPanel { Margin = new Thickness(2, 7, 2, 0), Children = { title, count, desc } };
        var inner = new StackPanel { Margin = new Thickness(8), Children = { chip, text } };
        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Child = inner,
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = true,
            Tag = match,
            ToolTip = "Click to choose a style",
            Background = Brushes.Transparent,
        };
        System.Windows.Automation.AutomationProperties.SetName(card, type.Title + ", " + type.CountText);
        ApplyCardStyle(card, type.Kind == _openKind, false);
        card.MouseEnter += (_, _) => ApplyCardStyle(card, type.Kind == _openKind, true);
        card.MouseLeave += (_, _) => ApplyCardStyle(card, type.Kind == _openKind, card.IsKeyboardFocused);
        card.GotKeyboardFocus += (_, _) => ApplyCardStyle(card, type.Kind == _openKind, true);
        card.LostKeyboardFocus += (_, _) => ApplyCardStyle(card, type.Kind == _openKind, card.IsMouseOver);
        card.MouseLeftButtonUp += (_, _) => Open(match);
        card.KeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space)
            {
                e.Handled = true;
                Open(match);
            }
        };
        return card;
    }
}
