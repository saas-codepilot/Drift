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
internal sealed partial class WidgetVisual
{
    private readonly WidgetConfig _cfg;
    private readonly double _scale;
    private readonly Border _root = new();
    private Action<DateTime> _update = _ => { };
    private double _pad;
    private bool _glass;

    public WidgetVisual(WidgetConfig config, double scale)
    {
        _cfg = config;
        _scale = Math.Max(0.05, scale);

        _root.Opacity = _cfg.Opacity;
        _root.CornerRadius = new CornerRadius(_cfg.CornerRadius * _scale);
        ApplyBackground();

        FrameworkElement content = _cfg.Kind switch
        {
            WidgetKind.Date => _cfg.Style == ClockStyle.Stacked ? BuildDateBig() : BuildDate(),
            WidgetKind.WorldClock => BuildWorldClock(),
            WidgetKind.Countdown => BuildCountdown(),
            WidgetKind.Quote => BuildQuote(),
            WidgetKind.Sunrise => BuildSunrise(),
            WidgetKind.SystemMonitor => BuildSystemMonitor(),
            WidgetKind.Weather => BuildWeather(),
            WidgetKind.Calendar => BuildCalendar(),
            WidgetKind.Music => BuildMusic(),
            WidgetKind.Stopwatch => BuildStopwatch(),
            WidgetKind.FocusTimer => BuildFocusTimer(),
            _ => _cfg.Style switch
            {
                ClockStyle.Analog or ClockStyle.AnalogMinimal or ClockStyle.AnalogRoman or ClockStyle.AnalogModern => BuildAnalog(),
                ClockStyle.Flip or ClockStyle.Tiles => BuildFlip(),
                ClockStyle.Compact => BuildCompact(),
                ClockStyle.Luxury => BuildLuxury(),
                ClockStyle.Stacked => BuildStacked(),
                ClockStyle.Words => BuildWords(),
                ClockStyle.Binary => BuildBinary(),
                _ => BuildTimeAndDate(),
            },
        };

        bool analog = _cfg.Kind == WidgetKind.Clock && ClockStyles.IsAnalog(_cfg.Style);
        if (_cfg.Kind == WidgetKind.Clock && _cfg.Style == ClockStyle.Neon)
        {
            content.Effect = new DropShadowEffect { BlurRadius = 26 * _scale, ShadowDepth = 0, Opacity = 0.95, Color = ColorOf(_cfg.TextColor) };
        }
        else if (_cfg.Shadow && !analog)
        {
            content.Effect = new DropShadowEffect { BlurRadius = 14 * _scale, ShadowDepth = 2 * _scale, Opacity = 0.65, Color = Colors.Black };
        }

        bool grows = analog;
        if (_cfg.Glow > 0.01)
        {
            _root.Effect = new DropShadowEffect { BlurRadius = (10 + 34 * _cfg.Glow) * _scale, ShadowDepth = 0, Opacity = 0.25 + 0.55 * _cfg.Glow, Color = ColorOf(_cfg.AccentColor) };
        }

        var box = new Viewbox
        {
            Margin = new Thickness(_pad),
            Stretch = Stretch.Uniform,
            StretchDirection = grows ? StretchDirection.Both : StretchDirection.DownOnly,
            HorizontalAlignment = grows ? HorizontalAlignment.Center : Horizontal(_cfg.Alignment),
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };
        if (_glass)
        {
            var stack = new Grid();
            foreach (UIElement layer in GlassLayers()) stack.Children.Add(layer);
            stack.Children.Add(box);
            _root.Child = stack;
        }
        else
        {
            _root.Child = box;
        }
    }

