using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MacAerialScreenSaver.Widgets;

// World clock, sunrise and sunset, countdown and anniversary, quotes, stopwatch and focus timer.
internal sealed partial class WidgetVisual
{
    // ---------------------------------------------------------------- world clock

    private FrameworkElement BuildWorldClock()
    {
        List<WorldClockMath.Place> places = WorldClockMath.Places(_cfg);
        if (places.Count == 0) return Notice("World clock", "Pick cities in the widget settings");
        var updaters = new List<Action<DateTime>>();
        FrameworkElement root;
        if (Variant("cards"))
        {
            var grid = new UniformGrid { Columns = Math.Min(2, places.Count) };
            foreach (WorldClockMath.Place p in places) grid.Children.Add(WorldCard(p, updaters));
            root = grid;
        }
        else
        {
            var column = new StackPanel();
            foreach (WorldClockMath.Place p in places) column.Children.Add(Variant("timeline") ? WorldTimeline(p, updaters) : WorldRow(p, updaters));
            root = column;
        }

        _update = now =>
        {
            foreach (Action<DateTime> u in updaters) u(now);
        };
        return root;
    }

    private (DateTime Local, TimeSpan Offset, bool Day)? Moment(WorldClockMath.Place p, TimeZoneInfo? zone, DateTime now)
    {
        if (zone is null) return null;
        DateTime utc = now.ToUniversalTime();
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        return (local, zone.GetUtcOffset(utc), WorldClockMath.IsDay(p, utc, local));
    }

    private string DayText(DateTime local, TimeSpan offset, DateTime now)
    {
        var parts = new List<string>();
        if (Show("day"))
        {
            int diff = (local.Date - now.Date).Days;
            parts.Add(local.ToString("ddd", CultureInfo.CurrentCulture) + (diff == 0 ? "" : diff > 0 ? " (+1)" : " (-1)"));
        }

        if (Show("offset")) parts.Add(WorldClockMath.OffsetText(offset));
        return string.Join("  ·  ", parts);
    }

    private FrameworkElement WorldRow(WorldClockMath.Place p, List<Action<DateTime>> updaters)
    {
        TimeZoneInfo? zone = WorldClockMath.Zone(p.ZoneId);
        TextBlock mark = Symbol("☀", 0.55, AccentInk());
        mark.Width = Unit * 0.75;
        mark.Visibility = Show("daynight") ? Visibility.Visible : Visibility.Collapsed;
        TextBlock name = Line(0.62, alpha: 0.9).With(p.Label);
        name.Width = Unit * 3.6;
        TextBlock time = Line(1.0);
        TextBlock extra = Line(0.4, alpha: 0.7);
        extra.Margin = new Thickness(Unit * 0.3, 0, 0, 0);
        foreach (TextBlock t in new[] { mark, name, time, extra }) t.VerticalAlignment = VerticalAlignment.Center;
        updaters.Add(now =>
        {
            if (Moment(p, zone, now) is not { } m)
            {
                time.Text = "unavailable";
                extra.Text = "";
                return;
            }

            mark.Text = m.Day ? "☀" : "☾";
            time.Text = ClockFormatter.Time(m.Local, _cfg.Use24Hour, _cfg.ShowSeconds).Text;
            extra.Text = DayText(m.Local, m.Offset, now);
        });
        var row = Row(mark, name, time, extra);
        row.Margin = new Thickness(0, 0, 0, Unit * 0.1);
        return row;
    }

