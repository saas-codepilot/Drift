using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MacAerialScreenSaver.Widgets;

// Calendar: month grid, week strip, agenda and next-event layouts. Events come from the user's own .ics file or calendar link;
// without one the widget says so and still shows the dates.
internal sealed partial class WidgetVisual
{
    private FrameworkElement BuildCalendar()
    {
        var host = new StackPanel();
        DateTime builtDay = DateTime.MinValue;
        CalendarState? builtState = null;
        int builtMinute = -1;
        _update = now =>
        {
            CalendarState state = CalendarService.Get(_cfg.CalendarSource, now, _cfg.RefreshMinutes);
            // The "time left" text changes by the minute; everything else only when the day or the events change.
            bool minuteChanged = Variant("next") && now.Minute != builtMinute;
            if (builtDay == now.Date && ReferenceEquals(state, builtState) && !minuteChanged) return;
            builtDay = now.Date;
            builtState = state;
            builtMinute = now.Minute;
            host.Children.Clear();
            host.Children.Add(_cfg.Variant switch
            {
                "week" => CalendarWeek(now, state),
                "agenda" => CalendarAgenda(now, state),
                "next" => CalendarNext(now, state),
                _ => CalendarMonth(now, state),
            });
        };
        return host;
    }

    private string StateNote(CalendarState s) => s.Status switch
    {
        CalendarStatus.NotConnected => "No calendar connected",
        CalendarStatus.Loading => "Loading events...",
        CalendarStatus.Error => s.Message,
        _ => s.Stale ? "Showing saved events (" + s.Message + ")" : "",
    };

    private static HashSet<DateTime> EventDays(CalendarState s)
    {
        var days = new HashSet<DateTime>();
        foreach (CalendarEvent e in s.Events)
        {
            DateTime last = e.AllDay ? e.End.AddDays(-1) : e.End.Date;
            if (last < e.Start.Date) last = e.Start.Date;
            for (DateTime d = e.Start.Date; d <= last && (d - e.Start.Date).TotalDays < 60; d = d.AddDays(1)) days.Add(d);
        }

        return days;
    }

