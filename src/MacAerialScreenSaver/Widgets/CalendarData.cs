using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;

namespace MacAerialScreenSaver.Widgets;

/// <summary>One event of the user's calendar, in this PC's local time. All-day events end at midnight of the day after.</summary>
internal sealed record CalendarEvent(string Title, DateTime Start, DateTime End, bool AllDay, string Location);

/// <summary>
/// Reads iCalendar (.ics) text: the event title, start, end, all-day flag, location, cancelled events, excluded dates and the common
/// repeat rules (daily, weekly with weekdays, monthly, yearly, with interval, count and until). Anything it does not understand is skipped, never guessed.
/// </summary>
internal static class IcsParser
{
    private const int MaxOccurrences = 5000;

    public static List<CalendarEvent> Parse(string? text, DateTime windowStart, DateTime windowEnd)
    {
        var result = new List<CalendarEvent>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        List<string> lines = Unfold(text);
        var block = new List<(string Name, string Params, string Value)>();
        bool inside = false;
        foreach (string line in lines)
        {
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inside = true;
                block.Clear();
                continue;
            }

            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (inside) Expand(block, windowStart, windowEnd, result);
                inside = false;
                continue;
            }

            if (!inside) continue;
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string head = line[..colon];
            int semi = head.IndexOf(';');
            string name = (semi < 0 ? head : head[..semi]).ToUpperInvariant();
            block.Add((name, semi < 0 ? "" : head[(semi + 1)..], line[(colon + 1)..]));
        }

        return result.OrderBy(e => e.Start).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static List<string> Unfold(string text)
    {
        var lines = new List<string>();
        foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t') && lines.Count > 0) lines[^1] += raw[1..];
            else lines.Add(raw);
        }

        return lines;
    }

    internal static string Unescape(string v) => v.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    /// <summary>Parses a DTSTART or DTEND value. Returns false for formats it does not know.</summary>
    internal static bool TryParseTime(string value, string parameters, out DateTime local, out bool allDay)
    {
        local = default;
        allDay = false;
        string v = value.Trim();
        if (parameters.Contains("VALUE=DATE", StringComparison.OrdinalIgnoreCase) && !parameters.Contains("DATE-TIME", StringComparison.OrdinalIgnoreCase) || v.Length == 8)
        {
            if (!DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d)) return false;
            local = d;
            allDay = true;
            return true;
        }

        bool utc = v.EndsWith('Z');
        string core = utc ? v[..^1] : v;
        if (!DateTime.TryParseExact(core, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t)) return false;
        if (utc)
        {
            local = DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime();
            return true;
        }

        TimeZoneInfo? zone = null;
        foreach (string p in parameters.Split(';'))
        {
            if (p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase)) zone = WorldClockMath.Zone(p[5..].Trim('"'));
        }

        local = zone is null ? t : TimeZoneInfo.ConvertTime(t, zone, TimeZoneInfo.Local);
        return true;
    }

    private static void Expand(List<(string Name, string Params, string Value)> props, DateTime windowStart, DateTime windowEnd, List<CalendarEvent> into)
    {
        string title = "", location = "", rule = "";
        DateTime start = default, end = default;
        bool haveStart = false, haveEnd = false, allDay = false, cancelled = false;
        TimeSpan? duration = null;
        var excluded = new HashSet<DateTime>();
        foreach ((string name, string parameters, string value) in props)
        {
            switch (name)
            {
                case "SUMMARY": title = Unescape(value).Trim(); break;
                case "LOCATION": location = Unescape(value).Trim(); break;
                case "STATUS": cancelled = value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "RRULE": rule = value; break;
                case "DTSTART":
                    haveStart = TryParseTime(value, parameters, out start, out allDay);
                    break;
                case "DTEND":
                    haveEnd = TryParseTime(value, parameters, out end, out _);
                    break;
                case "DURATION":
                    duration = ParseDuration(value);
                    break;
                case "EXDATE":
                    foreach (string one in value.Split(','))
                    {
                        if (TryParseTime(one, parameters, out DateTime ex, out _)) excluded.Add(ex);
                    }

                    break;
            }
        }

        if (!haveStart || cancelled) return;
        if (!haveEnd) end = duration is { } du ? start + du : allDay ? start.AddDays(1) : start;
        if (end < start) end = start;
        TimeSpan length = end - start;
        if (title.Length == 0) title = "(no title)";

        foreach (DateTime s in Occurrences(start, allDay, rule, windowEnd))
        {
            if (excluded.Contains(s)) continue;
            DateTime e = s + length;
            if (e <= windowStart && !(length == TimeSpan.Zero && s >= windowStart)) continue;
            if (s >= windowEnd) continue;
            into.Add(new CalendarEvent(title, s, e, allDay, location));
        }
    }

    private static TimeSpan? ParseDuration(string v)
    {
        // PnW, PnDTnHnMnS
        string t = v.Trim().ToUpperInvariant();
        if (!t.StartsWith('P')) return null;
        double total = 0;
        string number = "";
        bool time = false;
        foreach (char c in t[1..])
        {
            if (char.IsDigit(c)) number += c;
            else if (c == 'T') time = true;
            else
            {
                if (!double.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out double n)) return null;
                number = "";
                switch (c)
                {
                    case 'W': total += n * 7 * 86400; break;
                    case 'D': total += n * 86400; break;
                    case 'H' when time: total += n * 3600; break;
                    case 'M' when time: total += n * 60; break;
                    case 'S' when time: total += n; break;
                    default: return null;
                }
            }
        }

        return TimeSpan.FromSeconds(total);
    }

    private static IEnumerable<DateTime> Occurrences(DateTime start, bool allDay, string rule, DateTime windowEnd)
    {
        if (string.IsNullOrWhiteSpace(rule))
        {
            yield return start;
            yield break;
        }

        var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in rule.Split(';'))
        {
            int eq = part.IndexOf('=');
            if (eq > 0) kv[part[..eq].Trim()] = part[(eq + 1)..].Trim();
        }

        string freq = kv.GetValueOrDefault("FREQ", "").ToUpperInvariant();
        int interval = kv.TryGetValue("INTERVAL", out string? iv) && int.TryParse(iv, out int i0) && i0 > 0 ? i0 : 1;
        int count = kv.TryGetValue("COUNT", out string? cv) && int.TryParse(cv, out int c0) && c0 > 0 ? c0 : int.MaxValue;
        DateTime until = DateTime.MaxValue;
        if (kv.TryGetValue("UNTIL", out string? uv) && TryParseTime(uv, "", out DateTime u, out bool uAll)) until = uAll ? u.AddDays(1).AddTicks(-1) : u;
        var days = new HashSet<DayOfWeek>();
        if (kv.TryGetValue("BYDAY", out string? bd))
        {
            foreach (string d in bd.Split(','))
            {
                string code = d.Trim().ToUpperInvariant();
                code = code.Length > 2 ? code[^2..] : code; // ignore a numeric prefix such as 1MO (not supported, treated as every MO)
                DayOfWeek? dow = code switch { "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday, "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, "SU" => DayOfWeek.Sunday, _ => null };
                if (dow is { } w) days.Add(w);
            }
        }

        int produced = 0;
        int guard = 0;
        TimeSpan clock = start.TimeOfDay;
        static DateTime MondayOf(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

        IEnumerable<DateTime> Candidates()
        {
            switch (freq)
            {
                case "DAILY":
                    for (DateTime d = start.Date; ; d = d.AddDays(interval)) yield return d;
                case "WEEKLY":
                    if (days.Count == 0) days.Add(start.DayOfWeek);
                    DateTime baseWeek = MondayOf(start);
                    for (DateTime d = start.Date; ; d = d.AddDays(1))
                    {
                        int week = (int)((MondayOf(d) - baseWeek).TotalDays / 7);
                        if (week % interval == 0 && days.Contains(d.DayOfWeek)) yield return d;
                    }
                case "MONTHLY":
                    for (int m = 0; ; m += interval)
                    {
                        DateTime first = new DateTime(start.Year, start.Month, 1).AddMonths(m);
                        if (start.Day <= DateTime.DaysInMonth(first.Year, first.Month)) yield return new DateTime(first.Year, first.Month, start.Day);
                        else yield return DateTime.MinValue; // a month without that day: skipped
                    }
                case "YEARLY":
                    for (int y = 0; ; y += interval)
                    {
                        int year = start.Year + y;
                        if (start.Month == 2 && start.Day == 29 && !DateTime.IsLeapYear(year)) yield return DateTime.MinValue;
                        else yield return new DateTime(year, start.Month, start.Day);
                    }
                default:
                    yield break;
            }
        }

        if (freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY"))
        {
            yield return start; // a repeat rule this version does not know: show the first event only
            yield break;
        }

        foreach (DateTime day in Candidates())
        {
            if (++guard > MaxOccurrences * 3) yield break;
            if (day == DateTime.MinValue) continue;
            DateTime occurrence = allDay ? day : day + clock;
            if (occurrence < start) continue;
            if (occurrence > until || occurrence >= windowEnd || produced >= count) yield break;
            produced++;
            yield return occurrence;
            if (produced >= MaxOccurrences) yield break;
        }
    }
}

