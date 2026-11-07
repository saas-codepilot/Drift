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

/// <summary>One ready-made widget the user can add: its look, and where and how big it is by default.</summary>
internal sealed record WidgetPreset(WidgetKind Kind, ClockStyle Style, string Name, bool Compact = true)
{
    /// <summary>A new widget with this preset's look, size and position.</summary>
    public WidgetConfig Create()
    {
        WidgetConfig w = ClockStyles.Create(Kind, Style);
        if (Kind == WidgetKind.WorldClock && !Compact)
        {
            w.Compact = false;
            w.FontSize = 40;
            w.SetRect(new RectF(0.04, 0.34, 0.24, 0.34));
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

    /// <summary>Every widget the tray offers, grouped: clocks, dates, then the data widgets.</summary>
    public static IReadOnlyList<WidgetPreset> All { get; } = ClockStyles.All
        .Select(s => new WidgetPreset(WidgetKind.Clock, s, ClockStyles.Name(s) + " clock"))
        .Concat(new[]
        {
            new WidgetPreset(WidgetKind.Date, ClockStyle.Minimal, "Date"),
            new WidgetPreset(WidgetKind.Date, ClockStyle.Stacked, "Date, big day"),
            new WidgetPreset(WidgetKind.WorldClock, ClockStyle.Minimal, "World clock, compact"),
            new WidgetPreset(WidgetKind.WorldClock, ClockStyle.Minimal, "World clock, expanded", Compact: false),
            new WidgetPreset(WidgetKind.Countdown, ClockStyle.Minimal, "Countdown"),
            new WidgetPreset(WidgetKind.Quote, ClockStyle.Minimal, "Quote"),
            new WidgetPreset(WidgetKind.Sunrise, ClockStyle.Minimal, "Sunrise and sunset"),
            new WidgetPreset(WidgetKind.Weather, ClockStyle.Minimal, "Weather"),
            new WidgetPreset(WidgetKind.SystemMonitor, ClockStyle.Minimal, "System monitor"),
            new WidgetPreset(WidgetKind.Calendar, ClockStyle.Minimal, "Month calendar"),
        })
        .ToList();
}

/// <summary>A scrollable gallery of cards. Each card draws only the widget itself, at its default look, on a small sample chip.</summary>
internal sealed class WidgetTray : Border
{
    private const double CardW = 190;
    private const double ChipH = 104;

    public event Action<WidgetPreset, bool>? Chosen;

    private readonly WrapPanel _strip = new() { Orientation = Orientation.Horizontal };
    private string _theme = "";

    /// <summary>Shows every card with the given theme (empty = the plain preset look).</summary>
    public void SetTheme(string theme)
    {
        _theme = theme ?? "";
        Fill();
    }

    private void Fill()
    {
        _strip.Children.Clear();
        foreach (WidgetPreset preset in WidgetPreset.All) _strip.Children.Add(Card(preset));
    }

    public WidgetTray()
    {
        Fill();
        Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 250,
            Content = _strip,
        };
    }

    private UIElement Card(WidgetPreset p)
    {
        // The widget is drawn at its natural size (a 1920 x 1080 screen at full scale) and the Viewbox shrinks it to fit the chip.
        WidgetConfig w = p.Create();
        if (_theme.Length > 0) WidgetThemes.Apply(w, _theme);
        RectF r = w.Rect;
        w.SetRect(new RectF(0, 0, r.W, r.H));
        double pxW = Math.Max(10, r.W * 1920), pxH = Math.Max(10, r.H * 1080);
        var host = new WidgetHost { Width = pxW, Height = pxH };
        host.Show(new[] { w }, 1920, 1080);
        var chip = new Border
        {
            Width = CardW,
            Height = ChipH,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x12, 0x2A, 0x4A), Color.FromRgb(0x2B, 0x6E, 0x7F), 60),
            Child = new Viewbox { Margin = new Thickness(10), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = host },
        };

        chip.Cursor = System.Windows.Input.Cursors.Hand;
        chip.ToolTip = "Click to add this widget and edit it in the large preview below";
        chip.MouseLeftButtonUp += (_, _) => Chosen?.Invoke(p, true);
        var name = new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var shape = new TextBlock { Text = p.Shape, FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, MaxWidth = CardW, Height = 28 };
        var use = new Button { Content = "Use default", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 3, 8, 3), ToolTip = "Adds this widget exactly as shown" };
        var custom = new Button { Content = "Customize", Padding = new Thickness(8, 3, 8, 3), ToolTip = "Adds it and jumps to its settings" };
        use.Click += (_, _) => Chosen?.Invoke(p, false);
        custom.Click += (_, _) => Chosen?.Invoke(p, true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { use, custom } };
        var inner = new StackPanel { Children = { chip, name, shape, buttons } };
        return new Border { Width = CardW, Margin = new Thickness(0, 0, 14, 8), Child = inner };
    }
}
