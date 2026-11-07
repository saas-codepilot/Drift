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

    private FrameworkElement BuildWorldClock()
    {
        List<City> cities = _cfg.Cities.Select(WorldCities.Find).Where(c => c is not null).Select(c => c!).ToList();
        var column = new StackPanel();
        if (cities.Count == 0)
        {
            column.Children.Add(Line(0.6, alpha: 0.8).With("Pick cities in the widget settings"));
            return column;
        }

        var times = new List<(City City, TextBlock Time, TextBlock Day)>();
        foreach (City city in cities)
        {
            TextBlock name = Line(_cfg.Compact ? 0.62 : 0.5, alpha: _cfg.Compact ? 0.9 : 0.75);
            TextBlock time = Line(_cfg.Compact ? 1.0 : 1.3);
            TextBlock day = Line(0.45, alpha: 0.7);
            name.Text = city.Label;
            if (_cfg.Compact)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 3 * _scale) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_cfg.FontSize * _scale * 4.2) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                name.VerticalAlignment = VerticalAlignment.Center;
                time.VerticalAlignment = VerticalAlignment.Center;
                day.VerticalAlignment = VerticalAlignment.Center;
                day.Margin = new Thickness(10 * _scale, 0, 0, 0);
                Grid.SetColumn(time, 1);
                Grid.SetColumn(day, 2);
                row.Children.Add(name);
                row.Children.Add(time);
                row.Children.Add(day);
                column.Children.Add(row);
            }
            else
            {
                var card = new StackPanel { Margin = new Thickness(0, 0, 0, 10 * _scale) };
                card.Children.Add(name);
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                time.VerticalAlignment = VerticalAlignment.Bottom;
                day.VerticalAlignment = VerticalAlignment.Bottom;
                day.Margin = new Thickness(10 * _scale, 0, 0, 6 * _scale);
                line.Children.Add(time);
                line.Children.Add(day);
                card.Children.Add(line);
                column.Children.Add(card);
            }

            times.Add((city, time, day));
        }

        _update = now =>
        {
            DateTime utc = now.ToUniversalTime();
            foreach ((City city, TextBlock time, TextBlock day) in times)
            {
                DateTime? local = WorldCities.LocalTime(city, utc);
                if (local is null)
                {
                    time.Text = "unavailable";
                    day.Text = "";
                    continue;
                }

                time.Text = ClockFormatter.Time(local.Value, _cfg.Use24Hour, _cfg.ShowSeconds).Text;
                int diff = (local.Value.Date - now.Date).Days;
                day.Text = _cfg.ShowWeekday ? local.Value.ToString("ddd", CultureInfo.CurrentCulture) + (diff == 0 ? "" : diff > 0 ? " (+1)" : " (-1)") : "";
            }
        };
        return column;
    }

    private FrameworkElement BuildCountdown()
    {
        TextBlock title = Line(0.5, alpha: 0.85);
        TextBlock value = Line(1.0);
        TextBlock note = Line(0.4, alpha: 0.7);
        title.HorizontalAlignment = value.HorizontalAlignment = note.HorizontalAlignment = Horizontal(_cfg.Alignment);
        var column = new StackPanel();
        column.Children.Add(title);
        column.Children.Add(value);
        column.Children.Add(note);
        _update = now =>
        {
            title.Text = string.IsNullOrWhiteSpace(_cfg.CountdownTitle) ? "Countdown" : _cfg.CountdownTitle;
            if (!CountdownMath.TryParse(_cfg.CountdownTarget, out DateTime target))
            {
                value.Text = "No date set";
                note.Text = "Enter a date in the widget settings";
                return;
            }

            (int d, int h, int m, bool passed) = CountdownMath.Remaining(target, now);
            value.Text = $"{d} d  {h:00} h  {m:00} min";
            note.Text = passed ? "since " + target.ToString("d MMM yyyy HH:mm", CultureInfo.CurrentCulture) : "until " + target.ToString("d MMM yyyy HH:mm", CultureInfo.CurrentCulture);
        };
        return column;
    }

    private FrameworkElement BuildQuote()
    {
        TextBlock text = Wrapped(1.0, 14);
        TextBlock author = Line(0.6, alpha: 0.75);
        author.HorizontalAlignment = Horizontal(_cfg.Alignment);
        author.Margin = new Thickness(0, 6 * _scale, 0, 0);
        var column = new StackPanel();
        column.Children.Add(text);
        column.Children.Add(author);
        List<QuoteBook.Quote> quotes = QuoteBook.Active(_cfg.UseBuiltInQuotes, _cfg.CustomQuotes);
        _update = now =>
        {
            QuoteBook.Quote? q = QuoteBook.Pick(quotes, now, _cfg.RotateMinutes);
            if (q is null) return;
            string quoted = "“" + q.Value.Text + "”";
            if (text.Text != quoted) text.Text = quoted;
            string by = q.Value.Author.Length > 0 ? "— " + q.Value.Author : "";
            if (author.Text != by) author.Text = by;
            author.Visibility = by.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        return column;
    }

    private FrameworkElement BuildSunrise()
    {
        TextBlock place = Line(0.7, alpha: 0.85);
        TextBlock rise = Line(1.0);
        TextBlock set = Line(1.0);
        TextBlock golden = Line(0.7, alpha: 0.85);
        TextBlock left = Line(0.7, alpha: 0.85);
        var column = new StackPanel();
        foreach (TextBlock t in new[] { place, rise, set, golden, left }) column.Children.Add(t);
        (City? city, double? lat, double? lon, string label, TimeZoneInfo? zone) = Place();
        DateTime lastDay = DateTime.MinValue;
        SolarTimes.Result times = default;
        _update = now =>
        {
            if (lat is null || lon is null)
            {
                place.Text = "No place chosen";
                rise.Text = "Choose a city in the widget settings";
                set.Text = golden.Text = left.Text = "";
                return;
            }

            DateTime utc = now.ToUniversalTime();
            DateTime placeNow = zone is null ? now : TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
            if (lastDay != placeNow.Date)
            {
                // The sun events of the place's own calendar day.
                times = SolarTimes.Compute(new DateTime(placeNow.Year, placeNow.Month, placeNow.Day, 12, 0, 0, DateTimeKind.Utc).AddHours(-(lon.Value / 15.0)), lat.Value, lon.Value);
                lastDay = placeNow.Date;
            }

            string Show(DateTime? t) => t is null ? "--:--" : ClockFormatter.Time(zone is null ? t.Value.ToLocalTime() : TimeZoneInfo.ConvertTimeFromUtc(t.Value, zone), _cfg.Use24Hour, false).Text;
            place.Text = label;
            rise.Text = "↑ Sunrise  " + Show(times.Sunrise);
            set.Text = "↓ Sunset  " + Show(times.Sunset);
            golden.Text = "Golden hour  " + Show(times.EveningGoldenStart);
            left.Text = DaylightText.Remaining(utc, times);
        };
        return column;
    }

    private FrameworkElement BuildSystemMonitor()
    {
        var cpu = Line(1.0);
        var mem = Line(1.0);
        var bat = Line(1.0);
        var net = Line(1.0);
        var column = new StackPanel();
        foreach (TextBlock t in new[] { cpu, mem, bat, net }) column.Children.Add(t);
        _update = now =>
        {
            SystemReading r = SystemStats.Current();
            cpu.Text = "CPU      " + (r.CpuPercent is { } c ? c.ToString("0", CultureInfo.CurrentCulture) + " %" : "measuring...");
            mem.Text = "Memory   " + (r.MemoryPercent is { } m ? m.ToString("0", CultureInfo.CurrentCulture) + " %  (" + (r.MemoryUsedGb ?? 0).ToString("0.0", CultureInfo.CurrentCulture) + " / " + (r.MemoryTotalGb ?? 0).ToString("0.0", CultureInfo.CurrentCulture) + " GB)" : "unavailable");
            bat.Text = "Battery  " + (r.NoBattery ? "no battery" : r.BatteryPercent is { } b ? b + " %" + (r.OnAc == true ? "  (plugged in)" : r.OnAc == false ? "  (on battery)" : "") : "unavailable");
            net.Text = "Network  " + r.Network;
        };
        return column;
    }

    private FrameworkElement BuildWeather()
    {
        TextBlock big = Line(1.0);
        TextBlock condition = Line(0.4);
        TextBlock humidity = Line(0.32, alpha: 0.85);
        TextBlock place = Line(0.32, alpha: 0.85);
        TextBlock sun = Line(0.32, alpha: 0.85);
        TextBlock credit = Line(0.2, alpha: 0.55);
        credit.Text = "Weather data by Open-Meteo.com";
        foreach (TextBlock t in new[] { big, condition, humidity, place, sun, credit }) t.HorizontalAlignment = Horizontal(_cfg.Alignment);
        var column = new StackPanel();
        foreach (TextBlock t in new[] { big, condition, humidity, place, sun, credit }) column.Children.Add(t);
        (City? _, double? lat, double? lon, string label, TimeZoneInfo? _) = Place();
        _update = now =>
        {
            WeatherState s = WeatherService.Get(lat, lon, DateTime.UtcNow);
            place.Text = label;
            if (s.Status != WeatherStatus.Ready || s.Reading is null)
            {
                big.Text = s.Status == WeatherStatus.Loading ? "..." : "--";
                condition.Text = s.Message;
                condition.TextWrapping = TextWrapping.Wrap;
                condition.Width = Math.Max(20, _cfg.FontSize * _scale * 6);
                humidity.Text = sun.Text = "";
                return;
            }

            WeatherReading r = s.Reading;
            double temp = _cfg.Celsius ? r.TemperatureC : WeatherParser.ToFahrenheit(r.TemperatureC);
            big.Text = WeatherCodes.Symbol(r.Code, r.IsDay) + " " + temp.ToString("0", CultureInfo.CurrentCulture) + (_cfg.Celsius ? "°C" : "°F");
            condition.Text = WeatherCodes.Describe(r.Code) + (s.Stale ? "  (old data)" : "");
            humidity.Text = "Humidity " + r.Humidity + " %";
            sun.Text = r.Sunrise is { } up && r.Sunset is { } down
                ? "↑ " + ClockFormatter.Time(up, _cfg.Use24Hour, false).Text + "   ↓ " + ClockFormatter.Time(down, _cfg.Use24Hour, false).Text
                : "";
        };
        return column;
    }

    private FrameworkElement BuildCalendar()
    {
        TextBlock title = Line(1.15, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var days = new Grid { Margin = new Thickness(0, 6 * _scale, 0, 0) };
        for (int i = 0; i < 7; i++) days.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_cfg.FontSize * _scale * 1.9) });
        var column = new StackPanel();
        column.Children.Add(title);
        column.Children.Add(days);
        DateTime built = DateTime.MinValue;
        _update = now =>
        {
            if (built == now.Date) return;
            built = now.Date;
            title.Text = now.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            days.Children.Clear();
            days.RowDefinitions.Clear();
            DayOfWeek first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            for (int c = 0; c < 7; c++)
            {
                DayOfWeek dow = (DayOfWeek)(((int)first + c) % 7);
                TextBlock h = Line(0.7, alpha: 0.65);
                h.Text = CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(dow);
                h.HorizontalAlignment = HorizontalAlignment.Center;
                Grid.SetColumn(h, c);
                days.Children.Add(h);
            }

            days.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var firstOfMonth = new DateTime(now.Year, now.Month, 1);
            int offset = ((int)firstOfMonth.DayOfWeek - (int)first + 7) % 7;
            int count = DateTime.DaysInMonth(now.Year, now.Month);
            for (int day = 1; day <= count; day++)
            {
                int cell = offset + day - 1;
                int row = 1 + cell / 7;
                while (days.RowDefinitions.Count <= row) days.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock t = Line(0.8);
                t.Text = day.ToString(CultureInfo.CurrentCulture);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Margin = new Thickness(0, 2 * _scale, 0, 2 * _scale);
                UIElement shown = t;
                if (day == now.Day)
                {
                    t.Foreground = Brushes.Black;
                    t.FontWeight = FontWeights.Bold;
                    shown = new Border { Background = Ink(_cfg.TextColor), CornerRadius = new CornerRadius(_cfg.FontSize * _scale * 0.6), Padding = new Thickness(_cfg.FontSize * _scale * 0.2, 0, _cfg.FontSize * _scale * 0.2, 0), HorizontalAlignment = HorizontalAlignment.Center, Child = t };
                }

                Grid.SetColumn(shown, cell % 7);
                Grid.SetRow(shown, row);
                days.Children.Add(shown);
            }
        };
        return column;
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
