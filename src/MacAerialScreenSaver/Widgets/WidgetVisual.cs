using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace MacAerialScreenSaver.Widgets;

/// <summary>
/// Draws one widget (a clock in one of seven styles, or a date) from its <see cref="WidgetConfig"/>.
/// The same class draws the widget on the screen saver overlay and in the Widget Studio, so what you edit is what you get.
/// It knows nothing about video. <paramref name="scale"/> is the screen height in device-independent pixels divided by 1080.
/// </summary>
internal sealed class WidgetVisual
{
    private readonly WidgetConfig _cfg;
    private readonly double _scale;
    private readonly Border _root = new();
    private Action<DateTime> _update = _ => { };

    public WidgetVisual(WidgetConfig config, double scale)
    {
        _cfg = config;
        _scale = Math.Max(0.05, scale);

        _root.Opacity = _cfg.Opacity;
        _root.CornerRadius = new CornerRadius(_cfg.CornerRadius * _scale);
        ApplyBackground();

        FrameworkElement content = _cfg.Kind == WidgetKind.Date ? BuildDate()
            : _cfg.Style == ClockStyle.Analog ? BuildAnalog()
            : _cfg.Style == ClockStyle.Flip ? BuildFlip()
            : _cfg.Style == ClockStyle.Compact ? BuildCompact()
            : _cfg.Style == ClockStyle.Luxury ? BuildLuxury()
            : BuildTimeAndDate();

        if (_cfg.Shadow && _cfg.Style != ClockStyle.Analog)
        {
            content.Effect = new DropShadowEffect { BlurRadius = 14 * _scale, ShadowDepth = 2 * _scale, Opacity = 0.65, Color = Colors.Black };
        }

        bool grows = _cfg.Style == ClockStyle.Analog && _cfg.Kind == WidgetKind.Clock;
        _root.Child = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = grows ? StretchDirection.Both : StretchDirection.DownOnly,
            HorizontalAlignment = grows ? HorizontalAlignment.Center : Horizontal(_cfg.Alignment),
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };
    }

    public WidgetConfig Config => _cfg;

    public FrameworkElement Element => _root;

    /// <summary>Redraws for the given time. Cheap: only text that changed is touched.</summary>
    public void Update(DateTime now) => _update(now);

    // ---- styles ----

    private FrameworkElement BuildTimeAndDate()
    {
        var time = new SpacedText(this, 1.0, _cfg.LetterSpacing);
        TextBlock suffix = Text(0.33);
        suffix.VerticalAlignment = VerticalAlignment.Bottom;
        suffix.Margin = new Thickness(8 * _scale, 0, 0, 0.12 * _cfg.FontSize * _scale);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Horizontal(_cfg.Alignment) };
        row.Children.Add(time.Element);
        row.Children.Add(suffix);

        var column = new StackPanel { Orientation = Orientation.Vertical };
        column.Children.Add(row);
        SpacedText? date = null;
        if (_cfg.ShowDate)
        {
            date = new SpacedText(this, 0.28, Math.Max(0, _cfg.LetterSpacing * 0.3));
            date.Element.HorizontalAlignment = Horizontal(_cfg.Alignment);
            date.Element.Margin = new Thickness(0, 4 * _scale, 0, 0);
            column.Children.Add(date.Element);
        }

        _update = now =>
        {
            TimeParts t = ClockFormatter.Time(now, _cfg.Use24Hour, _cfg.ShowSeconds);
            time.Set(Core(t));
            suffix.Text = t.Suffix;
            suffix.Visibility = t.Suffix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            date?.Set(ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday));
        };
        return column;
    }

    private FrameworkElement BuildDate()
    {
        var date = new SpacedText(this, 1.0, _cfg.LetterSpacing);
        _update = now => date.Set(ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday));
        return date.Element;
    }

    private FrameworkElement BuildCompact()
    {
        var time = new SpacedText(this, 1.0, _cfg.LetterSpacing);
        TextBlock suffix = Text(0.5);
        suffix.Margin = new Thickness(6 * _scale, 0, 0, 0);
        suffix.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Horizontal(_cfg.Alignment) };
        row.Children.Add(time.Element);
        row.Children.Add(suffix);
        TextBlock? date = null;
        if (_cfg.ShowDate)
        {
            date = Text(0.55);
            date.Margin = new Thickness(18 * _scale, 0, 0, 0);
            date.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(date);
        }

        _update = now =>
        {
            TimeParts t = ClockFormatter.Time(now, _cfg.Use24Hour, _cfg.ShowSeconds);
            time.Set(Core(t));
            suffix.Text = t.Suffix;
            suffix.Visibility = t.Suffix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (date is not null) date.Text = ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday);
        };
        return row;
    }

    private FrameworkElement BuildLuxury()
    {
        var time = new SpacedText(this, 1.0, _cfg.LetterSpacing);
        TextBlock suffix = Text(0.3);
        suffix.VerticalAlignment = VerticalAlignment.Bottom;
        suffix.Margin = new Thickness(10 * _scale, 0, 0, 0.1 * _cfg.FontSize * _scale);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Horizontal(_cfg.Alignment) };
        row.Children.Add(time.Element);
        row.Children.Add(suffix);

        var column = new StackPanel { Orientation = Orientation.Vertical };
        column.Children.Add(row);
        SpacedText? date = null;
        if (_cfg.ShowDate)
        {
            column.Children.Add(new Border
            {
                Height = Math.Max(1, 1.5 * _scale),
                Margin = new Thickness(0, 8 * _scale, 0, 10 * _scale),
                Background = Ink(_cfg.TextColor, 0.7),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            });
            date = new SpacedText(this, 0.24, Math.Max(3, _cfg.LetterSpacing * 0.5));
            date.Element.HorizontalAlignment = Horizontal(_cfg.Alignment);
            column.Children.Add(date.Element);
        }

        _update = now =>
        {
            TimeParts t = ClockFormatter.Time(now, _cfg.Use24Hour, _cfg.ShowSeconds);
            time.Set(Core(t));
            suffix.Text = t.Suffix;
            suffix.Visibility = t.Suffix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            date?.Set(ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday).ToUpperInvariant());
        };
        return column;
    }

    private FrameworkElement BuildAnalog()
    {
        const double size = 200;
        Brush ink = Ink(_cfg.TextColor);
        var canvas = new Canvas { Width = size, Height = size };
        canvas.Children.Add(new Ellipse { Width = size - 6, Height = size - 6, Stroke = ink, StrokeThickness = 3, Fill = Brushes.Transparent });
        Canvas.SetLeft(canvas.Children[0], 3);
        Canvas.SetTop(canvas.Children[0], 3);

        for (int i = 0; i < 12; i++)
        {
            bool major = i % 3 == 0;
            var tick = new Line
            {
                X1 = 100, Y1 = 12, X2 = 100, Y2 = major ? 28 : 21,
                Stroke = ink, StrokeThickness = major ? 4 : 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = new RotateTransform(i * 30, 100, 100),
            };
            canvas.Children.Add(tick);
        }

        RotateTransform hour = Hand(canvas, ink, 52, 7);
        RotateTransform minute = Hand(canvas, ink, 76, 4.5);
        RotateTransform? second = _cfg.ShowSeconds ? Hand(canvas, ink, 84, 1.8) : null;
        var dot = new Ellipse { Width = 12, Height = 12, Fill = ink };
        Canvas.SetLeft(dot, 94);
        Canvas.SetTop(dot, 94);
        canvas.Children.Add(dot);

        var face = new Viewbox { Stretch = Stretch.Uniform, Child = canvas };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(face);
        TextBlock? date = null;
        if (_cfg.ShowDate)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            date = Text(1.0);
            date.FontSize = Math.Max(4, _cfg.FontSize * 0.9); // the face and date live in a 300-unit space that the Viewbox scales
            date.HorizontalAlignment = HorizontalAlignment.Center;
            date.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(date, 1);
            grid.Children.Add(date);
        }

        // The Viewbox that hosts this grid scales it up to the widget rectangle.
        grid.Width = 300;
        grid.Height = date is null ? 300 : 300 + _cfg.FontSize * 1.6;
        _update = now =>
        {
            (double h, double m, double s) = ClockFormatter.AnalogAngles(now);
            hour.Angle = h;
            minute.Angle = m;
            if (second is not null) second.Angle = s;
            if (date is not null) date.Text = ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday);
        };
        return grid;
    }

    private FrameworkElement BuildFlip()
    {
        var cards = new List<FlipCard>
        {
            new(this, 'h'),
            new(this, 'm'),
        };
        if (_cfg.ShowSeconds) cards.Add(new FlipCard(this, 's'));

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Horizontal(_cfg.Alignment) };
        for (int i = 0; i < cards.Count; i++)
        {
            cards[i].Element.Margin = new Thickness(i == 0 ? 0 : 0.1 * _cfg.FontSize * _scale, 0, 0, 0);
            row.Children.Add(cards[i].Element);
        }

        TextBlock suffix = Text(0.3);
        suffix.VerticalAlignment = VerticalAlignment.Bottom;
        suffix.Margin = new Thickness(0.1 * _cfg.FontSize * _scale, 0, 0, 0.1 * _cfg.FontSize * _scale);
        row.Children.Add(suffix);

        var column = new StackPanel { Orientation = Orientation.Vertical };
        column.Children.Add(row);
        TextBlock? date = null;
        if (_cfg.ShowDate)
        {
            date = Text(0.3);
            date.HorizontalAlignment = Horizontal(_cfg.Alignment);
            date.Margin = new Thickness(0, 8 * _scale, 0, 0);
            column.Children.Add(date);
        }

        _update = now =>
        {
            TimeParts t = ClockFormatter.Time(now, _cfg.Use24Hour, _cfg.ShowSeconds);
            foreach (FlipCard c in cards) c.Set(c.Kind == 'h' ? PadHour(t.Hours) : c.Kind == 'm' ? t.Minutes : t.Seconds);
            suffix.Text = t.Suffix;
            suffix.Visibility = t.Suffix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (date is not null) date.Text = ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday);
        };
        return column;
    }

    // ---- helpers ----

    private static string Core(TimeParts t) => t.Hours + ":" + t.Minutes + (t.Seconds.Length > 0 ? ":" + t.Seconds : "");

    private static string PadHour(string h) => h.Length == 1 ? "0" + h : h;

    private RotateTransform Hand(Canvas canvas, Brush ink, double length, double thickness)
    {
        var rotate = new RotateTransform(0, 100, 100);
        canvas.Children.Add(new Line
        {
            X1 = 100, Y1 = 100, X2 = 100, Y2 = 100 - length,
            Stroke = ink, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = rotate,
        });
        return rotate;
    }

    private void ApplyBackground()
    {
        double pad = 0;
        switch (_cfg.Background)
        {
            case WidgetBackground.Solid:
                _root.Background = Ink(_cfg.BackgroundColor, _cfg.BackgroundOpacity);
                pad = 14;
                break;
            case WidgetBackground.Glass:
                // A frosted-glass look: translucent light gradient with a bright edge. (WPF cannot blur the video behind a window.)
                _root.Background = new LinearGradientBrush(Color.FromArgb(0x44, 255, 255, 255), Color.FromArgb(0x16, 255, 255, 255), 90);
                pad = 14;
                break;
        }

        double border = _cfg.BorderThickness;
        Brush? borderBrush = border > 0 ? Ink(_cfg.BorderColor) : null;
        if (_cfg.Background == WidgetBackground.Glass && border <= 0)
        {
            border = 1;
            borderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255));
        }

        if (border > 0)
        {
            _root.BorderThickness = new Thickness(border * _scale);
            _root.BorderBrush = borderBrush;
            pad = Math.Max(pad, 10);
        }

        _root.Padding = new Thickness(pad * _scale);
    }

    private TextBlock Text(double sizeFactor, FontWeight? weight = null)
    {
        return new TextBlock
        {
            FontFamily = new FontFamily(_cfg.FontFamily),
            FontSize = Math.Max(1, _cfg.FontSize * _scale * sizeFactor),
            FontWeight = weight ?? Weight(_cfg.FontWeight),
            FontStyle = _cfg.Italic ? FontStyles.Italic : FontStyles.Normal,
            Foreground = Ink(_cfg.TextColor),
            TextAlignment = _cfg.Alignment switch { WidgetAlign.Center => TextAlignment.Center, WidgetAlign.Right => TextAlignment.Right, _ => TextAlignment.Left },
        };
    }

    internal static Brush Ink(string hex, double alphaFactor = 1.0)
    {
        ColorText.TryParse(hex, out byte a, out byte r, out byte g, out byte b);
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(a * alphaFactor, 0, 255), r, g, b));
        brush.Freeze();
        return brush;
    }

    internal static FontWeight Weight(string name) => name switch
    {
        "Thin" => FontWeights.Thin,
        "Light" => FontWeights.Light,
        "SemiBold" => FontWeights.SemiBold,
        "Bold" => FontWeights.Bold,
        _ => FontWeights.Normal,
    };

    private static HorizontalAlignment Horizontal(WidgetAlign a) => a switch
    {
        WidgetAlign.Center => HorizontalAlignment.Center,
        WidgetAlign.Right => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left,
    };

    /// <summary>Text with optional letter spacing. WPF has no letter-spacing property, so spaced text is one block per character.</summary>
    private sealed class SpacedText
    {
        private readonly WidgetVisual _owner;
        private readonly double _factor;
        private readonly double _spacing;
        private readonly TextBlock? _single;
        private readonly StackPanel? _panel;

        public SpacedText(WidgetVisual owner, double sizeFactor, double letterSpacing)
        {
            _owner = owner;
            _factor = sizeFactor;
            _spacing = letterSpacing * owner._scale;
            if (Math.Abs(letterSpacing) < 0.01)
            {
                _single = owner.Text(sizeFactor);
                Element = _single;
            }
            else
            {
                _panel = new StackPanel { Orientation = Orientation.Horizontal };
                Element = _panel;
            }
        }

        public FrameworkElement Element { get; }

        public void Set(string text)
        {
            if (_single is not null)
            {
                if (_single.Text != text) _single.Text = text;
                return;
            }

            StackPanel panel = _panel!;
            while (panel.Children.Count < text.Length)
            {
                TextBlock tb = _owner.Text(_factor);
                tb.Margin = new Thickness(0, 0, _spacing, 0);
                panel.Children.Add(tb);
            }

            while (panel.Children.Count > text.Length) panel.Children.RemoveAt(panel.Children.Count - 1);
            for (int i = 0; i < text.Length; i++)
            {
                var tb = (TextBlock)panel.Children[i];
                string ch = text[i].ToString();
                if (tb.Text != ch) tb.Text = ch;
            }
        }
    }

    /// <summary>One flip-clock card: two digits on a dark tile with a centre split line. The digits squash briefly when they change.</summary>
    private sealed class FlipCard
    {
        private readonly WidgetVisual _owner;
        private readonly TextBlock _digits;
        private readonly ScaleTransform _scaleY = new(1, 1);
        private string _last = "";

        public FlipCard(WidgetVisual owner, char kind)
        {
            _owner = owner;
            Kind = kind;
            double fs = owner._cfg.FontSize * owner._scale;
            _digits = owner.Text(1.0);
            _digits.TextAlignment = TextAlignment.Center;
            _digits.RenderTransformOrigin = new Point(0.5, 0.5);
            _digits.RenderTransform = _scaleY;

            var grid = new Grid();
            grid.Children.Add(_digits);
            grid.Children.Add(new Border
            {
                Height = Math.Max(1.5, 0.025 * fs),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)),
            });
            Element = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)),
                CornerRadius = new CornerRadius(0.12 * fs),
                Padding = new Thickness(0.16 * fs, 0.02 * fs, 0.16 * fs, 0.06 * fs),
                Child = grid,
            };
        }

        public char Kind { get; }

        public FrameworkElement Element { get; }

        public void Set(string value)
        {
            if (value == _last) return;
            bool animate = _last.Length > 0 && _owner._cfg.Animation;
            _last = value;
            _digits.Text = value;
            if (animate)
            {
                _scaleY.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.15, 1.0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            }
        }
    }
}
