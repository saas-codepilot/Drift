using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Drift.Widgets;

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

/// <summary>How the Widget Studio shares its width between the gallery (left), the preview (centre) and the inspector (right).</summary>
internal static class StudioLayout
{
    public const double LeftDefault = 300, RightDefault = 330, LeftMin = 220, RightMin = 260, CenterMin = 340, SplitterWidth = 6;

    /// <summary>
    /// The widths the two side panels get for a total width. A hidden panel gets 0. When there is not enough room the panels shrink
    /// together (never below their minimum) so the preview keeps its minimum width; wide windows give the preview everything that is left.
    /// </summary>
    public static (double Left, double Right) Fit(double total, double left, double right, bool leftShown = true, bool rightShown = true)
    {
        double l = leftShown ? Math.Max(LeftMin, double.IsNaN(left) ? LeftDefault : left) : 0;
        double r = rightShown ? Math.Max(RightMin, double.IsNaN(right) ? RightDefault : right) : 0;
        if (double.IsNaN(total) || total <= 0) return (l, r);
        double splitters = (leftShown ? SplitterWidth : 0) + (rightShown ? SplitterWidth : 0);
        double over = l + r + splitters + CenterMin - total;
        if (over <= 0) return (l, r);
        double slackL = l - (leftShown ? LeftMin : 0), slackR = r - (rightShown ? RightMin : 0);
        double slack = slackL + slackR;
        if (slack <= 0) return (l, r);
        double take = Math.Min(over, slack);
        return (l - take * slackL / slack, r - take * slackR / slack);
    }

    /// <summary>The width left for the preview.</summary>
    public static double Center(double total, double left, double right, bool leftShown = true, bool rightShown = true) =>
        total - left - right - (leftShown ? SplitterWidth : 0) - (rightShown ? SplitterWidth : 0);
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
    private const double CardMinWidth = 150, CardHeight = 208, PreviewHeight = 98;

    public event Action<WidgetPreset, bool>? Chosen;

    /// <summary>The star on a style was clicked.</summary>
    public event Action<string>? FavouriteToggled;

    private readonly ResponsiveGrid _grid = new() { MinItemWidth = CardMinWidth, ItemHeight = CardHeight, Gap = 12 };
    private readonly WrapPanel _categoryRow = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox _search = new() { Margin = new Thickness(0, 0, 0, 10), Tag = "Search widgets and styles", ToolTip = "Search widget types and styles, for example Flip or Glass tiles" };
    private readonly TextBlock _count = new() { Opacity = 0.7, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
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
            var button = new RadioButton { Content = name, GroupName = "widget-category", IsChecked = name == _category, Cursor = System.Windows.Input.Cursors.Hand };
            if (TryFindResource("ChipRadio") is Style chip) button.Style = chip;
            string captured = name;
            button.Checked += (_, _) =>
            {
                _category = captured;
                Fill();
            };
            _categoryRow.Children.Add(button);
        }

        Fill();
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _grid, Padding = new Thickness(0, 0, 8, 0) };
        // The gallery fills the height it is given: search, categories and the count stay put and only the cards scroll.
        var root = new Grid();
        for (int i = 0; i < 3; i++) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_search, 0);
        Grid.SetRow(_categoryRow, 1);
        Grid.SetRow(_count, 2);
        Grid.SetRow(scroll, 3);
        root.Children.Add(_search);
        root.Children.Add(_categoryRow);
        root.Children.Add(_count);
        root.Children.Add(scroll);
        Child = root;

        // One timer for all card previews, running only while the gallery is on screen.
        _timer.Tick += (_, _) =>
        {
            if (!IsVisible) return;
            foreach (WidgetHost h in _hosts) h.TickNow();
        };
        VisibleTimer.Bind(this, _timer); // only while the gallery is on screen (also not while the settings window is hidden)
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
        card.Effect = selected
            ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 0, Opacity = 0.6, Color = Color.FromRgb(0x3F, 0x8C, 0xFF) }
            : hot ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.35, Color = Colors.Black } : null;
        Lift(card, hot && !selected);
    }

    /// <summary>A small, quick scale-up while the pointer is over a card.</summary>
    private static void Lift(Border card, bool lifted)
    {
        if (card.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(1, 1);
            card.RenderTransformOrigin = new Point(0.5, 0.5);
            card.RenderTransform = scale;
        }

        var animation = new System.Windows.Media.Animation.DoubleAnimation(lifted ? 1.025 : 1.0, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    /// <summary>One card for one widget type. Every card has the same size and the same parts: preview, title, count, one description line.</summary>
    private UIElement Card(WidgetTypeMatch match)
    {
        WidgetTypeInfo type = match.Type;
        WidgetPreset shownPreset = match.Matches.Count > 0 ? match.Matches[0] : type.Representative;
        Border chip = PresetPreview.Chip(shownPreset, _theme, PreviewHeight, _hosts);

        var title = new TextBlock { Text = type.Title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var countText = new TextBlock { Text = type.CountText, FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        countText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var count = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left, Child = countText };
        count.SetResourceReference(Border.BackgroundProperty, "InputBg");
        string note = match.Matches.Count > 0 && (_search.Text.Trim().Length > 0 || _category is WidgetCategories.Favourites or WidgetCategories.Recent)
            ? (_category == WidgetCategories.Favourites ? "Favourite: " : _category == WidgetCategories.Recent ? "Used: " : "Matches: ") + string.Join(", ", match.Matches.Take(3).Select(p => p.StyleName)) + (match.Matches.Count > 3 ? " +" + (match.Matches.Count - 3) : "")
            : type.Description;
        var desc = new TextBlock { Text = note, FontSize = 11, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 30, ToolTip = note };
        desc.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var text = new StackPanel { Margin = new Thickness(2, 9, 2, 0), Children = { title, count, desc } };
        var inner = new StackPanel { Margin = new Thickness(10), Children = { chip, text } };
        var card = new Border
        {
            CornerRadius = new CornerRadius(16),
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