/// <summary>What the calendar widgets show. <see cref="Stale"/> means the last refresh failed and older events are shown.</summary>
internal enum CalendarStatus { NotConnected, Loading, Ready, Error }

internal sealed record CalendarState(CalendarStatus Status, IReadOnlyList<CalendarEvent> Events, string Message, DateTime? FetchedUtc, bool Stale);

/// <summary>Pure helpers that turn a list of events into what the widgets show.</summary>
internal static class CalendarMath
{
    public static IReadOnlyList<CalendarEvent> Today(IReadOnlyList<CalendarEvent> events, DateTime now) =>
        events.Where(e => e.Start < now.Date.AddDays(1) && e.End > now.Date || e.Start.Date == now.Date).OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ToList();

    /// <summary>The next event that has not finished yet (an event in progress counts).</summary>
    public static CalendarEvent? Next(IReadOnlyList<CalendarEvent> events, DateTime now) =>
        events.Where(e => !e.AllDay ? e.End > now || e.Start > now : e.End > now).OrderBy(e => e.Start).FirstOrDefault();

    public static IReadOnlyList<CalendarEvent> Upcoming(IReadOnlyList<CalendarEvent> events, DateTime now, int max) =>
        events.Where(e => e.End > now).OrderBy(e => e.Start).Take(max).ToList();

