using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace MacAerialScreenSaver.Widgets;

// Weather: four layouts from the same Open-Meteo reading. The content is rebuilt only when a new reading arrives (every few minutes), not every second.
internal sealed partial class WidgetVisual
{
    private FrameworkElement BuildWeather()
    {
        (City? _, double? lat, double? lon, string label, TimeZoneInfo? _) = Place();
        var host = new StackPanel();
        WeatherState? shown = null;
        _update = now =>
        {
            WeatherState s = WeatherService.Get(lat, lon, DateTime.UtcNow, _cfg.RefreshMinutes);
            if (ReferenceEquals(s, shown)) return;
            shown = s;
            host.Children.Clear();
            host.Children.Add(WeatherContent(s, label));
        };
        return host;
    }

    private FrameworkElement WeatherContent(WeatherState s, string label)
    {
        if (s.Status != WeatherStatus.Ready || s.Reading is null)
        {
            return Notice(s.Status == WeatherStatus.Loading ? "Weather" : s.Status == WeatherStatus.NoPlace ? "Weather: no place" : "Weather unavailable", s.Message);
        }

        WeatherReading r = s.Reading;
        FrameworkElement body = _cfg.Variant switch
        {
            "compact" => WeatherCompact(r, label, s.Stale),
            "expanded" => WeatherExpanded(r, label, s.Stale),
            "tiles" => WeatherTiles(r, label, s.Stale),
            _ => WeatherStandard(r, label, s.Stale),
        };
        var column = new StackPanel();
        column.Children.Add(body);
        TextBlock credit = Line(0.18, alpha: 0.5);
        credit.Text = "Weather data by Open-Meteo.com" + (s.Stale ? "  ·  saved data" : "");
        credit.Margin = new Thickness(0, Unit * 0.12, 0, 0);
        column.Children.Add(credit);
        return column;
    }

    private string WindText(WeatherReading r) =>
        _cfg.Celsius ? r.WindKmh.ToString("0", CultureInfo.CurrentCulture) + " km/h" : (r.WindKmh * 0.621371).ToString("0", CultureInfo.CurrentCulture) + " mph";

    private string SunText(WeatherReading r) =>
        r.Sunrise is { } up && r.Sunset is { } down ? "↑ " + ClockFormatter.Time(up, _cfg.Use24Hour, false).Text + "   ↓ " + ClockFormatter.Time(down, _cfg.Use24Hour, false).Text : "";

    private FrameworkElement BigTemperature(WeatherReading r, double factor)
    {
        TextBlock icon = Symbol(WeatherCodes.Symbol(r.Code, r.IsDay), factor * 0.85, AccentInk());
        TextBlock temp = Line(factor);
        temp.Text = Degrees(r.TemperatureC, _cfg.Celsius);
        icon.Margin = new Thickness(0, 0, Unit * 0.2, 0);
        icon.VerticalAlignment = temp.VerticalAlignment = VerticalAlignment.Center;
        return Row(icon, temp);
    }

    private FrameworkElement WeatherStandard(WeatherReading r, string label, bool stale)
    {
        var column = new StackPanel();
        if (Show("place") && label.Length > 0) column.Children.Add(Line(0.38, alpha: 0.85).With(label));
        column.Children.Add(BigTemperature(r, 1.0));
        column.Children.Add(Line(0.4).With(WeatherCodes.Describe(r.Code) + (stale ? "  (old data)" : "")));
        var details = new List<string>();
        if (Show("feels") && r.HasFeelsLike) details.Add("Feels like " + Degrees(r.FeelsLikeC, _cfg.Celsius));
        if (Show("humidity")) details.Add("Humidity " + r.Humidity + " %");
        if (Show("wind") && r.HasWind) details.Add("Wind " + WindText(r));
        if (details.Count > 0) column.Children.Add(Line(0.3, alpha: 0.85).With(string.Join("  ·  ", details)));
        if (Show("sun") && SunText(r).Length > 0) column.Children.Add(Line(0.3, alpha: 0.85).With(SunText(r)));
        return column;
    }