    private FrameworkElement WorldCard(WorldClockMath.Place p, List<Action<DateTime>> updaters)
    {
        TimeZoneInfo? zone = WorldClockMath.Zone(p.ZoneId);
        TextBlock name = Line(0.42, alpha: 0.9).With(p.Label);
        TextBlock mark = Symbol("☀", 0.5, AccentInk());
        mark.Visibility = Show("daynight") ? Visibility.Visible : Visibility.Collapsed;
        mark.HorizontalAlignment = HorizontalAlignment.Right;
        TextBlock time = Line(1.15);
        TextBlock extra = Line(0.3, alpha: 0.7);
        var head = new Grid();
        head.Children.Add(name);
        head.Children.Add(mark);
        head.MinWidth = Unit * 4.2;
        var column = new StackPanel();
        column.Children.Add(head);
        column.Children.Add(time);
        column.Children.Add(extra);
        updaters.Add(now =>
        {
            if (Moment(p, zone, now) is not { } m)
            {
                time.Text = "unavailable";
                return;
            }

            mark.Text = m.Day ? "☀" : "☾";
            time.Text = ClockFormatter.Time(m.Local, _cfg.Use24Hour, _cfg.ShowSeconds).Text;
            extra.Text = DayText(m.Local, m.Offset, now);
        });
        Border card = Tile(column, 0.3, 0.45);
        card.Margin = new Thickness(Unit * 0.06);
        return card;
    }

