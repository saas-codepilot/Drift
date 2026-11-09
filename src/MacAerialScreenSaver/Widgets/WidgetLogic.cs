using System.Globalization;

namespace MacAerialScreenSaver.Widgets;

/// <summary>The layout variants each kind of widget offers, and the parts of a widget a user may switch off. Variants are different arrangements, not different colours (colours come from themes).</summary>
internal static class WidgetVariants
{
    internal sealed record Variant(string Id, string Name, string Description);

    private static readonly Dictionary<WidgetKind, Variant[]> Map = new()
    {
        [WidgetKind.Weather] = new[]
        {
            new Variant("standard", "Standard", "Temperature, conditions and the main details."),
            new Variant("compact", "Compact", "One line: icon, temperature and conditions."),
            new Variant("expanded", "Expanded", "Current weather with the next hours and the coming days."),
            new Variant("tiles", "Glass tiles", "A large card with separate tiles for wind, humidity and sun."),
        },
        [WidgetKind.Calendar] = new[]
        {
            new Variant("month", "Month", "The month as a grid."),
            new Variant("week", "Week strip", "This week in one row, with today marked."),
            new Variant("agenda", "Agenda", "A list of the next events."),
            new Variant("next", "Next event", "Big date, the next event and the time left."),
        },
        [WidgetKind.Music] = new[]
        {
            new Variant("card", "Card", "Large artwork, title, artist and progress."),
            new Variant("compact", "Compact", "Small artwork beside the title and artist."),
            new Variant("minimal", "Minimal", "Text only."),
        },
        [WidgetKind.WorldClock] = new[]
        {
            new Variant("list", "List", "One line per city."),
            new Variant("cards", "Cards", "A card per city with a day or night mark."),
            new Variant("timeline", "Timeline", "A 24-hour bar per city with the daylight and the current time."),
        },
        [WidgetKind.SystemMonitor] = new[]
        {
            new Variant("detailed", "Detailed", "Every value with a bar."),
            new Variant("compact", "Compact", "Small tiles in a row."),
            new Variant("graph", "Graph", "Rings for CPU and memory and a history line."),
        },
        [WidgetKind.Sunrise] = new[]
        {
            new Variant("standard", "Standard", "Sunrise, sunset, golden hour and daylight left."),
            new Variant("arc", "Sun arc", "The sun's path across the day with its current position."),
            new Variant("minimal", "Minimal", "Sunrise and sunset only."),
        },
        [WidgetKind.Countdown] = new[]
        {
            new Variant("standard", "Standard", "Days, hours and minutes."),
            new Variant("days", "Big days", "One large number of days."),
            new Variant("anniversary", "Anniversary", "Years completed and days until the next one."),
        },
        [WidgetKind.Quote] = new[]
        {
            new Variant("standard", "Standard", "The quote and its author."),
            new Variant("large", "Typographic", "A large quotation mark above the text."),
        },
        [WidgetKind.Stopwatch] = new[]
        {
            new Variant("digital", "Digital", "Large digits."),
            new Variant("minimal", "Minimal", "Digits only, no label."),
        },
        [WidgetKind.FocusTimer] = new[]
        {
            new Variant("ring", "Ring", "A progress ring around the time left."),
            new Variant("digital", "Digital", "Large digits with a progress bar."),
        },
    };

    private static readonly Dictionary<WidgetKind, (string Key, string Label)[]> PartMap = new()
    {
        [WidgetKind.Weather] = new[] { ("place", "Place name"), ("feels", "Feels-like"), ("humidity", "Humidity"), ("wind", "Wind"), ("sun", "Sunrise and sunset"), ("hourly", "Hourly forecast"), ("daily", "Daily forecast") },
        [WidgetKind.Calendar] = new[] { ("title", "Month title"), ("events", "Events"), ("today", "Today's events") },
        [WidgetKind.Music] = new[] { ("art", "Artwork"), ("artist", "Artist"), ("album", "Album"), ("progress", "Progress bar"), ("status", "Playback status") },
        [WidgetKind.WorldClock] = new[] { ("offset", "UTC offset"), ("daynight", "Day or night mark"), ("day", "Weekday") },
        [WidgetKind.SystemMonitor] = new[] { ("cpu", "CPU"), ("memory", "Memory"), ("battery", "Battery"), ("network", "Network speed"), ("uptime", "Uptime") },
        [WidgetKind.Sunrise] = new[] { ("place", "Place name"), ("golden", "Golden hour"), ("daylight", "Daylight length and remaining") },
        [WidgetKind.Countdown] = new[] { ("title", "Title") },
        [WidgetKind.Quote] = new[] { ("author", "Author") },
    };

    public static IReadOnlyList<Variant> For(WidgetKind kind) => Map.TryGetValue(kind, out Variant[]? v) ? v : Array.Empty<Variant>();

    public static IReadOnlyList<(string Key, string Label)> Parts(WidgetKind kind) => PartMap.TryGetValue(kind, out var p) ? p : Array.Empty<(string, string)>();

    /// <summary>The id when it is valid for the kind, otherwise the kind's first variant (empty for kinds without variants).</summary>
    public static string Normalize(WidgetKind kind, string? id)
    {
        IReadOnlyList<Variant> list = For(kind);
        if (list.Count == 0) return "";
        return list.FirstOrDefault(v => string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase))?.Id ?? list[0].Id;
    }
}

