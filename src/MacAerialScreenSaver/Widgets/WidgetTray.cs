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
internal sealed record WidgetPreset(WidgetKind Kind, ClockStyle Style, string Name, RectF DefaultRect)
{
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

    public static IReadOnlyList<WidgetPreset> All { get; } = ClockStyles.All
        .Select(s => new WidgetPreset(WidgetKind.Clock, s, ClockStyles.Name(s) + " clock", ClockStyles.Create(WidgetKind.Clock, s).Rect))
        .Append(new WidgetPreset(WidgetKind.Date, ClockStyle.Minimal, "Date", ClockStyles.Create(WidgetKind.Date, ClockStyle.Minimal).Rect))
        .ToList();
}

/// <summary>A scrollable strip of cards. Each card draws the real widget, at its default size and position, on a small sample screen.</summary>
internal sealed class WidgetTray : Border
{
    private const double CardW = 168;
    private const double CardH = 94.5; // 16:9

    public event Action<WidgetPreset, bool>? Chosen;

    public WidgetTray()
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (WidgetPreset preset in WidgetPreset.All) strip.Children.Add(Card(preset));
        Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = strip,
        };
    }

    private UIElement Card(WidgetPreset p)
    {
        var screen = new Canvas
        {
            Width = CardW,
            Height = CardH,
            ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x12, 0x2A, 0x4A), Color.FromRgb(0x2B, 0x6E, 0x7F), 60),
        };
        var host = new WidgetHost();
        WidgetConfig w = ClockStyles.Create(p.Kind, p.Style);
        screen.Children.Add(host);
        host.Show(new[] { w }, CardW, CardH);

        var name = new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var shape = new TextBlock { Text = p.Shape, FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, MaxWidth = CardW, Height = 28 };
        var use = new Button { Content = "Use default", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 3, 8, 3), ToolTip = "Adds this widget exactly as shown" };
        var custom = new Button { Content = "Customize", Padding = new Thickness(8, 3, 8, 3), ToolTip = "Adds it and jumps to its settings" };
        use.Click += (_, _) => Chosen?.Invoke(p, false);
        custom.Click += (_, _) => Chosen?.Invoke(p, true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { use, custom } };
        var inner = new StackPanel { Children = { new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)), BorderThickness = new Thickness(1), Child = screen }, name, shape, buttons } };
        return new Border { Width = CardW + 2, Margin = new Thickness(0, 0, 14, 4), Child = inner };
    }
}
