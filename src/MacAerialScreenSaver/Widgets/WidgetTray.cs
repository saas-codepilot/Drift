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

    public static readonly string[] Names = { All, Favourites, Recent, "Clocks", "Weather", "Music", "Calendar", "World", "System", "Lifestyle", "Sun" };

    public static string Of(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock or WidgetKind.Date => "Clocks",
        WidgetKind.Weather => "Weather",
        WidgetKind.Music => "Music",
        WidgetKind.Calendar => "Calendar",
        WidgetKind.WorldClock => "World",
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

/// <summary>A gallery of cards with category buttons and a search box. Each card draws only the widget itself, at its default look, on a small sample chip.</summary>
internal sealed class WidgetTray : Border
{
    private const double CardW = 200;

    public event Action<WidgetPreset, bool>? Chosen;

    /// <summary>The star on a card was clicked.</summary>
    public event Action<string>? FavouriteToggled;

    private readonly WrapPanel _strip = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel _categoryRow = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox _search = new() { Width = 200, Margin = new Thickness(0, 0, 12, 6), ToolTip = "Search by name or category" };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
    private readonly List<WidgetHost> _hosts = new();
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string _theme = "";
    private string _category = WidgetCategories.All;
    private IReadOnlyCollection<string> _favourites = Array.Empty<string>();
    private IReadOnlyList<string> _recent = Array.Empty<string>();
    private readonly Dictionary<string, RadioButton> _categoryButtons = new();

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
        if (favouritesChanged || (recentChanged && _category == WidgetCategories.Recent)) Fill();
    }

    private void Fill()
    {
        _strip.Children.Clear();
        _hosts.Clear();
        IReadOnlyList<WidgetPreset> shown = WidgetPreset.Filter(_category, _search.Text, _favourites, _recent);
        foreach (WidgetPreset preset in shown) _strip.Children.Add(Card(preset));
        _count.Text = shown.Count == 0
            ? (_category == WidgetCategories.Favourites ? "No favourites yet. Click the star on a card." : _category == WidgetCategories.Recent ? "Nothing used yet." : "No widget matches.")
            : shown.Count + (shown.Count == 1 ? " widget" : " widgets");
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
            _categoryButtons[name] = button;
            _categoryRow.Children.Add(button);
        }

        var searchRow = new StackPanel { Orientation = Orientation.Horizontal };
        searchRow.Children.Add(new TextBlock { Text = "Search", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) });
        searchRow.Children.Add(_search);
        searchRow.Children.Add(_count);
        Fill();
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300, Content = _strip };
        Child = new StackPanel { Children = { searchRow, _categoryRow, scroll } };

        // One timer for all cards, running only while the gallery is on screen.
        _timer.Tick += (_, _) =>
        {
            if (!IsVisible) return;
            foreach (WidgetHost h in _hosts) h.TickNow();
        };
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    private UIElement Card(WidgetPreset p)
    {
        // The widget is drawn at its natural size (a 1920 x 1080 screen at full scale) and the Viewbox shrinks it to fit the chip.
        WidgetConfig w = p.Create();
        if (_theme.Length > 0) WidgetThemes.Apply(w, _theme);
        RectF r = w.Rect;
        w.SetRect(new RectF(0, 0, r.W, r.H));
        double pxW = Math.Max(10, r.W * 1920), pxH = Math.Max(10, r.H * 1080);
        var host = new WidgetHost { Width = pxW, Height = pxH, ManualTicks = true };
        host.Show(new[] { w }, 1920, 1080);
        _hosts.Add(host);
        double chipH = Math.Clamp((CardW - 20) * pxH / pxW + 20, 84, 170);
        var chip = new Border
        {
            Width = CardW,
            Height = chipH,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x12, 0x2A, 0x4A), Color.FromRgb(0x2B, 0x6E, 0x7F), 60),
            Child = new Viewbox { Margin = new Thickness(10), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = host },
        };

        chip.Cursor = System.Windows.Input.Cursors.Hand;
        chip.ToolTip = "Click to add this widget and edit it in the large preview below";
        chip.MouseLeftButtonUp += (_, _) => Chosen?.Invoke(p, true);

        bool fav = _favourites.Contains(p.Key);
        var star = new Button
        {
            Content = fav ? "★" : "☆",
            ToolTip = fav ? "Remove from favourites" : "Add to favourites",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 4, 0),
            Padding = new Thickness(5, 0, 5, 1),
            FontSize = 14,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        star.Click += (_, _) => FavouriteToggled?.Invoke(p.Key);
        var chipHolder = new Grid { Width = CardW };
        chipHolder.Children.Add(chip);
        chipHolder.Children.Add(star);

        var name = new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var shape = new TextBlock { Text = p.Shape, FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, MaxWidth = CardW, Height = 28 };
        var use = new Button { Content = "Add", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 3, 10, 3), ToolTip = "Adds this widget exactly as shown" };
        var custom = new Button { Content = "Customize", Padding = new Thickness(8, 3, 8, 3), ToolTip = "Adds it and jumps to its settings" };
        use.Click += (_, _) => Chosen?.Invoke(p, false);
        custom.Click += (_, _) => Chosen?.Invoke(p, true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { use, custom } };
        var inner = new StackPanel { Children = { chipHolder, name, shape, buttons } };
        return new Border { Width = CardW, Margin = new Thickness(0, 0, 14, 8), Child = inner };
    }
}
