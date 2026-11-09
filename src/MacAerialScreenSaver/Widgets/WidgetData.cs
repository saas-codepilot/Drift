using System.Globalization;

namespace MacAerialScreenSaver.Widgets;

/// <summary>A city from the built-in list. The time zone and the coordinates are what the world clock, sunrise and weather widgets use.</summary>
internal sealed record City(string Key, string Label, string TimeZoneId, double Latitude, double Longitude);

/// <summary>The built-in city list (city-level coordinates). Users can also type their own latitude and longitude for sunrise and weather.</summary>
internal static class WorldCities
{
    public static readonly IReadOnlyList<City> All = new List<City>
    {
        new("karachi", "Karachi", "Asia/Karachi", 24.86, 67.01),
        new("lahore", "Lahore", "Asia/Karachi", 31.55, 74.34),
        new("islamabad", "Islamabad", "Asia/Karachi", 33.69, 73.06),
        new("dubai", "Dubai", "Asia/Dubai", 25.20, 55.27),
        new("riyadh", "Riyadh", "Asia/Riyadh", 24.71, 46.68),
        new("istanbul", "Istanbul", "Europe/Istanbul", 41.01, 28.98),
        new("cairo", "Cairo", "Africa/Cairo", 30.04, 31.24),
        new("lagos", "Lagos", "Africa/Lagos", 6.52, 3.38),
        new("nairobi", "Nairobi", "Africa/Nairobi", -1.29, 36.82),
        new("johannesburg", "Johannesburg", "Africa/Johannesburg", -26.20, 28.05),
        new("london", "London", "Europe/London", 51.51, -0.13),
        new("paris", "Paris", "Europe/Paris", 48.86, 2.35),
        new("berlin", "Berlin", "Europe/Berlin", 52.52, 13.41),
        new("madrid", "Madrid", "Europe/Madrid", 40.42, -3.70),
        new("rome", "Rome", "Europe/Rome", 41.90, 12.50),
        new("moscow", "Moscow", "Europe/Moscow", 55.76, 37.62),
        new("reykjavik", "Reykjavik", "Atlantic/Reykjavik", 64.15, -21.94),
        new("delhi", "Delhi", "Asia/Kolkata", 28.61, 77.21),
        new("mumbai", "Mumbai", "Asia/Kolkata", 19.08, 72.88),
        new("dhaka", "Dhaka", "Asia/Dhaka", 23.81, 90.41),
        new("bangkok", "Bangkok", "Asia/Bangkok", 13.76, 100.50),
        new("singapore", "Singapore", "Asia/Singapore", 1.35, 103.82),
        new("hongkong", "Hong Kong", "Asia/Hong_Kong", 22.32, 114.17),
        new("shanghai", "Shanghai", "Asia/Shanghai", 31.23, 121.47),
        new("tokyo", "Tokyo", "Asia/Tokyo", 35.68, 139.69),
        new("seoul", "Seoul", "Asia/Seoul", 37.57, 126.98),
        new("sydney", "Sydney", "Australia/Sydney", -33.87, 151.21),
        new("auckland", "Auckland", "Pacific/Auckland", -36.85, 174.76),
        new("honolulu", "Honolulu", "Pacific/Honolulu", 21.31, -157.86),
        new("losangeles", "Los Angeles", "America/Los_Angeles", 34.05, -118.24),
        new("denver", "Denver", "America/Denver", 39.74, -104.99),
        new("chicago", "Chicago", "America/Chicago", 41.88, -87.63),
        new("newyork", "New York", "America/New_York", 40.71, -74.01),
        new("toronto", "Toronto", "America/Toronto", 43.65, -79.38),
        new("mexicocity", "Mexico City", "America/Mexico_City", 19.43, -99.13),
        new("saopaulo", "Sao Paulo", "America/Sao_Paulo", -23.55, -46.63),
        new("buenosaires", "Buenos Aires", "America/Argentina/Buenos_Aires", -34.60, -58.38),
    };