    /// <summary>"in 2 h 15 min", "in 3 days", "now".</summary>
    public static string Until(CalendarEvent e, DateTime now)
    {
        if (e.Start <= now) return "now";
        TimeSpan s = e.Start - now;
        if (s.TotalDays >= 2) return $"in {(int)s.TotalDays} days";
        if (s.TotalHours >= 1) return $"in {(int)s.TotalHours} h {s.Minutes:00} min";
        return $"in {Math.Max(1, (int)Math.Ceiling(s.TotalMinutes))} min";
    }

    public static string When(CalendarEvent e, DateTime now, bool use24)
    {
        string day = e.Start.Date == now.Date ? "Today" : e.Start.Date == now.Date.AddDays(1) ? "Tomorrow" : e.Start.ToString("ddd d MMM", CultureInfo.CurrentCulture);
        return e.AllDay ? day : day + "  " + ClockFormatter.Time(e.Start, use24, false).Text;
    }

    /// <summary>True for a path that is a link to a feed rather than a file.</summary>
    public static bool IsLink(string source) =>
        source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || source.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase);

    public static string ToHttps(string link)
    {
        if (link.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase)) return "https://" + link[10..];
        if (link.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) return "https://" + link[9..];
        return link;
    }
}

/// <summary>
/// Loads the user's events from an .ics file or an iCalendar link (for example the "secret address in iCal format" that Google, Outlook and
/// Apple calendars offer). No account sign-in and no Windows calendar permission is needed. Refreshes in the background and keeps the last good events when a refresh fails.
/// </summary>
internal static class CalendarService
{
    private const long MaxBytes = 5_000_000;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, CalendarState> Cache = new();
    private static readonly HashSet<string> Busy = new();
    private static readonly Dictionary<string, DateTime> NextTry = new();
    private static HttpClient? _client;

