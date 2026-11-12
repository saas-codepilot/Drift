using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MacAerialScreenSaver.Widgets;

/// <summary>One widget type in the gallery (Clock, Weather, ...) with every style or layout registered for it. The styles are the presets of <see cref="WidgetPreset.All"/>; nothing is defined twice.</summary>
internal sealed record WidgetTypeInfo(WidgetKind Kind, string Title, string Description, string Category, IReadOnlyList<WidgetPreset> Styles)
{
    /// <summary>The word the card uses for its variants: clocks and dates have styles, the data widgets have layouts.</summary>
    public string Noun => Kind is WidgetKind.Clock or WidgetKind.Date ? "style" : "layout";

    public string CountText => $"{Styles.Count} {Noun}{(Styles.Count == 1 ? "" : "s")} available";

    public string PopupTitle => Title + " Styles";

    /// <summary>The look shown on the card: the first registered style of the type.</summary>
    public WidgetPreset Representative => Styles[0];
}

/// <summary>A widget type that passed the current category and search, with the styles that matched (empty when only the type itself matched or when nothing narrows the list).</summary>
internal sealed record WidgetTypeMatch(WidgetTypeInfo Type, IReadOnlyList<WidgetPreset> Matches);

/// <summary>The gallery's list of widget types, built from the preset registry, and the search over types and styles.</summary>
internal static class WidgetGallery
{
    private static string TitleOf(WidgetKind kind) => kind switch
    {
        WidgetKind.WorldClock => "World Clock",
        WidgetKind.SystemMonitor => "System Monitor",
        WidgetKind.Sunrise => "Sunrise & Sunset",
        WidgetKind.FocusTimer => "Focus Timer",
        _ => kind.ToString(),
    };

    private static string DescriptionOf(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => "Digital, analog and typographic clocks.",
        WidgetKind.Date => "Today's date, plain or with a big day number.",
        WidgetKind.Weather => "Current conditions and the forecast for your place.",
        WidgetKind.Music => "What is playing now, with artwork and progress.",
        WidgetKind.Calendar => "A month, a week, an agenda or the next event.",
        WidgetKind.WorldClock => "The local time in several cities.",
        WidgetKind.SystemMonitor => "CPU, memory, battery and network at a glance.",
        WidgetKind.Sunrise => "Sunrise, sunset and the length of the day.",
        WidgetKind.Countdown => "Days to a date, or the years since one.",
        WidgetKind.Quote => "A line of text with its author.",
        WidgetKind.Stopwatch => "A stopwatch with large digits.",
        WidgetKind.FocusTimer => "A focus timer with a ring or a bar.",
        _ => "",
    };

    /// <summary>One entry per widget type, in the order the registry lists them. Every preset of <see cref="WidgetPreset.All"/> is under exactly one type.</summary>
    public static IReadOnlyList<WidgetTypeInfo> Types { get; } = WidgetPreset.All
        .GroupBy(p => p.Kind)
        .Select(g => new WidgetTypeInfo(g.Key, TitleOf(g.Key), DescriptionOf(g.Key), WidgetCategories.Of(g.Key), g.ToList()))
        .ToList();

    public static WidgetTypeInfo Of(WidgetKind kind) => Types.First(t => t.Kind == kind);

    private static bool Has(string? text, string q) => text is not null && text.Contains(q, StringComparison.OrdinalIgnoreCase);

    private static bool StyleHit(WidgetPreset p, string q) =>
        Has(p.Name, q) || Has(p.StyleName, q) || Has(p.StyleNote, q);

