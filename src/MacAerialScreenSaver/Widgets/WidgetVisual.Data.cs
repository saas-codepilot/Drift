using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MacAerialScreenSaver.Widgets;

// The additional clock styles and the widgets that show data. Everything shown comes from the PC clock, the time zone database,
// Windows itself or (weather only) Open-Meteo; when a value is not available the widget says so.
internal sealed partial class WidgetVisual
{
    private TextBlock Line(double factor, FontWeight? weight = null, double alpha = 1.0)
    {
        TextBlock t = Text(factor, weight);
        t.Opacity = alpha;
        return t;
    }

    private TextBlock Wrapped(double factor, double emWidth, FontWeight? weight = null, double alpha = 1.0)
    {
        TextBlock t = Line(factor, weight, alpha);
        t.TextWrapping = TextWrapping.Wrap;
        t.Width = Math.Max(20, _cfg.FontSize * _scale * emWidth * factor);
        return t;
    }

    private FrameworkElement BuildDateBig()
    {
        TextBlock day = Line(1.0);
        TextBlock month = Line(0.30);
        TextBlock weekday = Line(0.22, alpha: 0.8);
        day.HorizontalAlignment = month.HorizontalAlignment = weekday.HorizontalAlignment = Horizontal(_cfg.Alignment);
        var column = new StackPanel();
        column.Children.Add(day);
        column.Children.Add(month);
        if (_cfg.ShowWeekday) column.Children.Add(weekday);
        _update = now =>
        {
            day.Text = now.Day.ToString(CultureInfo.CurrentCulture);
            month.Text = now.ToString("MMMM yyyy", CultureInfo.CurrentCulture).ToUpperInvariant();
            weekday.Text = now.ToString("dddd", CultureInfo.CurrentCulture).ToUpperInvariant();
        };
        return column;
    }

    private FrameworkElement BuildStacked()
    {
        TextBlock hours = Line(1.0);
        TextBlock minutes = Line(1.0);
        TextBlock seconds = Line(0.35, alpha: 0.8);
        TextBlock suffix = Line(0.25, alpha: 0.8);
        TextBlock date = Line(0.2, alpha: 0.8);
        foreach (TextBlock t in new[] { hours, minutes, seconds, suffix, date }) t.HorizontalAlignment = Horizontal(_cfg.Alignment);
        hours.LineHeight = minutes.LineHeight = _cfg.FontSize * _scale * 0.95;
        hours.LineStackingStrategy = minutes.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        var column = new StackPanel();
        column.Children.Add(hours);
        column.Children.Add(minutes);
        if (_cfg.ShowSeconds) column.Children.Add(seconds);
        column.Children.Add(suffix);
        if (_cfg.ShowDate) column.Children.Add(date);
        _update = now =>
        {
            TimeParts p = ClockFormatter.Time(now, _cfg.Use24Hour, _cfg.ShowSeconds);
            hours.Text = p.Hours.PadLeft(2, '0');
            minutes.Text = p.Minutes;
            seconds.Text = p.Seconds;
            suffix.Text = p.Suffix;
            suffix.Visibility = p.Suffix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            date.Text = ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday);
        };
        return column;
    }

    private FrameworkElement BuildWords()
    {
        TextBlock words = Wrapped(1.0, 16);
        TextBlock date = Line(0.4, alpha: 0.8);
        date.HorizontalAlignment = Horizontal(_cfg.Alignment);
        var column = new StackPanel();
        column.Children.Add(words);
        if (_cfg.ShowDate) column.Children.Add(date);
        _update = now =>
        {
            words.Text = WordClock.Words(now);
            date.Text = ClockFormatter.Date(now, _cfg.DateFormat, _cfg.ShowWeekday);
        };
        return column;
    }

    private FrameworkElement BuildBinary()
    {
        int columns = _cfg.ShowSeconds ? 6 : 4;
        int[] bitsPerColumn = { 2, 4, 3, 4, 3, 4 };
        double d = Math.Max(4, _cfg.FontSize * _scale * 0.5);
        double gap = d * 0.35;
        Brush on = Ink(_cfg.TextColor);
        Brush off = Ink(_cfg.TextColor, 0.16);
        var dots = new Ellipse[columns, 4];
        var grid = new Canvas { Width = columns * (d + gap) - gap, Height = 4 * (d + gap) - gap };
        for (int c = 0; c < columns; c++)
        {
            for (int row = 0; row < 4; row++)
            {
                var dot = new Ellipse { Width = d, Height = d, Fill = off, Visibility = row >= 4 - bitsPerColumn[c] ? Visibility.Visible : Visibility.Hidden };
                Canvas.SetLeft(dot, c * (d + gap));
                Canvas.SetTop(dot, row * (d + gap));
                grid.Children.Add(dot);
                dots[c, row] = dot;
            }
        }

        _update = now =>
        {
            TimeParts p = ClockFormatter.Time(now, _cfg.Use24Hour, _cfg.ShowSeconds);
            string digits = p.Hours.PadLeft(2, '0') + p.Minutes + (_cfg.ShowSeconds ? p.Seconds : "");
            for (int c = 0; c < columns; c++)
            {
                int value = digits[c] - '0';
                for (int row = 0; row < 4; row++)
                {
                    bool set = (value & (8 >> row)) != 0;
                    dots[c, row].Fill = set ? on : off;
                }
            }
        };
        return grid;
    }

    private (City? City, double? Lat, double? Lon, string Label, TimeZoneInfo? Zone) Place()
    {
        City? city = WorldCities.Find(_cfg.PlaceKey);
        if (city is not null)
        {
            TimeZoneInfo? zone = null;
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(city.TimeZoneId);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // The PC does not know this zone; times then use the PC's own zone.
            }

            return (city, city.Latitude, city.Longitude, city.Label, zone);
        }

        if (_cfg.Latitude is { } lat && _cfg.Longitude is { } lon)
        {
            string label = string.IsNullOrWhiteSpace(_cfg.PlaceName) ? string.Create(CultureInfo.InvariantCulture, $"{lat:0.00}, {lon:0.00}") : _cfg.PlaceName;
            return (null, lat, lon, label, null);
        }

        return (null, null, null, "", null);
    }
}

internal static class TextBlockExtensions
{
    public static TextBlock With(this TextBlock t, string text)
    {
        t.Text = text;
        return t;
    }
}