    private FrameworkElement DayCell(DateTime day, DateTime today, bool hasEvents, double factor)
    {
        TextBlock t = Line(factor);
        t.Text = day.Day.ToString(CultureInfo.CurrentCulture);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        FrameworkElement number = t;
        if (day.Date == today.Date)
        {
            t.Foreground = Brushes.Black;
            t.FontWeight = FontWeights.Bold;
            number = new Border { Background = AccentInk(), CornerRadius = new CornerRadius(Unit * 0.6), Padding = new Thickness(Unit * 0.22, 0, Unit * 0.22, 0), HorizontalAlignment = HorizontalAlignment.Center, Child = t };
        }

        var cell = new StackPanel();
        cell.Children.Add(number);
        var dot = new Ellipse { Width = Math.Max(3, Unit * 0.14), Height = Math.Max(3, Unit * 0.14), Fill = hasEvents ? AccentInk() : Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
        cell.Children.Add(dot);
        return cell;
    }

    private FrameworkElement CalendarMonth(DateTime now, CalendarState state)
    {
        var column = new StackPanel();
        if (Show("title"))
        {
            TextBlock title = Line(1.15, FontWeights.SemiBold);
            title.Text = now.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            column.Children.Add(title);
        }

        var grid = new Grid { Margin = new Thickness(0, 6 * _scale, 0, 0) };
        for (int i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Unit * 1.9) });
        DayOfWeek first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        for (int c = 0; c < 7; c++)
        {
            TextBlock h = Line(0.62, alpha: 0.6);
            h.Text = CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)first + c) % 7));
            h.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(h, c);
            grid.Children.Add(h);
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        HashSet<DateTime> withEvents = EventDays(state);
        var firstOfMonth = new DateTime(now.Year, now.Month, 1);
        int offset = ((int)firstOfMonth.DayOfWeek - (int)first + 7) % 7;
        for (int day = 1; day <= DateTime.DaysInMonth(now.Year, now.Month); day++)
        {
            int cell = offset + day - 1;
            int row = 1 + cell / 7;
            while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var date = new DateTime(now.Year, now.Month, day);
            FrameworkElement el = DayCell(date, now, withEvents.Contains(date), 0.78);
            el.Margin = new Thickness(0, 1 * _scale, 0, 1 * _scale);
            Grid.SetColumn(el, cell % 7);
            Grid.SetRow(el, row);
            grid.Children.Add(el);
        }

        column.Children.Add(grid);
        AddToday(column, now, state);
        return column;
    }

    /// <summary>Today's events (or the reason there are none to show) under a month or week layout.</summary>
    private void AddToday(StackPanel column, DateTime now, CalendarState state)
    {
        if (!Show("events")) return;
        string note = StateNote(state);
        if (state.Status != CalendarStatus.Ready)
        {
            column.Children.Add(Line(0.3, alpha: 0.7).With(note));
            return;
        }

        if (!Show("today")) return;
        IReadOnlyList<CalendarEvent> today = CalendarMath.Today(state.Events, now);
        column.Children.Add(Line(0.3, FontWeights.SemiBold).With(today.Count == 0 ? "No events today" : "Today"));
        foreach (CalendarEvent e in today.Take(3))
        {
            column.Children.Add(Line(0.3, alpha: 0.9).With((e.AllDay ? "All day" : ClockFormatter.Time(e.Start, _cfg.Use24Hour, false).Text) + "  " + e.Title));
        }

        if (note.Length > 0) column.Children.Add(Line(0.22, alpha: 0.6).With(note));
    }

    private FrameworkElement CalendarWeek(DateTime now, CalendarState state)
    {
        var column = new StackPanel();
        DayOfWeek first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        DateTime start = now.Date.AddDays(-(((int)now.DayOfWeek - (int)first + 7) % 7));
        HashSet<DateTime> withEvents = EventDays(state);
        if (Show("title")) column.Children.Add(Line(0.5, FontWeights.SemiBold).With(now.ToString("MMMM yyyy", CultureInfo.CurrentCulture)));
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Unit * 0.12, 0, 0) };
        for (int i = 0; i < 7; i++)
        {
            DateTime d = start.AddDays(i);
            var cell = new StackPanel { Width = Unit * 1.7 };
            TextBlock name = Line(0.4, alpha: 0.65).With(CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek));
            name.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(name);
            cell.Children.Add(DayCell(d, now, withEvents.Contains(d), 0.9));
            strip.Children.Add(cell);
        }

        column.Children.Add(Tile(strip, 0.15, 0.35));
        AddToday(column, now, state);
        return column;
    }

    private FrameworkElement CalendarAgenda(DateTime now, CalendarState state)
    {
        var column = new StackPanel();
        column.Children.Add(Line(0.5, FontWeights.SemiBold).With(Show("title") ? "Upcoming" : ""));
        if (state.Status != CalendarStatus.Ready)
        {
            column.Children.Add(Line(0.34, alpha: 0.75).With(StateNote(state)));
            if (state.Status == CalendarStatus.NotConnected) column.Children.Add(Wrapped(0.26, 14, alpha: 0.6).With("Add an .ics file or a calendar link in the widget settings."));
            return column;
        }

        IReadOnlyList<CalendarEvent> list = CalendarMath.Upcoming(state.Events, now, 6);
        if (list.Count == 0) column.Children.Add(Line(0.34, alpha: 0.75).With("No upcoming events"));
        foreach (CalendarEvent e in list)
        {
            var row = new StackPanel { Margin = new Thickness(0, Unit * 0.08, 0, 0) };
            row.Children.Add(Line(0.36).With(e.Title));
            row.Children.Add(Line(0.24, alpha: 0.7).With(CalendarMath.When(e, now, _cfg.Use24Hour) + (e.Location.Length > 0 ? "  ·  " + e.Location : "")));
            column.Children.Add(row);
        }

        string note = StateNote(state);
        if (note.Length > 0) column.Children.Add(Line(0.22, alpha: 0.6).With(note));
        return column;
    }

    private FrameworkElement CalendarNext(DateTime now, CalendarState state)
    {
        var root = new StackPanel { Orientation = Orientation.Horizontal };
        var date = new StackPanel { Margin = new Thickness(0, 0, Unit * 0.5, 0) };
        TextBlock day = Line(1.6).With(now.Day.ToString(CultureInfo.CurrentCulture));
        day.HorizontalAlignment = HorizontalAlignment.Center;
        TextBlock month = Line(0.32, alpha: 0.85).With(now.ToString("MMM", CultureInfo.CurrentCulture).ToUpperInvariant());
        month.HorizontalAlignment = HorizontalAlignment.Center;
        TextBlock weekday = Line(0.3, alpha: 0.7).With(now.ToString("dddd", CultureInfo.CurrentCulture));
        weekday.HorizontalAlignment = HorizontalAlignment.Center;
        date.Children.Add(day);
        date.Children.Add(month);
        date.Children.Add(weekday);
        root.Children.Add(date);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (state.Status != CalendarStatus.Ready)
        {
            info.Children.Add(Line(0.4).With(StateNote(state)));
        }
        else if (CalendarMath.Next(state.Events, now) is { } next)
        {
            info.Children.Add(Line(0.3, alpha: 0.7).With("NEXT EVENT"));
            info.Children.Add(Line(0.5).With(next.Title));
            info.Children.Add(Line(0.3, alpha: 0.85).With(CalendarMath.When(next, now, _cfg.Use24Hour)));
            info.Children.Add(Line(0.4, FontWeights.SemiBold).With(CalendarMath.Until(next, now)));
            int more = CalendarMath.Today(state.Events, now).Count;
            if (more > 1 && Show("today")) info.Children.Add(Line(0.24, alpha: 0.6).With(more + " events today"));
        }
        else
        {
            info.Children.Add(Line(0.4).With("No upcoming events"));
        }

        root.Children.Add(info);
        return root;
    }
}