    /// <summary>
    /// The type cards for a category and a search text. A search matches a type by its name, description or category (then every style stays available),
    /// and also by the name or description of any of its styles. Favourites and Recent list the types that hold such a style; Recent starts with the most recently used.
    /// </summary>
    public static IReadOnlyList<WidgetTypeMatch> Filter(string category, string? search, IReadOnlyCollection<string> favourites, IReadOnlyList<string> recent)
    {
        string q = (search ?? "").Trim();
        var result = new List<(WidgetTypeMatch Match, int Order)>();
        int typeIndex = 0;
        foreach (WidgetTypeInfo type in Types)
        {
            typeIndex++;
            IEnumerable<WidgetPreset> pool = type.Styles;
            int order = typeIndex;
            bool listsStyles = false;
            if (category == WidgetCategories.Favourites)
            {
                pool = type.Styles.Where(p => favourites.Contains(p.Key));
                listsStyles = true;
            }
            else if (category == WidgetCategories.Recent)
            {
                pool = type.Styles.Where(p => recent.Contains(p.Key));
                listsStyles = true;
                order = pool.Select(p => recent.ToList().IndexOf(p.Key)).DefaultIfEmpty(int.MaxValue).Min();
            }
            else if (category != WidgetCategories.All && type.Category != category)
            {
                continue;
            }

            List<WidgetPreset> available = pool.ToList();
            if (available.Count == 0) continue;

            List<WidgetPreset> matches = listsStyles ? available : new List<WidgetPreset>();
            if (q.Length > 0)
            {
                bool typeHit = Has(type.Title, q) || Has(type.Description, q) || Has(type.Category, q) || Has(type.Kind.ToString(), q);
                List<WidgetPreset> styleHits = available.Where(p => StyleHit(p, q)).ToList();
                if (!typeHit && styleHits.Count == 0) continue;
                matches = styleHits;
            }

            result.Add((new WidgetTypeMatch(type, matches), order));
        }

        return result.OrderBy(r => r.Order).Select(r => r.Match).ToList();
    }
}

/// <summary>The pure arithmetic of the responsive card grid, kept apart so it can be tested without a window.</summary>
internal static class GalleryLayout
{
    /// <summary>How many columns of at least <paramref name="minItem"/> fit in the width. Never fewer than one.</summary>
    public static int Columns(double width, double minItem, double gap)
    {
        if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0 || minItem <= 0) return 1;
        return Math.Max(1, (int)Math.Floor((width + gap) / (minItem + gap)));
    }

    /// <summary>The width every card gets so that the columns fill the row exactly.</summary>
    public static double ItemWidth(double width, int columns, double gap) =>
        Math.Max(1, (width - gap * (columns - 1)) / Math.Max(1, columns));

    public static int Rows(int count, int columns) => count <= 0 ? 0 : (count + columns - 1) / Math.Max(1, columns);
}

/// <summary>A panel that lays its children out in equal columns and equal rows: every child gets the same width and the same height, and the number of columns follows the available width.</summary>
internal sealed class ResponsiveGrid : Panel
{
    public double MinItemWidth { get; set; } = 200;

    public double ItemHeight { get; set; } = 170;

    public double Gap { get; set; } = 12;

    private double WidthFor(double available) => double.IsInfinity(available) || double.IsNaN(available) ? MinItemWidth * 3 + Gap * 2 : available;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = WidthFor(availableSize.Width);
        int columns = GalleryLayout.Columns(width, MinItemWidth, Gap);
        double itemW = GalleryLayout.ItemWidth(width, columns, Gap);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(itemW, ItemHeight));
        int rows = GalleryLayout.Rows(InternalChildren.Count, columns);
        return new Size(width, rows == 0 ? 0 : rows * ItemHeight + (rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int columns = GalleryLayout.Columns(finalSize.Width, MinItemWidth, Gap);
        double itemW = GalleryLayout.ItemWidth(finalSize.Width, columns, Gap);
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int row = i / columns, col = i % columns;
            InternalChildren[i].Arrange(new Rect(col * (itemW + Gap), row * (ItemHeight + Gap), itemW, ItemHeight));
        }

        return finalSize;
    }
}

/// <summary>Draws a preset's widget on a sample chip. The widget is drawn at its natural size (a 1920 x 1080 screen) and the Viewbox scales it to the chip, so every chip has the same fixed size whatever the widget's shape.</summary>
internal static class PresetPreview
{
    public static Border Chip(WidgetPreset preset, string theme, double height, ICollection<WidgetHost> hosts, double? width = null)
    {
        WidgetConfig w = preset.Create();
        if (theme.Length > 0) WidgetThemes.Apply(w, theme);
        RectF r = w.Rect;
        w.SetRect(new RectF(0, 0, r.W, r.H));
        double pxW = Math.Max(10, r.W * 1920), pxH = Math.Max(10, r.H * 1080);
        var host = new WidgetHost { Width = pxW, Height = pxH, ManualTicks = true };
        host.Show(new[] { w }, 1920, 1080);
        hosts.Add(host);
        var chip = new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(9),
            ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x12, 0x2A, 0x4A), Color.FromRgb(0x2B, 0x6E, 0x7F), 60),
            Child = new Viewbox { Margin = new Thickness(10), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = host },
        };
        if (width is double fixedWidth) chip.Width = fixedWidth;
        return chip;
    }
}