    public static City? Find(string? key) => All.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The city whose time zone matches this PC's, so a new widget starts with a sensible place. Null when none matches.</summary>
    public static City? GuessLocal()
    {
        try
        {
            string id = TimeZoneInfo.Local.Id;
            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out string? iana) && iana is not null) id = iana;
            return All.FirstOrDefault(c => string.Equals(c.TimeZoneId, id, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Converts a UTC instant to the city's local time. Returns null when this PC does not know the time zone.</summary>
    public static DateTime? LocalTime(City city, DateTime utcNow)
    {
        try
        {
            TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(city.TimeZoneId);
            return TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}

/// <summary>Sunrise, sunset and golden hour from the NOAA solar equations. Accurate to about a minute away from the poles.</summary>
internal static class SolarTimes
{
    /// <summary>All times are UTC. A null time means the sun does not reach that height on that day (polar day or night).</summary>
    internal readonly record struct Result(DateTime? Sunrise, DateTime? Sunset, DateTime? MorningGoldenEnd, DateTime? EveningGoldenStart, bool PolarDay, bool PolarNight);

    public static Result Compute(DateTime utcDate, double latitude, double longitude)
    {
        DateTime day = new(utcDate.Year, utcDate.Month, utcDate.Day, 0, 0, 0, DateTimeKind.Utc);
        double jd = JulianDay(day) + 0.5;
        double t = (jd - 2451545.0) / 36525.0;
        double l0 = Mod(280.46646 + t * (36000.76983 + t * 0.0003032), 360);
        double m = 357.52911 + t * (35999.05029 - 0.0001537 * t);
        double e = 0.016708634 - t * (0.000042037 + 0.0000001267 * t);
        double mr = Rad(m);
        double c = Math.Sin(mr) * (1.914602 - t * (0.004817 + 0.000014 * t)) + Math.Sin(2 * mr) * (0.019993 - 0.000101 * t) + Math.Sin(3 * mr) * 0.000289;
        double trueLong = l0 + c;
        double omega = 125.04 - 1934.136 * t;
        double lambda = trueLong - 0.00569 - 0.00478 * Math.Sin(Rad(omega));
        double seconds = 21.448 - t * (46.815 + t * (0.00059 - t * 0.001813));
        double obliq0 = 23 + (26 + seconds / 60) / 60;
        double obliq = obliq0 + 0.00256 * Math.Cos(Rad(omega));
        double declination = Math.Asin(Math.Sin(Rad(obliq)) * Math.Sin(Rad(lambda)));
        double y = Math.Tan(Rad(obliq) / 2);
        y *= y;
        double eqTime = 4 * Deg(y * Math.Sin(2 * Rad(l0)) - 2 * e * Math.Sin(mr) + 4 * e * y * Math.Sin(mr) * Math.Cos(2 * Rad(l0)) - 0.5 * y * y * Math.Sin(4 * Rad(l0)) - 1.25 * e * e * Math.Sin(2 * mr));
        double noonMinutes = 720 - 4 * longitude - eqTime;

        DateTime? At(double elevationDegrees, bool morning, out bool alwaysAbove, out bool alwaysBelow)
        {
            double lat = Rad(latitude);
            double cosHa = (Math.Sin(Rad(elevationDegrees)) - Math.Sin(lat) * Math.Sin(declination)) / (Math.Cos(lat) * Math.Cos(declination));
            alwaysAbove = cosHa < -1;
            alwaysBelow = cosHa > 1;
            if (alwaysAbove || alwaysBelow) return null;
            double ha = Deg(Math.Acos(cosHa));
            double minutes = noonMinutes + (morning ? -4 : 4) * ha;
            return day.AddMinutes(minutes);
        }

        DateTime? sunrise = At(-0.833, true, out bool above, out bool below);
        DateTime? sunset = At(-0.833, false, out _, out _);
        DateTime? morningEnd = At(6, true, out _, out _);
        DateTime? eveningStart = At(6, false, out _, out _);
        return new Result(sunrise, sunset, morningEnd, eveningStart, above, below);
    }

    /// <summary>The sun's height above the horizon in degrees at an instant (accurate to about a degree; used for day or night marks).</summary>
    public static double Elevation(DateTime utc, double latitude, double longitude)
    {
        double n = utc.ToUniversalTime().ToOADate() + 2415018.5 - 2451545.0;
        double meanLong = Mod(280.460 + 0.9856474 * n, 360);
        double g = Rad(Mod(357.528 + 0.9856003 * n, 360));
        double lambda = Rad(meanLong + 1.915 * Math.Sin(g) + 0.020 * Math.Sin(2 * g));
        double eps = Rad(23.439 - 0.0000004 * n);
        double dec = Math.Asin(Math.Sin(eps) * Math.Sin(lambda));
        double ra = Math.Atan2(Math.Cos(eps) * Math.Sin(lambda), Math.Cos(lambda));
        double gmst = Mod(280.46061837 + 360.98564736629 * n, 360);
        double ha = Rad(gmst + longitude) - ra;
        double lat = Rad(latitude);
        return Deg(Math.Asin(Math.Sin(lat) * Math.Sin(dec) + Math.Cos(lat) * Math.Cos(dec) * Math.Cos(ha)));
    }

    private static double JulianDay(DateTime utcMidnight) => utcMidnight.ToOADate() + 2415018.5;
    private static double Rad(double d) => d * Math.PI / 180;
    private static double Deg(double r) => r * 180 / Math.PI;
    private static double Mod(double v, double m) => ((v % m) + m) % m;
}

/// <summary>Plain-language lines for the sunrise and sunset widget.</summary>
internal static class DaylightText
{
    public static string Remaining(DateTime utcNow, SolarTimes.Result r)
    {
        if (r.PolarDay) return "The sun does not set today";
        if (r.PolarNight || r.Sunrise is null || r.Sunset is null) return "The sun does not rise today";
        if (utcNow < r.Sunrise) return "Sunrise in " + Span(r.Sunrise.Value - utcNow);
        if (utcNow >= r.Sunset) return "The sun has set";
        return Span(r.Sunset.Value - utcNow) + " of daylight left";
    }

    public static string Span(TimeSpan s)
    {
        int minutes = (int)Math.Round(Math.Max(0, s.TotalMinutes));
        return minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00} min" : $"{minutes} min";
    }
}

/// <summary>Time left until a date, split into days, hours and minutes.</summary>
internal static class CountdownMath
{
    public static readonly string[] Formats = { "yyyy-MM-dd HH:mm", "yyyy-MM-dd" };

    public static bool TryParse(string? text, out DateTime target) =>
        DateTime.TryParseExact(text?.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out target);

    public static (int Days, int Hours, int Minutes, bool Passed) Remaining(DateTime target, DateTime now)
    {
        TimeSpan span = target - now;
        bool passed = span <= TimeSpan.Zero;
        if (passed) span = -span;
        return ((int)span.TotalDays, span.Hours, span.Minutes, passed);
    }
}

/// <summary>"It's half past ten" for the words clock.</summary>
internal static class WordClock
{
    private static readonly string[] Hours = { "twelve", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven" };

    public static string Words(DateTime now)
    {
        int minutes = now.Minute + (now.Second >= 30 ? 1 : 0);
        int slot = (int)Math.Round(minutes / 5.0) * 5;
        int hour = now.Hour;
        if (slot >= 60)
        {
            slot = 0;
            hour++;
        }

        string Name(int h) => Hours[((h % 12) + 12) % 12];
        return slot switch
        {
            0 => $"It's {Name(hour)} o'clock",
            5 => $"It's five past {Name(hour)}",
            10 => $"It's ten past {Name(hour)}",
            15 => $"It's quarter past {Name(hour)}",
            20 => $"It's twenty past {Name(hour)}",
            25 => $"It's twenty-five past {Name(hour)}",
            30 => $"It's half past {Name(hour)}",
            35 => $"It's twenty-five to {Name(hour + 1)}",
            40 => $"It's twenty to {Name(hour + 1)}",
            45 => $"It's quarter to {Name(hour + 1)}",
            50 => $"It's ten to {Name(hour + 1)}",
            _ => $"It's five to {Name(hour + 1)}",
        };
    }
}

/// <summary>Quotes: a small built-in set of well-known sayings (attributions as they are commonly cited) and the user's own.</summary>
internal static class QuoteBook
{
    internal readonly record struct Quote(string Text, string Author);

    public static readonly IReadOnlyList<Quote> BuiltIn = new List<Quote>
    {
        new("The unexamined life is not worth living.", "Socrates (in Plato's Apology)"),
        new("I think, therefore I am.", "Rene Descartes"),
        new("Imagination is more important than knowledge.", "Albert Einstein"),
        new("The only thing we have to fear is fear itself.", "Franklin D. Roosevelt"),
        new("The journey of a thousand miles begins with a single step.", "Lao Tzu"),
        new("He who has a why to live can bear almost any how.", "Friedrich Nietzsche"),
        new("The best way out is always through.", "Robert Frost"),
        new("Nothing in life is to be feared, it is only to be understood.", "Marie Curie (commonly attributed)"),
        new("Fall seven times, stand up eight.", "Japanese proverb"),
        new("Well begun is half done.", "Proverb, often credited to Aristotle"),
        new("Know thyself.", "Inscription at the Temple of Apollo at Delphi"),
        new("A rolling stone gathers no moss.", "Proverb"),
        new("Where there is a will, there is a way.", "Proverb"),
        new("Not all those who wander are lost.", "J. R. R. Tolkien"),
        new("All that we see or seem is but a dream within a dream.", "Edgar Allan Poe"),
    };

    /// <summary>One quote per line; "text | author" splits off an author. Blank lines are ignored.</summary>
    public static List<Quote> ParseCustom(string? lines)
    {
        var list = new List<Quote>();
        foreach (string raw in (lines ?? "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            int bar = line.LastIndexOf('|');
            list.Add(bar > 0 ? new Quote(line[..bar].Trim(), line[(bar + 1)..].Trim()) : new Quote(line, ""));
        }

        return list;
    }

    /// <summary>Which quote is showing now. With <paramref name="rotateMinutes"/> of 0 the quote changes once a day.</summary>
    public static Quote? Pick(IReadOnlyList<Quote> quotes, DateTime now, int rotateMinutes)
    {
        if (quotes.Count == 0) return null;
        long slot = rotateMinutes <= 0 ? (long)Math.Floor((now.Date - new DateTime(2000, 1, 1)).TotalDays) : (long)Math.Floor((now - new DateTime(2000, 1, 1)).TotalMinutes / rotateMinutes);
        return quotes[(int)(slot % quotes.Count)];
    }

    public static List<Quote> Active(bool useBuiltIn, string? custom)
    {
        var list = ParseCustom(custom);
        if (useBuiltIn || list.Count == 0) list.AddRange(BuiltIn);
        return list;
    }
}

/// <summary>WMO weather codes (as returned by Open-Meteo) in words.</summary>
internal static class WeatherCodes
{
    public static string Describe(int code) => code switch
    {
        0 => "Clear sky",
        1 => "Mainly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        56 or 57 => "Freezing drizzle",
        61 => "Light rain",
        63 => "Rain",
        65 => "Heavy rain",
        66 or 67 => "Freezing rain",
        71 => "Light snow",
        73 => "Snow",
        75 => "Heavy snow",
        77 => "Snow grains",
        80 or 81 or 82 => "Rain showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm with hail",
        _ => "Unknown conditions",
    };

    public static string Symbol(int code, bool day) => code switch
    {
        0 or 1 => day ? "☀" : "☾",
        2 => "⛅",
        3 => "☁",
        45 or 48 => "☁",
        >= 51 and <= 67 or >= 80 and <= 82 => "☂",
        >= 71 and <= 77 or 85 or 86 => "❄",
        >= 95 => "⚡",
        _ => "☁",
    };
}

/// <summary>Reading from Open-Meteo's "current" response.</summary>
internal sealed record WeatherReading(double TemperatureC, int Humidity, int Code, bool IsDay, DateTime? Sunrise, DateTime? Sunset,
    double FeelsLikeC = double.NaN, double WindKmh = double.NaN, IReadOnlyList<HourlyPoint>? Hourly = null, IReadOnlyList<DailyPoint>? Daily = null)
{
    public bool HasFeelsLike => !double.IsNaN(FeelsLikeC);
    public bool HasWind => !double.IsNaN(WindKmh);
}

/// <summary>One hour of the forecast (place-local time).</summary>
internal sealed record HourlyPoint(DateTime Time, double TempC, int Code, bool IsDay, int? RainChance);

/// <summary>One day of the forecast (place-local date).</summary>
internal sealed record DailyPoint(DateTime Date, double MaxC, double MinC, int Code, int? RainChance);

internal static class WeatherParser
{
    public static WeatherReading? Parse(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            System.Text.Json.JsonElement cur = doc.RootElement.GetProperty("current");
            double temp = cur.GetProperty("temperature_2m").GetDouble();
            int humidity = (int)Math.Round(cur.GetProperty("relative_humidity_2m").GetDouble());
            int code = cur.GetProperty("weather_code").GetInt32();
            bool isDay = cur.TryGetProperty("is_day", out System.Text.Json.JsonElement d) && d.GetInt32() == 1;
            DateTime? rise = null, set = null;
            if (doc.RootElement.TryGetProperty("daily", out System.Text.Json.JsonElement daily))
            {
                rise = FirstTime(daily, "sunrise");
                set = FirstTime(daily, "sunset");
            }

            double feels = Number(cur, "apparent_temperature");
            double wind = Number(cur, "wind_speed_10m");
            DateTime? now = cur.TryGetProperty("time", out System.Text.Json.JsonElement ct) && DateTime.TryParse(ct.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime cn) ? cn : null;
            IReadOnlyList<HourlyPoint> hourly = doc.RootElement.TryGetProperty("hourly", out System.Text.Json.JsonElement h) ? ParseHourly(h, now) : Array.Empty<HourlyPoint>();
            IReadOnlyList<DailyPoint> days = doc.RootElement.TryGetProperty("daily", out System.Text.Json.JsonElement dd) ? ParseDaily(dd) : Array.Empty<DailyPoint>();
            return new WeatherReading(temp, humidity, code, isDay, rise, set, feels, wind, hourly, days);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static double Number(System.Text.Json.JsonElement obj, string name) =>
        obj.TryGetProperty(name, out System.Text.Json.JsonElement v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : double.NaN;

    private static List<System.Text.Json.JsonElement> Items(System.Text.Json.JsonElement obj, string name)
    {
        var list = new List<System.Text.Json.JsonElement>();
        if (obj.TryGetProperty(name, out System.Text.Json.JsonElement arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array) list.AddRange(arr.EnumerateArray());
        return list;
    }

    /// <summary>The next 24 hours starting at the current hour. Values the service did not send are left out rather than guessed.</summary>
    private static List<HourlyPoint> ParseHourly(System.Text.Json.JsonElement h, DateTime? now)
    {
        var result = new List<HourlyPoint>();
        List<System.Text.Json.JsonElement> times = Items(h, "time"), temps = Items(h, "temperature_2m"), codes = Items(h, "weather_code"), days = Items(h, "is_day"), rain = Items(h, "precipitation_probability");
        DateTime from = now is { } n ? new DateTime(n.Year, n.Month, n.Day, n.Hour, 0, 0) : DateTime.MinValue;
        for (int i = 0; i < times.Count && i < temps.Count && i < codes.Count && result.Count < 24; i++)
        {
            if (!DateTime.TryParse(times[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t) || t < from) continue;
            if (temps[i].ValueKind != System.Text.Json.JsonValueKind.Number || codes[i].ValueKind != System.Text.Json.JsonValueKind.Number) continue;
            bool day = i < days.Count && days[i].ValueKind == System.Text.Json.JsonValueKind.Number ? days[i].GetInt32() == 1 : t.Hour is >= 6 and < 18;
            int? chance = i < rain.Count && rain[i].ValueKind == System.Text.Json.JsonValueKind.Number ? (int)Math.Round(rain[i].GetDouble()) : null;
            result.Add(new HourlyPoint(t, temps[i].GetDouble(), codes[i].GetInt32(), day, chance));
        }

        return result;
    }

    private static List<DailyPoint> ParseDaily(System.Text.Json.JsonElement d)
    {
        var result = new List<DailyPoint>();
        List<System.Text.Json.JsonElement> times = Items(d, "time"), max = Items(d, "temperature_2m_max"), min = Items(d, "temperature_2m_min"), codes = Items(d, "weather_code"), rain = Items(d, "precipitation_probability_max");
        for (int i = 0; i < times.Count && i < max.Count && i < min.Count && i < codes.Count && result.Count < 7; i++)
        {
            if (!DateTime.TryParse(times[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t)) continue;
            if (max[i].ValueKind != System.Text.Json.JsonValueKind.Number || min[i].ValueKind != System.Text.Json.JsonValueKind.Number || codes[i].ValueKind != System.Text.Json.JsonValueKind.Number) continue;
            int? chance = i < rain.Count && rain[i].ValueKind == System.Text.Json.JsonValueKind.Number ? (int)Math.Round(rain[i].GetDouble()) : null;
            result.Add(new DailyPoint(t.Date, max[i].GetDouble(), min[i].GetDouble(), codes[i].GetInt32(), chance));
        }

        return result;
    }

    private static DateTime? FirstTime(System.Text.Json.JsonElement daily, string name)
    {
        if (!daily.TryGetProperty(name, out System.Text.Json.JsonElement arr) || arr.ValueKind != System.Text.Json.JsonValueKind.Array || arr.GetArrayLength() == 0) return null;
        return DateTime.TryParse(arr[0].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t) ? t : null;
    }

    public static double ToFahrenheit(double c) => c * 9 / 5 + 32;
}