    private FrameworkElement WeatherCompact(WeatherReading r, string label, bool stale)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Unit * 0.25, 0, 0, 0) };
        text.Children.Add(Line(0.34).With(WeatherCodes.Describe(r.Code) + (stale ? " (old)" : "")));
        if (Show("place") && label.Length > 0) text.Children.Add(Line(0.26, alpha: 0.75).With(label));
        return Row(BigTemperature(r, 0.9), text);
    }

    private FrameworkElement WeatherExpanded(WeatherReading r, string label, bool stale)
    {
        var column = new StackPanel();
        var head = new StackPanel();
        if (Show("place") && label.Length > 0) head.Children.Add(Line(0.34, alpha: 0.85).With(label));
        var now = Row(BigTemperature(r, 0.9));
        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Unit * 0.3, 0, 0, 0) };
        side.Children.Add(Line(0.34).With(WeatherCodes.Describe(r.Code) + (stale ? " (old)" : "")));
        if (Show("feels") && r.HasFeelsLike) side.Children.Add(Line(0.26, alpha: 0.8).With("Feels like " + Degrees(r.FeelsLikeC, _cfg.Celsius)));
        now.Children.Add(side);
        head.Children.Add(now);
        column.Children.Add(head);

        if (Show("hourly") && r.Hourly is { Count: > 1 } hours)
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Unit * 0.3, 0, 0) };
            for (int i = 0; i < hours.Count && strip.Children.Count < 7; i += 2)
            {
                HourlyPoint h = hours[i];
                var cell = new StackPanel { Width = Unit * 1.55 };
                TextBlock t = Line(0.24, alpha: 0.75).With(i == 0 ? "Now" : ClockFormatter.Time(h.Time, _cfg.Use24Hour, false).Text);
                TextBlock ic = Symbol(WeatherCodes.Symbol(h.Code, h.IsDay), 0.5, AccentInk());
                TextBlock tp = Line(0.3).With(Degrees(h.TempC, _cfg.Celsius));
                t.HorizontalAlignment = ic.HorizontalAlignment = tp.HorizontalAlignment = HorizontalAlignment.Center;
                cell.Children.Add(t);
                cell.Children.Add(ic);
                cell.Children.Add(tp);
                strip.Children.Add(cell);
            }

            column.Children.Add(Tile(strip, 0.12));
        }

        if (Show("daily") && r.Daily is { Count: > 0 } days)
        {
            var list = new StackPanel { Margin = new Thickness(0, Unit * 0.3, 0, 0) };
            foreach (DailyPoint d in days.Take(5))
            {
                TextBlock name = Line(0.3).With(d.Date.Date == DateTime.Today ? "Today" : d.Date.ToString("ddd", CultureInfo.CurrentCulture));
                name.Width = Unit * 1.7;
                TextBlock ic = Symbol(WeatherCodes.Symbol(d.Code, true), 0.42, AccentInk());
                ic.Width = Unit * 0.9;
                TextBlock range = Line(0.3).With(Degrees(d.MinC, _cfg.Celsius) + "  –  " + Degrees(d.MaxC, _cfg.Celsius));
                var row = Row(name, ic, range);
                if (d.RainChance is { } rain && rain >= 20) row.Children.Add(Line(0.24, alpha: 0.7).With("   " + rain + " %"));
                list.Children.Add(row);
            }

            column.Children.Add(list);
        }

        return column;
    }

    private FrameworkElement WeatherTiles(WeatherReading r, string label, bool stale)
    {
        var main = new StackPanel();
        if (Show("place") && label.Length > 0) main.Children.Add(Line(0.34, alpha: 0.85).With(label));
        main.Children.Add(BigTemperature(r, 0.95));
        main.Children.Add(Line(0.34).With(WeatherCodes.Describe(r.Code) + (stale ? " (old)" : "")));
        if (Show("feels") && r.HasFeelsLike) main.Children.Add(Line(0.26, alpha: 0.75).With("Feels like " + Degrees(r.FeelsLikeC, _cfg.Celsius)));

        var grid = new UniformGrid { Columns = 2 };
        void Stat(string name, string value)
        {
            var c = new StackPanel();
            c.Children.Add(Line(0.2, alpha: 0.65).With(name.ToUpperInvariant()));
            c.Children.Add(Line(0.42).With(value));
            Border tile = Tile(c, 0.2, 0.3);
            tile.Margin = new Thickness(Unit * 0.08);
            grid.Children.Add(tile);
        }

        if (Show("wind") && r.HasWind) Stat("Wind", WindText(r));
        if (Show("humidity")) Stat("Humidity", r.Humidity + " %");
        if (r.Daily is { Count: > 0 } d) Stat("High / Low", Degrees(d[0].MaxC, _cfg.Celsius) + " / " + Degrees(d[0].MinC, _cfg.Celsius));
        if (Show("sun") && SunText(r).Length > 0) Stat("Sun", SunText(r));

        var root = new StackPanel { Orientation = Orientation.Horizontal };
        Border big = Tile(main, 0.4, 0.5);
        big.Margin = new Thickness(0, 0, Unit * 0.12, 0);
        root.Children.Add(big);
        if (grid.Children.Count > 0) root.Children.Add(grid);
        return root;
    }
}
