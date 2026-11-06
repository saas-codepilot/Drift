using System.Globalization;

namespace MacAerialScreenSaver.Widgets;

/// <summary>Time pieces ready to draw. <see cref="Seconds"/> is empty when seconds are hidden; <see cref="Suffix"/> is empty in 24-hour mode.</summary>
internal readonly record struct TimeParts(string Hours, string Minutes, string Seconds, string Suffix)
{
    /// <summary>"14:05", "14:05:09" or "2:05:09 PM".</summary>
    public string Text => Hours + ":" + Minutes + (Seconds.Length > 0 ? ":" + Seconds : "") + (Suffix.Length > 0 ? " " + Suffix : "");
}

/// <summary>Pure time and date formatting for the clock widgets. No WPF, so it is fully testable.</summary>
internal static class ClockFormatter
{
    /// <summary>Date formats the user can pick (key to .NET format). The weekday is a separate switch.</summary>
    public static readonly IReadOnlyDictionary<string, string> DateFormats = new Dictionary<string, string>
    {
        ["Long"] = "d MMMM yyyy",
        ["US long"] = "MMMM d, yyyy",
        ["Day and month"] = "d MMMM",
        ["Short"] = "dd/MM/yyyy",
        ["US short"] = "MM/dd/yyyy",
        ["ISO"] = "yyyy-MM-dd",
    };

    public static TimeParts Time(DateTime now, bool use24Hour, bool showSeconds, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        string minutes = now.Minute.ToString("00", CultureInfo.InvariantCulture);
        string seconds = showSeconds ? now.Second.ToString("00", CultureInfo.InvariantCulture) : "";
        if (use24Hour)
        {
            return new TimeParts(now.Hour.ToString("00", CultureInfo.InvariantCulture), minutes, seconds, "");
        }

        int h = now.Hour % 12;
        if (h == 0) h = 12;
        string suffix = now.Hour < 12 ? AmPm(culture.DateTimeFormat.AMDesignator, "AM") : AmPm(culture.DateTimeFormat.PMDesignator, "PM");
        return new TimeParts(h.ToString(CultureInfo.InvariantCulture), minutes, seconds, suffix);
    }

    public static string Date(DateTime now, string formatKey, bool showWeekday, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        string format = DateFormats.TryGetValue(formatKey ?? "", out string? f) ? f : DateFormats["Long"];
        string date = now.ToString(format, culture);
        return showWeekday ? now.ToString("dddd", culture) + ", " + date : date;
    }

    /// <summary>Hand angles in degrees clockwise from 12 o'clock.</summary>
    public static (double Hour, double Minute, double Second) AnalogAngles(DateTime now)
    {
        double s = now.Second + now.Millisecond / 1000.0;
        double m = now.Minute + s / 60.0;
        double h = now.Hour % 12 + m / 60.0;
        return (h * 30.0, m * 6.0, s * 6.0);
    }

    private static string AmPm(string designator, string fallback) => string.IsNullOrWhiteSpace(designator) ? fallback : designator;
}