/// <summary>Cities beyond the built-in list, offsets and day or night for the world clock.</summary>
internal static class WorldClockMath
{
    /// <summary>"Name | Time zone id". True when the name is not empty and this PC knows the zone.</summary>
    public static bool TryParseCustom(string? line, out (string Name, string ZoneId) city)
    {
        city = default;
        if (string.IsNullOrWhiteSpace(line)) return false;
        string[] parts = line.Split('|', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;
        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(parts[1]);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }

        city = (parts[0], parts[1]);
        return true;
    }

    /// <summary>One place on the world clock: built-in cities (with coordinates) first, then custom ones (without).</summary>
    internal sealed record Place(string Label, string ZoneId, double? Latitude, double? Longitude);

    public static List<Place> Places(WidgetConfig w)
    {
        var list = new List<Place>();
        foreach (string key in w.Cities)
        {
            if (WorldCities.Find(key) is { } c) list.Add(new Place(c.Label, c.TimeZoneId, c.Latitude, c.Longitude));
        }

        foreach (string line in w.CustomCities)
        {
            if (TryParseCustom(line, out var c)) list.Add(new Place(c.Name, c.ZoneId, null, null));
        }

        return list.Take(8).ToList();
    }

    /// <summary>"UTC+5", "UTC+5:30", "UTC-4" or "UTC".</summary>
    public static string OffsetText(TimeSpan offset)
    {
        if (offset == TimeSpan.Zero) return "UTC";
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        TimeSpan a = offset.Duration();
        return a.Minutes == 0 ? $"UTC{sign}{(int)a.TotalHours}" : $"UTC{sign}{(int)a.TotalHours}:{a.Minutes:00}";
    }

    public static TimeZoneInfo? Zone(string zoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    /// <summary>True during the day. Uses the sun's height when the place has coordinates, otherwise 06:00 to 18:00 local time.</summary>
    public static bool IsDay(Place place, DateTime utcNow, DateTime localTime) =>
        place.Latitude is { } lat && place.Longitude is { } lon ? SolarTimes.Elevation(utcNow, lat, lon) > -0.833 : localTime.Hour is >= 6 and < 18;

    /// <summary>The position of a time on a 24-hour bar, 0 to 1.</summary>
    public static double DayFraction(DateTime local) => local.TimeOfDay.TotalHours / 24.0;
}

/// <summary>Stopwatch and focus timer arithmetic. The state lives in the widget's config, so a timer started in the Widget Studio keeps counting on the screen saver.</summary>
internal static class TimerMath
{
    public static double Elapsed(double accumulatedSeconds, DateTime? startedUtc, DateTime nowUtc) =>
        Math.Max(0, accumulatedSeconds) + (startedUtc is { } s ? Math.Max(0, (nowUtc - s).TotalSeconds) : 0);

    public static double Elapsed(WidgetConfig w, DateTime nowUtc) => Elapsed(w.TimerElapsedSeconds, w.TimerStartedUtc, nowUtc);

    public static double Remaining(WidgetConfig w, DateTime nowUtc) => Math.Max(0, w.FocusMinutes * 60.0 - Elapsed(w, nowUtc));

    public static bool IsRunning(WidgetConfig w) => w.TimerStartedUtc is not null;

    public static bool IsFinished(WidgetConfig w, DateTime nowUtc) => w.Kind == WidgetKind.FocusTimer && Elapsed(w, nowUtc) >= w.FocusMinutes * 60.0;

    public static void Start(WidgetConfig w, DateTime nowUtc)
    {
        if (w.TimerStartedUtc is null) w.TimerStartedUtc = nowUtc;
    }

    public static void Pause(WidgetConfig w, DateTime nowUtc)
    {
        if (w.TimerStartedUtc is null) return;
        w.TimerElapsedSeconds = Elapsed(w, nowUtc);
        w.TimerStartedUtc = null;
    }

    public static void Reset(WidgetConfig w)
    {
        w.TimerStartedUtc = null;
        w.TimerElapsedSeconds = 0;
    }

    /// <summary>"m:ss", or "h:mm:ss" from one hour on.</summary>
    public static string Format(double seconds)
    {
        int total = (int)Math.Max(0, Math.Floor(seconds));
        int h = total / 3600, m = total % 3600 / 60, s = total % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }
}

/// <summary>Years and days for anniversaries.</summary>
internal static class AnniversaryMath
{
    private static DateTime OnYear(DateTime origin, int year) =>
        origin.Month == 2 && origin.Day == 29 && !DateTime.IsLeapYear(year) ? new DateTime(year, 2, 28) : new DateTime(year, origin.Month, origin.Day);

    /// <summary>The next date on or after today that falls on the same month and day. 29 February moves to 28 February in other years.</summary>
    public static DateTime Next(DateTime origin, DateTime now)
    {
        DateTime candidate = OnYear(origin, now.Year);
        return candidate < now.Date ? OnYear(origin, now.Year + 1) : candidate;
    }

    /// <summary>Completed years between the origin and today (0 before the first anniversary).</summary>
    public static int YearsCompleted(DateTime origin, DateTime now)
    {
        int years = now.Year - origin.Year;
        if (now.Date < OnYear(origin, now.Year)) years--;
        return Math.Max(0, years);
    }

    public static int DaysUntilNext(DateTime origin, DateTime now) => (int)(Next(origin, now).Date - now.Date).TotalDays;
}