    internal static HttpMessageHandler? HandlerOverride { get; set; }

    internal static void ResetForTests()
    {
        lock (Gate)
        {
            Cache.Clear();
            Busy.Clear();
            NextTry.Clear();
            _client = null;
        }
    }

    public static CalendarState Get(string source, DateTime nowLocal, int refreshMinutes)
    {
        if (string.IsNullOrWhiteSpace(source)) return new CalendarState(CalendarStatus.NotConnected, Array.Empty<CalendarEvent>(), "No calendar is connected. Add an .ics file or a calendar link in the widget settings.", null, false);
        string key = source.Trim();
        CalendarState? cached;
        bool start;
        lock (Gate)
        {
            Cache.TryGetValue(key, out cached);
            bool due = !NextTry.TryGetValue(key, out DateTime next) || DateTime.UtcNow >= next;
            start = due && Busy.Add(key);
            cached ??= new CalendarState(CalendarStatus.Loading, Array.Empty<CalendarEvent>(), "Loading calendar...", null, false);
        }

        if (start)
        {
            DateTime from = nowLocal.Date;
            _ = Task.Run(() => RefreshAsync(key, from, from.AddDays(90), Math.Clamp(refreshMinutes, 5, 240)));
        }

        return cached;
    }

    internal static async Task RefreshAsync(string key, DateTime from, DateTime to, int refreshMinutes)
    {
        CalendarState result;
        try
        {
            string text;
            if (CalendarMath.IsLink(key))
            {
                HttpClient client;
                lock (Gate) client = _client ??= HandlerOverride is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) } : new HttpClient(HandlerOverride, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(20) };
                byte[] bytes = await client.GetByteArrayAsync(CalendarMath.ToHttps(key)).ConfigureAwait(false);
                if (bytes.LongLength > MaxBytes) throw new InvalidDataException("The calendar is larger than 5 MB.");
                text = Encoding.UTF8.GetString(bytes);
            }
            else
            {
                var info = new FileInfo(key);
                if (!info.Exists) throw new FileNotFoundException();
                if (info.Length > MaxBytes) throw new InvalidDataException("The calendar is larger than 5 MB.");
                text = await File.ReadAllTextAsync(key).ConfigureAwait(false);
            }

            if (text.IndexOf("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) < 0) throw new InvalidDataException("That is not an iCalendar (.ics) file.");
            List<CalendarEvent> events = IcsParser.Parse(text, from, to);
            result = new CalendarState(CalendarStatus.Ready, events, "", DateTime.UtcNow, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException or UriFormatException)
        {
            string message = ex switch
            {
                FileNotFoundException => "The calendar file was not found.",
                InvalidDataException => ex.Message,
                IOException or UnauthorizedAccessException => "The calendar file could not be read.",
                _ => "The calendar could not be loaded (no internet or the link did not answer).",
            };
            result = Failure(key, message);
        }

        lock (Gate)
        {
            Cache[key] = result;
            Busy.Remove(key);
            NextTry[key] = DateTime.UtcNow + (result.Status == CalendarStatus.Ready && !result.Stale ? TimeSpan.FromMinutes(refreshMinutes) : TimeSpan.FromMinutes(2));
        }
    }

    private static CalendarState Failure(string key, string message)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out CalendarState? last) && last.Status == CalendarStatus.Ready)
            {
                return new CalendarState(CalendarStatus.Ready, last.Events, message, last.FetchedUtc, true);
            }
        }

        return new CalendarState(CalendarStatus.Error, Array.Empty<CalendarEvent>(), message, null, false);
    }
}