    /// <summary>The frosted-glass layers: a dark tint (keeps text readable on bright video), a light frost, and a soft sheen on the top half.</summary>
    private UIElement[] GlassLayers()
    {
        double g = Math.Clamp(_cfg.GlassIntensity, 0, 1);
        static byte A(double v) => (byte)Math.Clamp(v, 0, 255);
        CornerRadius cr = _root.CornerRadius;
        var under = new Border { CornerRadius = cr, IsHitTestVisible = false, Background = new SolidColorBrush(Color.FromArgb(A(34 + 70 * g), 8, 12, 24)) };
        var frostStops = new GradientStopCollection { new GradientStop(Color.FromArgb(A(20 + 90 * g), 255, 255, 255), 0), new GradientStop(Color.FromArgb(A(6 + 34 * g), 255, 255, 255), 1) };
        var frost = new Border { CornerRadius = cr, IsHitTestVisible = false, Background = new LinearGradientBrush(frostStops) { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) } };
        var sheenStops = new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(A(10 + 60 * g), 255, 255, 255), 0),
            new GradientStop(Color.FromArgb(A(2 + 10 * g), 255, 255, 255), 0.5),
            new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.5001),
            new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
        };
        var sheen = new Border { CornerRadius = cr, IsHitTestVisible = false, Background = new LinearGradientBrush(sheenStops) { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) } };
        return new UIElement[] { under, frost, sheen };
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
        bool minimal = _cfg.Style == ClockStyle.AnalogMinimal;
        bool roman = _cfg.Style == ClockStyle.AnalogRoman;
        bool modern = _cfg.Style == ClockStyle.AnalogModern;
        Brush accent = modern ? Ink(_cfg.BackgroundColor) : ink;
        var canvas = new Canvas { Width = size, Height = size };
        var ring = new Ellipse
        {
            Width = size - 6, Height = size - 6,
            Stroke = minimal ? Brushes.Transparent : ink, StrokeThickness = modern ? 5 : roman ? 2 : 3,
            Fill = modern ? Ink("#000000", 0.35) : Brushes.Transparent,
        };
        canvas.Children.Add(ring);
        Canvas.SetLeft(ring, 3);
        Canvas.SetTop(ring, 3);

        if (minimal)
        {
            for (int i = 0; i < 4; i++)
            {
                var tick = new Ellipse { Width = 7, Height = 7, Fill = ink };
                Canvas.SetLeft(tick, 96.5 + 84 * Math.Sin(i * Math.PI / 2));
                Canvas.SetTop(tick, 96.5 - 84 * Math.Cos(i * Math.PI / 2));
                canvas.Children.Add(tick);
            }
        }
        else if (roman)
        {
            string[] numerals = { "XII", "I", "II", "III", "IIII", "V", "VI", "VII", "VIII", "IX", "X", "XI" };
            for (int i = 0; i < 12; i++)
            {
                var cell = new Grid { Width = 34, Height = 24 };
                cell.Children.Add(new TextBlock
                {
                    Text = numerals[i], FontFamily = new FontFamily(_cfg.FontFamily), FontSize = 15, Foreground = ink,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });
                Canvas.SetLeft(cell, 100 + 76 * Math.Sin(i * Math.PI / 6) - 17);
                Canvas.SetTop(cell, 100 - 76 * Math.Cos(i * Math.PI / 6) - 12);
                canvas.Children.Add(cell);
            }
        }
        else
        {
            for (int i = 0; i < (modern ? 60 : 12); i++)
            {
                bool major = modern ? i % 5 == 0 : i % 3 == 0;
                double step = modern ? 6 : 30;
                double length = modern ? (major ? 14 : 5) : (major ? 16 : 9);
                var tick = new Line
                {
                    X1 = 100, Y1 = 12, X2 = 100, Y2 = 12 + length,
                    Stroke = ink, StrokeThickness = modern ? (major ? 4 : 1.5) : (major ? 4 : 2), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    RenderTransform = new RotateTransform(i * step, 100, 100),
                };
                canvas.Children.Add(tick);
            }
        }

        RotateTransform hour = Hand(canvas, ink, 52, minimal ? 3.5 : modern ? 8 : 7);
        RotateTransform minute = Hand(canvas, ink, 76, minimal ? 2.5 : modern ? 5 : 4.5);
        RotateTransform? second = _cfg.ShowSeconds ? Hand(canvas, accent, 84, minimal ? 1 : modern ? 2.4 : 1.8) : null;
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
                // A frosted-glass look built from layers (see GlassLayers). WPF cannot blur the video behind a window, so this is tint, frost and sheen, not a real blur.
                _glass = true;
                pad = 16;
                break;
        }

        double border = _cfg.BorderThickness;
        Brush? borderBrush = border > 0 ? Ink(_cfg.BorderColor) : null;
        if (_cfg.Background == WidgetBackground.Glass && border <= 0)
        {
            border = 1;
            double gi = Math.Clamp(_cfg.GlassIntensity, 0, 1);
            var edge = new GradientStopCollection { new GradientStop(Color.FromArgb((byte)(80 + 110 * gi), 255, 255, 255), 0), new GradientStop(Color.FromArgb((byte)(24 + 40 * gi), 255, 255, 255), 1) };
            borderBrush = new LinearGradientBrush(edge) { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        }

        if (border > 0)
        {
            _root.BorderThickness = new Thickness(border * _scale);
            _root.BorderBrush = borderBrush;
            pad = Math.Max(pad, 10);
        }

        _pad = (_cfg.PaddingPx > 0 ? _cfg.PaddingPx : pad) * _scale;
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

    internal static Color ColorOf(string hex)
    {
        ColorText.TryParse(hex, out byte a, out byte r, out byte g, out byte b);
        return Color.FromArgb(a, r, g, b);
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
            var split = new Border
            {
                Height = Math.Max(1.5, 0.025 * fs),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)),
            };
            grid.Children.Add(split);
            if (owner._cfg.Style == ClockStyle.Tiles) split.Visibility = Visibility.Collapsed;
            Element = new Border
            {
                Background = owner._cfg.Style == ClockStyle.Tiles ? Ink(owner._cfg.BackgroundColor) : new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)),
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
            bool animate = _last.Length > 0 && _owner._cfg.Animation && _owner._cfg.Style != ClockStyle.Tiles;
            _last = value;
            _digits.Text = value;
            if (animate)
            {
                _scaleY.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.15, 1.0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            }
        }
    }
}
