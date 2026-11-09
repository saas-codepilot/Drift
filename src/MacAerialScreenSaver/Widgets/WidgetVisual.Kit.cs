using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MacAerialScreenSaver.Widgets;

// Small building blocks shared by the data widgets: glass tiles, bars, rings and a history line.
internal sealed partial class WidgetVisual
{
    private const string SymbolFont = "Segoe UI Symbol";

    /// <summary>True unless the user switched this part of the widget off.</summary>
    private bool Show(string part) => !_cfg.IsHidden(part);

    private bool Variant(string id) => string.Equals(WidgetVariants.Normalize(_cfg.Kind, _cfg.Variant), id, StringComparison.OrdinalIgnoreCase);

    private double Unit => _cfg.FontSize * _scale;

    private Brush AccentInk(double alpha = 1.0) => Ink(_cfg.AccentColor, alpha);

    /// <summary>A rounded inner surface (the glass tiles of the reference design). With a transparent widget it only adds spacing.</summary>
    private Border Tile(UIElement child, double padding = 0.28, double radius = 0.4)
    {
        bool surface = _cfg.Background != WidgetBackground.Transparent;
        return new Border
        {
            Child = child,
            Padding = new Thickness(Unit * padding),
            CornerRadius = new CornerRadius(Unit * radius),
            Background = surface ? Ink("#FFFFFF", 0.08) : null,
            BorderBrush = surface ? Ink("#FFFFFF", 0.16) : null,
            BorderThickness = surface ? new Thickness(Math.Max(1, _scale)) : new Thickness(0),
        };
    }

    private TextBlock Symbol(string glyph, double factor, Brush? brush = null)
    {
        TextBlock t = Line(factor);
        t.FontFamily = new FontFamily(SymbolFont);
        t.Text = glyph;
        if (brush is not null) t.Foreground = brush;
        return t;
    }

    /// <summary>A horizontal progress bar of the given pixel width. Call <see cref="SetBar"/> to change its value.</summary>
    private (Grid Root, Border Fill, double Width) Bar(double width, double height)
    {
        width = Math.Max(8, width);
        height = Math.Max(2, height);
        var fill = new Border { Height = height, Width = 0, CornerRadius = new CornerRadius(height / 2), Background = AccentInk(), HorizontalAlignment = HorizontalAlignment.Left };
        var root = new Grid { Width = width, Height = height };
        root.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2), Background = Ink("#FFFFFF", 0.18) });
        root.Children.Add(fill);
        return (root, fill, width);
    }

    private static void SetBar((Grid Root, Border Fill, double Width) bar, double fraction) => bar.Fill.Width = Math.Clamp(double.IsNaN(fraction) ? 0 : fraction, 0, 1) * bar.Width;

    /// <summary>A circular gauge that starts at the top and runs clockwise.</summary>
    private sealed class Ring : Canvas
    {
        private readonly Path _arc;
        private readonly double _size;
        private readonly double _thickness;

        public Ring(double size, double thickness, Brush track, Brush fill)
        {
            _size = Math.Max(10, size);
            _thickness = Math.Max(1, thickness);
            Width = Height = _size;
            double d = _size - _thickness;
            var circle = new Ellipse { Width = d, Height = d, Stroke = track, StrokeThickness = _thickness };
            SetLeft(circle, _thickness / 2);
            SetTop(circle, _thickness / 2);
            _arc = new Path { Stroke = fill, StrokeThickness = _thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            Children.Add(circle);
            Children.Add(_arc);
        }

        public void Set(double fraction)
        {
            double f = Math.Clamp(double.IsNaN(fraction) ? 0 : fraction, 0, 1);
            double r = (_size - _thickness) / 2;
            double c = _size / 2;
            if (f < 0.002)
            {
                _arc.Data = Geometry.Empty;
            }
            else if (f > 0.998)
            {
                _arc.Data = new EllipseGeometry(new Point(c, c), r, r);
            }
            else
            {
                double theta = f * 2 * Math.PI;
                var end = new Point(c + r * Math.Sin(theta), c - r * Math.Cos(theta));
                var figure = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
                figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true));
                _arc.Data = new PathGeometry(new[] { figure });
            }
        }
    }

    /// <summary>A small line chart of recent values.</summary>
    private sealed class Spark : Canvas
    {
        private readonly Polyline _line;
        private readonly Polygon _area;

        public Spark(double width, double height, Brush stroke, Brush fill, double thickness)
        {
            Width = width;
            Height = height;
            _area = new Polygon { Fill = fill };
            _line = new Polyline { Stroke = stroke, StrokeThickness = thickness, StrokeLineJoin = PenLineJoin.Round };
            Children.Add(_area);
            Children.Add(_line);
        }

        public void Set(double[] values, double max)
        {
            if (values.Length < 2 || max <= 0)
            {
                _line.Points = new PointCollection();
                _area.Points = new PointCollection();
                return;
            }

            var pts = new PointCollection(values.Length);
            double step = Width / (values.Length - 1);
            for (int i = 0; i < values.Length; i++) pts.Add(new Point(i * step, Height - Math.Clamp(values[i] / max, 0, 1) * (Height - 2) - 1));
            var area = new PointCollection(pts) { new Point(Width, Height), new Point(0, Height) };
            _line.Points = pts;
            _area.Points = area;
        }
    }

    private StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (UIElement c in children) p.Children.Add(c);
        return p;
    }

    private static string Degrees(double celsius, bool celsiusUnit) => (celsiusUnit ? celsius : WeatherParser.ToFahrenheit(celsius)).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + "°";

    /// <summary>A short message in the widget's own typography (nothing connected, loading, error).</summary>
    private FrameworkElement Notice(string title, string detail)
    {
        var column = new StackPanel();
        column.Children.Add(Line(0.8).With(title));
        TextBlock d = Wrapped(0.45, 14, alpha: 0.75);
        d.Text = detail;
        column.Children.Add(d);
        return column;
    }
}