    private FrameworkElement WorldTimeline(WorldClockMath.Place p, List<Action<DateTime>> updaters)
    {
        TimeZoneInfo? zone = WorldClockMath.Zone(p.ZoneId);
        double width = Unit * 7.2, height = Unit * 0.3;
        TextBlock name = Line(0.5, alpha: 0.9).With(p.Label);
        TextBlock time = Line(0.6);
        TextBlock extra = Line(0.3, alpha: 0.7);
        name.VerticalAlignment = time.VerticalAlignment = extra.VerticalAlignment = VerticalAlignment.Bottom;
        time.Margin = new Thickness(Unit * 0.3, 0, 0, 0);
        extra.Margin = new Thickness(Unit * 0.3, 0, 0, Unit * 0.04);
        var cells = new Rectangle[24];
        var bar = new Canvas { Width = width, Height = height, ClipToBounds = true };
        for (int h = 0; h < 24; h++)
        {
            cells[h] = new Rectangle { Width = width / 24 + 0.5, Height = height, Fill = Ink("#FFFFFF", 0.12) };
            Canvas.SetLeft(cells[h], h * width / 24);
            bar.Children.Add(cells[h]);
        }

        var marker = new Rectangle { Width = Math.Max(2, Unit * 0.06), Height = height + Unit * 0.12, Fill = Ink("#FFFFFF"), RadiusX = 1, RadiusY = 1 };
        Canvas.SetTop(marker, -Unit * 0.06);
        bar.Children.Add(marker);
        Brush dayBrush = AccentInk(0.55), nightBrush = Ink("#FFFFFF", 0.12);
        DateTime shownHour = DateTime.MinValue;
        updaters.Add(now =>
        {
            if (Moment(p, zone, now) is not { } m)
            {
                time.Text = "unavailable";
                return;
            }

            time.Text = ClockFormatter.Time(m.Local, _cfg.Use24Hour, false).Text;
            extra.Text = DayText(m.Local, m.Offset, now);
            Canvas.SetLeft(marker, WorldClockMath.DayFraction(m.Local) * width - marker.Width / 2);
            DateTime hour = new(m.Local.Year, m.Local.Month, m.Local.Day, m.Local.Hour, 0, 0);
            if (hour == shownHour) return;
            shownHour = hour;
            for (int h = 0; h < 24; h++)
            {
                DateTime cellLocal = m.Local.Date.AddHours(h + 0.5);
                DateTime cellUtc;
                try
                {
                    cellUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(cellLocal, DateTimeKind.Unspecified), zone!);
                }
                catch (ArgumentException)
                {
                    cellUtc = cellLocal - zone!.GetUtcOffset(cellLocal); // a time that does not exist (clocks jump forward)
                }

                cells[h].Fill = WorldClockMath.IsDay(p, cellUtc, cellLocal) ? dayBrush : nightBrush;
            }
        });
        var column = new StackPanel { Margin = new Thickness(0, 0, 0, Unit * 0.3) };
        column.Children.Add(Row(name, time, extra));
        column.Children.Add(bar);
        return column;
    }

    // ---------------------------------------------------------------- sunrise and sunset

    private FrameworkElement BuildSunrise()
    {
        (City? _, double? lat, double? lon, string label, TimeZoneInfo? zone) = Place();
        if (lat is null || lon is null) return Notice("Sunrise and sunset", "Choose a city in the widget settings");
        DateTime lastDay = DateTime.MinValue;
        SolarTimes.Result times = default;
        string Show2(DateTime? t) => t is null ? "--:--" : ClockFormatter.Time(zone is null ? t.Value.ToLocalTime() : TimeZoneInfo.ConvertTimeFromUtc(t.Value, zone), _cfg.Use24Hour, false).Text;
        void Refresh(DateTime now)
        {
            DateTime utc = now.ToUniversalTime();
            DateTime placeNow = zone is null ? now : TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
            if (lastDay == placeNow.Date) return;
            // The sun events of the place's own calendar day.
            times = SolarTimes.Compute(new DateTime(placeNow.Year, placeNow.Month, placeNow.Day, 12, 0, 0, DateTimeKind.Utc).AddHours(-(lon.Value / 15.0)), lat.Value, lon.Value);
            lastDay = placeNow.Date;
        }

        string Daylight() => times.Sunrise is { } up && times.Sunset is { } down ? DaylightText.Span(down - up) : times.PolarDay ? "24 h" : "0 min";

        if (Variant("arc"))
        {
            double w = Unit * 5.6, h = Unit * 2.4;
            var canvas = new Canvas { Width = w, Height = h };
            double cx = w / 2, cy = h - Unit * 0.1, rx = w / 2 - Unit * 0.2, ry = h - Unit * 0.5;
            var figure = new PathFigure { StartPoint = new Point(cx - rx, cy) };
            figure.Segments.Add(new ArcSegment(new Point(cx + rx, cy), new Size(rx, ry), 0, false, SweepDirection.Clockwise, true));
            canvas.Children.Add(new Path { Data = new PathGeometry(new[] { figure }), Stroke = Ink("#FFFFFF", 0.35), StrokeThickness = Math.Max(1.5, Unit * 0.05), StrokeDashArray = new DoubleCollection { 3, 3 } });
            canvas.Children.Add(new Line { X1 = Unit * 0.1, X2 = w - Unit * 0.1, Y1 = cy, Y2 = cy, Stroke = Ink("#FFFFFF", 0.3), StrokeThickness = Math.Max(1, Unit * 0.03) });
            double sunSize = Unit * 0.55;
            var sun = new Ellipse { Width = sunSize, Height = sunSize, Fill = AccentInk() };
            canvas.Children.Add(sun);
            TextBlock rise = Line(0.4), set = Line(0.4), middle = Line(0.3, alpha: 0.85), place = Line(0.34, alpha: 0.85);
            set.HorizontalAlignment = HorizontalAlignment.Right;
            middle.HorizontalAlignment = HorizontalAlignment.Center;
            var ends = new Grid { Width = w };
            ends.Children.Add(rise);
            ends.Children.Add(set);
            ends.Children.Add(middle);
            var column = new StackPanel();
            if (Show("place") && label.Length > 0) column.Children.Add(place.With(label));
            column.Children.Add(canvas);
            column.Children.Add(ends);
            _update = now =>
            {
                Refresh(now);
                DateTime utc = now.ToUniversalTime();
                double f = times.Sunrise is { } up && times.Sunset is { } down && down > up ? Math.Clamp((utc - up).TotalSeconds / (down - up).TotalSeconds, 0, 1) : times.PolarDay ? 0.5 : 0;
                bool above = times.Sunrise is { } u2 && times.Sunset is { } d2 ? utc >= u2 && utc <= d2 : times.PolarDay;
                Canvas.SetLeft(sun, cx - rx * Math.Cos(Math.PI * f) - sunSize / 2);
                Canvas.SetTop(sun, cy - ry * Math.Sin(Math.PI * f) - sunSize / 2);
                sun.Opacity = above ? 1 : 0.35;
                rise.Text = "↑ " + Show2(times.Sunrise);
                set.Text = "↓ " + Show2(times.Sunset);
                middle.Text = Show("daylight") ? DaylightText.Remaining(utc, times) : "";
            };
            return column;
        }

        if (Variant("minimal"))
        {
            TextBlock rise = Line(1.0), set = Line(1.0);
            var column = new StackPanel();
            column.Children.Add(rise);
            column.Children.Add(set);
            _update = now =>
            {
                Refresh(now);
                rise.Text = "↑  " + Show2(times.Sunrise);
                set.Text = "↓  " + Show2(times.Sunset);
            };
            return column;
        }

        {
            TextBlock place = Line(0.7, alpha: 0.85), rise = Line(1.0), set = Line(1.0), golden = Line(0.6, alpha: 0.85), length = Line(0.6, alpha: 0.85), left = Line(0.6, alpha: 0.85);
            var column = new StackPanel();
            if (Show("place")) column.Children.Add(place);
            column.Children.Add(rise);
            column.Children.Add(set);
            if (Show("golden")) column.Children.Add(golden);
            if (Show("daylight"))
            {
                column.Children.Add(length);
                column.Children.Add(left);
            }

            _update = now =>
            {
                Refresh(now);
                place.Text = label;
                rise.Text = "↑ Sunrise  " + Show2(times.Sunrise);
                set.Text = "↓ Sunset  " + Show2(times.Sunset);
                golden.Text = "Golden hour  " + Show2(times.EveningGoldenStart) + (times.MorningGoldenEnd is null ? "" : "   (morning until " + Show2(times.MorningGoldenEnd) + ")");
                length.Text = "Daylight  " + Daylight();
                left.Text = DaylightText.Remaining(now.ToUniversalTime(), times);
            };
            return column;
        }
    }

    // ---------------------------------------------------------------- countdown and anniversary

    private FrameworkElement BuildCountdown()
    {
        TextBlock title = Line(0.5, alpha: 0.85), value = Line(1.0), note = Line(0.4, alpha: 0.7);
        bool anniversary = Variant("anniversary"), big = Variant("days");
        if (big) value.FontSize = Unit * 2.2;
        title.HorizontalAlignment = value.HorizontalAlignment = note.HorizontalAlignment = Horizontal(_cfg.Alignment);
        var column = new StackPanel();
        if (Show("title")) column.Children.Add(title);
        column.Children.Add(value);
        column.Children.Add(note);
        _update = now =>
        {
            title.Text = string.IsNullOrWhiteSpace(_cfg.CountdownTitle) ? (anniversary ? "Anniversary" : "Countdown") : _cfg.CountdownTitle;
            if (!CountdownMath.TryParse(_cfg.CountdownTarget, out DateTime target))
            {
                value.Text = "No date set";
                note.Text = "Enter a date in the widget settings";
                return;
            }

            if (anniversary)
            {
                if (target.Date > now.Date)
                {
                    value.Text = (target.Date - now.Date).Days + " days";
                    note.Text = "until " + target.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
                    return;
                }

                int years = AnniversaryMath.YearsCompleted(target, now);
                int days = AnniversaryMath.DaysUntilNext(target, now);
                value.Text = years == 1 ? "1 year" : years + " years";
                note.Text = days == 0 ? "Today is the day!" : $"next in {days} day{(days == 1 ? "" : "s")} ({AnniversaryMath.Next(target, now).ToString("d MMM", CultureInfo.CurrentCulture)})";
                return;
            }

            (int d, int h, int m, bool passed) = CountdownMath.Remaining(target, now);
            string when = target.ToString("d MMM yyyy HH:mm", CultureInfo.CurrentCulture);
            if (big)
            {
                value.Text = d.ToString(CultureInfo.CurrentCulture);
                note.Text = (d == 1 ? "day " : "days ") + (passed ? "since " : "until ") + when;
                return;
            }

            value.Text = $"{d} d  {h:00} h  {m:00} min";
            note.Text = (passed ? "since " : "until ") + when;
        };
        return column;
    }

    // ---------------------------------------------------------------- quotes

    private FrameworkElement BuildQuote()
    {
        TextBlock text = Wrapped(1.0, 14);
        TextBlock author = Line(0.6, alpha: 0.75);
        author.HorizontalAlignment = Horizontal(_cfg.Alignment);
        author.Margin = new Thickness(0, 6 * _scale, 0, 0);
        var column = new StackPanel();
        if (Variant("large"))
        {
            TextBlock mark = Line(2.4).With("“");
            mark.Foreground = AccentInk();
            mark.Margin = new Thickness(0, -Unit * 0.5, 0, -Unit * 0.6);
            column.Children.Add(mark);
        }

        column.Children.Add(text);
        if (Show("author")) column.Children.Add(author);
        List<QuoteBook.Quote> quotes = QuoteBook.Active(_cfg.UseBuiltInQuotes, _cfg.CustomQuotes);
        bool large = Variant("large");
        _update = now =>
        {
            QuoteBook.Quote? q = QuoteBook.Pick(quotes, now, _cfg.RotateMinutes);
            if (q is null) return;
            string shown = large ? q.Value.Text : "“" + q.Value.Text + "”";
            if (text.Text != shown) text.Text = shown;
            string by = q.Value.Author.Length > 0 ? "— " + q.Value.Author : "";
            if (author.Text != by) author.Text = by;
            author.Visibility = by.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        return column;
    }

    // ---------------------------------------------------------------- stopwatch and focus timer

    private FrameworkElement BuildStopwatch()
    {
        TextBlock label = Line(0.3, alpha: 0.7).With("STOPWATCH");
        TextBlock time = Line(1.0);
        TextBlock state = Line(0.3, alpha: 0.75);
        var column = new StackPanel();
        if (!Variant("minimal")) column.Children.Add(label);
        column.Children.Add(time);
        if (!Variant("minimal")) column.Children.Add(state);
        _update = now =>
        {
            DateTime utc = DateTime.UtcNow;
            double e = TimerMath.Elapsed(_cfg, utc);
            time.Text = TimerMath.Format(e);
            state.Text = TimerMath.IsRunning(_cfg) ? "Running" : e > 0 ? "Paused" : "Ready. Start it in the Widget Studio";
        };
        return column;
    }

    private FrameworkElement BuildFocusTimer()
    {
        TextBlock label = Line(0.3, alpha: 0.7);
        TextBlock time = Line(Variant("ring") ? 0.7 : 1.2);
        TextBlock state = Line(0.3, alpha: 0.75);
        time.HorizontalAlignment = HorizontalAlignment.Center;
        var column = new StackPanel();
        Ring? ring = null;
        (Grid Root, Border Fill, double Width) bar = default;
        if (Variant("ring"))
        {
            ring = new Ring(Unit * 3.2, Unit * 0.22, Ink("#FFFFFF", 0.18), AccentInk());
            var disc = new Grid { Width = Unit * 3.2, Height = Unit * 3.2 };
            disc.Children.Add(ring);
            time.VerticalAlignment = VerticalAlignment.Center;
            disc.Children.Add(time);
            label.HorizontalAlignment = state.HorizontalAlignment = HorizontalAlignment.Center;
            column.Children.Add(disc);
            column.Children.Add(state);
        }
        else
        {
            bar = Bar(Unit * 5, Math.Max(3, Unit * 0.12));
            bar.Root.HorizontalAlignment = HorizontalAlignment.Left;
            time.HorizontalAlignment = HorizontalAlignment.Left;
            column.Children.Add(label);
            column.Children.Add(time);
            column.Children.Add(bar.Root);
            column.Children.Add(state);
        }

        _update = now =>
        {
            DateTime utc = DateTime.UtcNow;
            double total = _cfg.FocusMinutes * 60.0;
            double elapsed = TimerMath.Elapsed(_cfg, utc);
            bool done = elapsed >= total;
            time.Text = done ? "Done" : TimerMath.Format(TimerMath.Remaining(_cfg, utc));
            label.Text = "FOCUS  ·  " + _cfg.FocusMinutes + " MIN";
            state.Text = done ? "Focus complete" : TimerMath.IsRunning(_cfg) ? "Focus" : elapsed > 0 ? "Paused" : "Ready. Start it in the Widget Studio";
            double f = total > 0 ? Math.Clamp(elapsed / total, 0, 1) : 0;
            ring?.Set(1 - f);
            if (bar.Fill is not null) SetBar(bar, f);
        };
        return column;
    }
}
