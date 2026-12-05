using System.Globalization;

namespace Drift.Dynamic;

/// <summary>
/// Quiet Hours: a daily time window (it may cross midnight, such as 22:00 to 07:00) during which the Island's track popups and the extra visual effects
/// (the edge glow, the floating visualizer, the visualizer strip in the Island) stay off. Music, lyrics and the Island itself keep working.
/// </summary>
internal sealed class QuietHoursSettings
{
    public const string DefaultStart = "22:00", DefaultEnd = "07:00";

    public bool Enabled { get; set; }

    /// <summary>Start and end as 24-hour "HH:mm" text.</summary>
    public string Start { get; set; } = DefaultStart;

    public string End { get; set; } = DefaultEnd;

    /// <summary>No track-change popups during quiet hours.</summary>
    public bool MutePopups { get; set; } = true;

    /// <summary>No edge glow, floating visualizer or Island visualizer strip during quiet hours.</summary>
    public bool MuteEffects { get; set; } = true;

    public void Normalize()
    {
        Start = QuietHours.TryParse(Start, out TimeSpan s) ? QuietHours.Format(s) : DefaultStart;
        End = QuietHours.TryParse(End, out TimeSpan e) ? QuietHours.Format(e) : DefaultEnd;
    }
}

internal static class QuietHours
{
    /// <summary>"7:05" or "07:05" (a 24-hour time). Anything else is refused.</summary>
    public static bool TryParse(string? text, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] parts = text.Trim().Split(':');
        if (parts.Length != 2 || parts[0].Length is < 1 or > 2 || parts[1].Length != 2) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int h) || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m)) return false;
        if (h > 23 || m > 59) return false;
        time = new TimeSpan(h, m, 0);
        return true;
    }

    public static string Format(TimeSpan t) => $"{t.Hours:00}:{t.Minutes:00}";

    /// <summary>True when the time of day is inside the window. Start equal to End means no window at all (never quiet), not "all day".</summary>
    public static bool IsActive(QuietHoursSettings q, TimeSpan timeOfDay)
    {
        if (!q.Enabled) return false;
        if (!TryParse(q.Start, out TimeSpan start)) start = new TimeSpan(22, 0, 0);
        if (!TryParse(q.End, out TimeSpan end)) end = new TimeSpan(7, 0, 0);
        if (start == end) return false;
        return start < end ? timeOfDay >= start && timeOfDay < end : timeOfDay >= start || timeOfDay < end;
    }

    public static bool PopupsMuted(QuietHoursSettings q, TimeSpan timeOfDay) => q.MutePopups && IsActive(q, timeOfDay);

    public static bool EffectsMuted(QuietHoursSettings q, TimeSpan timeOfDay) => q.MuteEffects && IsActive(q, timeOfDay);
}

/// <summary>One place that answers "may popups and visual effects show now?" for Quiet Hours and Focus Mode together.</summary>
internal static class EffectsPolicy
{
    /// <summary>Track popups: on in the settings, not during quiet hours, never while Focus Mode is on.</summary>
    public static bool PopupsAllowed(IslandSettings s, FocusMode? focus, DateTime local) =>
        s.TrackPopupEnabled && focus?.Active != true && !QuietHours.PopupsMuted(s.QuietHours, local.TimeOfDay);

    /// <summary>
    /// The extra visual effects. Focus Mode decides while it is on: hidden, or kept (dimmed) when the user chose ambient visuals; that choice is an explicit
    /// one and also wins over Quiet Hours. Otherwise Quiet Hours decides.
    /// </summary>
    public static bool EffectsOff(IslandSettings s, FocusMode? focus, DateTime local)
    {
        if (focus is { Active: true }) return !focus.KeepsAmbient;
        return QuietHours.EffectsMuted(s.QuietHours, local.TimeOfDay);
    }
}
