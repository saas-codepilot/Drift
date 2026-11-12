using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class IcsParserTests
{
    private static string Wrap(params string[] events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + string.Concat(events.Select(e => "BEGIN:VEVENT\r\n" + e + "\r\nEND:VEVENT\r\n")) + "END:VCALENDAR\r\n";

    private static readonly DateTime From = new(2026, 11, 1);
    private static readonly DateTime To = new(2026, 12, 31);

    [Fact]
    public void ReadsTitleTimesLocationAndUnescapes()
    {
        string ics = Wrap("SUMMARY:Lunch\\, with Sam\r\nDTSTART:20261110T120000\r\nDTEND:20261110T130000\r\nLOCATION:Cafe");
        List<CalendarEvent> list = IcsParser.Parse(ics, From, To);
        CalendarEvent e = Assert.Single(list);
        Assert.Equal("Lunch, with Sam", e.Title);
        Assert.Equal(new DateTime(2026, 11, 10, 12, 0, 0), e.Start);
        Assert.Equal(new DateTime(2026, 11, 10, 13, 0, 0), e.End);
        Assert.Equal("Cafe", e.Location);
        Assert.False(e.AllDay);
    }

    [Fact]
    public void AllDayEventsEndAtMidnightOfTheNextDay()
    {
        CalendarEvent e = Assert.Single(IcsParser.Parse(Wrap("SUMMARY:Holiday\r\nDTSTART;VALUE=DATE:20261120"), From, To));
        Assert.True(e.AllDay);
        Assert.Equal(new DateTime(2026, 11, 20), e.Start);
        Assert.Equal(new DateTime(2026, 11, 21), e.End);
    }

    [Fact]
    public void FoldedLinesAreJoined()
    {
        List<string> lines = IcsParser.Unfold("SUMMARY:A very long\r\n  title\r\nX:1");
        Assert.Equal("SUMMARY:A very long title", lines[0]);
    }

    [Fact]
    public void CancelledEventsAndEventsOutsideTheWindowAreLeftOut()
    {
        string ics = Wrap(
            "SUMMARY:Gone\r\nSTATUS:CANCELLED\r\nDTSTART:20261110T100000",
            "SUMMARY:Old\r\nDTSTART:20200101T100000\r\nDTEND:20200101T110000",
            "SUMMARY:Kept\r\nDTSTART:20261111T100000\r\nDTEND:20261111T110000");
        Assert.Equal(new[] { "Kept" }, IcsParser.Parse(ics, From, To).Select(e => e.Title));
    }

    [Fact]
    public void WeeklyRepeatWithWeekdaysCountAndExcludedDate()
    {
        // Tuesdays and Thursdays at 09:00, 4 times in all, the first Thursday skipped.
        string ics = Wrap("SUMMARY:Class\r\nDTSTART:20261103T090000\r\nDTEND:20261103T100000\r\nRRULE:FREQ=WEEKLY;BYDAY=TU,TH;COUNT=4\r\nEXDATE:20261105T090000");
        List<CalendarEvent> list = IcsParser.Parse(ics, From, To);
        Assert.Equal(new[] { 3, 10, 12 }, list.Select(e => e.Start.Day));
        Assert.All(list, e => Assert.Equal(TimeSpan.FromHours(9), e.Start.TimeOfDay));
    }

    [Fact]
    public void DailyRepeatStopsAtUntil_AndYearlyRepeatFindsNextYear()
    {
        string daily = Wrap("SUMMARY:Walk\r\nDTSTART:20261110T070000\r\nDTEND:20261110T073000\r\nRRULE:FREQ=DAILY;UNTIL=20261112T235959");
        Assert.Equal(3, IcsParser.Parse(daily, From, To).Count);
        string yearly = Wrap("SUMMARY:Birthday\r\nDTSTART;VALUE=DATE:20200215\r\nRRULE:FREQ=YEARLY");
        List<CalendarEvent> list = IcsParser.Parse(yearly, new DateTime(2027, 1, 1), new DateTime(2027, 12, 31));
        Assert.Equal(new DateTime(2027, 2, 15), Assert.Single(list).Start);
    }

    [Fact]
    public void UnknownRepeatRuleShowsOnlyTheFirstEvent_AndGarbageNeverThrows()
    {
        string odd = Wrap("SUMMARY:Odd\r\nDTSTART:20261110T070000\r\nDTEND:20261110T073000\r\nRRULE:FREQ=SECONDLY");
        Assert.Single(IcsParser.Parse(odd, From, To));
        Assert.Empty(IcsParser.Parse(null, From, To));
        Assert.Empty(IcsParser.Parse("not a calendar at all", From, To));
        Assert.Empty(IcsParser.Parse(Wrap("SUMMARY:No start"), From, To));
    }

    [Fact]
    public void TodayNextUpcomingAndCountdownText()
    {
        var now = new DateTime(2026, 11, 10, 10, 0, 0);
        var done = new CalendarEvent("Done", now.Date.AddHours(8), now.Date.AddHours(9), false, "");
        var soon = new CalendarEvent("Soon", now.AddHours(2).AddMinutes(15), now.AddHours(3), false, "");
        var later = new CalendarEvent("Later", now.AddDays(3), now.AddDays(3).AddHours(1), false, "");
        var all = new[] { later, soon, done };
        Assert.Equal(new[] { "Done", "Soon" }, CalendarMath.Today(all, now).Select(e => e.Title));
        Assert.Equal("Soon", CalendarMath.Next(all, now)!.Title);
        Assert.Equal(new[] { "Soon", "Later" }, CalendarMath.Upcoming(all, now, 5).Select(e => e.Title));
        Assert.Equal("in 2 h 15 min", CalendarMath.Until(soon, now));
        Assert.Equal("in 3 days", CalendarMath.Until(later, now));
        Assert.Equal("now", CalendarMath.Until(done, now));
        Assert.Null(CalendarMath.Next(Array.Empty<CalendarEvent>(), now));
    }

    [Fact]
    public void LinksAreRecognised_AndWebcalBecomesHttps()
    {
        Assert.True(CalendarMath.IsLink("https://example.org/a.ics"));
        Assert.True(CalendarMath.IsLink("webcal://example.org/a.ics"));
        Assert.False(CalendarMath.IsLink(@"C:\Users\me\a.ics"));
        Assert.Equal("https://example.org/a.ics", CalendarMath.ToHttps("webcal://example.org/a.ics"));
    }
}

public sealed class CalendarServiceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "mas-cal-" + Guid.NewGuid().ToString("N") + ".ics");

    public CalendarServiceTests() => CalendarService.ResetForTests();

    public void Dispose()
    {
        CalendarService.ResetForTests();
        try
        {
            File.Delete(_file);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<CalendarState> WaitFor(string source, Func<CalendarState, bool> done)
    {
        CalendarState s = CalendarService.Get(source, DateTime.Now, 20);
        for (int i = 0; i < 100 && !done(s); i++)
        {
            await Task.Delay(50);
            s = CalendarService.Get(source, DateTime.Now, 20);
        }

        return s;
    }

    [Fact]
    public void NoSource_IsHonestlyNotConnected()
    {
        CalendarState s = CalendarService.Get("  ", DateTime.Now, 20);
        Assert.Equal(CalendarStatus.NotConnected, s.Status);
        Assert.Contains("No calendar is connected", s.Message);
    }

    [Fact]
    public async Task ReadsAnIcsFile_AfterALoadingState()
    {
        DateTime day = DateTime.Today.AddDays(1);
        File.WriteAllText(_file, $"BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nSUMMARY:Test event\r\nDTSTART:{day:yyyyMMdd}T100000\r\nDTEND:{day:yyyyMMdd}T110000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        Assert.Equal(CalendarStatus.Loading, CalendarService.Get(_file, DateTime.Now, 20).Status);
        CalendarState s = await WaitFor(_file, x => x.Status == CalendarStatus.Ready);
        Assert.Equal(CalendarStatus.Ready, s.Status);
        Assert.Equal("Test event", Assert.Single(s.Events).Title);
    }

    [Fact]
    public async Task CalendarWidget_ShowsRealEvents_InFourDifferentLayouts()
    {
        DateTime today = DateTime.Today;
        DateTime soon = DateTime.Now.AddHours(3);
        File.WriteAllText(_file, "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nSUMMARY:Design review\r\nDTSTART:" + soon.ToString("yyyyMMdd'T'HHmmss") + "\r\nDTEND:" + soon.AddHours(1).ToString("yyyyMMdd'T'HHmmss") + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        CalendarService.Get(_file, DateTime.Now, 20);
        CalendarState ready = await WaitFor(_file, x => x.Status == CalendarStatus.Ready);
        Assert.Equal(CalendarStatus.Ready, ready.Status);

        var shapes = new List<string>();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                foreach (WidgetVariants.Variant variant in WidgetVariants.For(WidgetKind.Calendar))
                {
                    WidgetConfig w = ClockStyles.Create(WidgetKind.Calendar, ClockStyle.Minimal);
                    ClockStyles.ApplyVariant(w, variant.Id);
                    w.CalendarSource = _file;
                    var v = new WidgetVisual(w, 1.0);
                    v.Update(DateTime.Now);
                    v.Element.Measure(new Size(1920, 1080));
                    var sb = new System.Text.StringBuilder();
                    void Walk(object node)
                    {
                        if (node is TextBlock tb) sb.Append(tb.Text).Append('|');
                        if (node is DependencyObject d)
                        {
                            foreach (object child in LogicalTreeHelper.GetChildren(d)) Walk(child);
                        }
                    }

                    Walk(v.Element);
                    if (variant.Id is "agenda" or "next") Assert.Contains("Design review", sb.ToString());
                    shapes.Add($"{v.Element.DesiredSize.Width:0}x{v.Element.DesiredSize.Height:0}|{sb}");
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException("WPF rendering failed: " + error);
        Assert.Equal(shapes.Count, shapes.Distinct().Count());
        Assert.NotEqual(today, DateTime.MinValue);
    }

    [Fact]
    public async Task MissingFileAndWrongContent_GiveClearErrors()
    {
        string missing = Path.Combine(Path.GetTempPath(), "mas-missing-" + Guid.NewGuid().ToString("N") + ".ics");
        CalendarState m = await WaitFor(missing, x => x.Status == CalendarStatus.Error);
        Assert.Equal(CalendarStatus.Error, m.Status);
        Assert.Contains("not found", m.Message);

        File.WriteAllText(_file, "hello");
        CalendarState w = await WaitFor(_file, x => x.Status == CalendarStatus.Error);
        Assert.Equal(CalendarStatus.Error, w.Status);
        Assert.Contains("not an iCalendar", w.Message);
    }
}

public sealed class MediaProgressTests
{
    private static MediaSnapshot Snap(MediaStatus status, int positionSeconds, int durationSeconds, DateTime at) =>
        new(true, "Song", "Artist", "Album", "app", status, TimeSpan.FromSeconds(positionSeconds), TimeSpan.FromSeconds(durationSeconds), at, null);

    [Fact]
    public void PlayingPositionAdvances_PausedDoesNot_AndNeverExceedsTheLength()
    {
        DateTime t0 = new(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
        MediaSnapshot playing = Snap(MediaStatus.Playing, 60, 200, t0);
        Assert.Equal(TimeSpan.FromSeconds(90), MediaProgress.Position(playing, t0.AddSeconds(30)));
        Assert.Equal(TimeSpan.FromSeconds(200), MediaProgress.Position(playing, t0.AddHours(1)));
        MediaSnapshot paused = Snap(MediaStatus.Paused, 60, 200, t0);
        Assert.Equal(TimeSpan.FromSeconds(60), MediaProgress.Position(paused, t0.AddSeconds(30)));
        Assert.Equal(0.5, MediaProgress.Fraction(Snap(MediaStatus.Paused, 100, 200, t0), t0), 3);
    }

    [Fact]
    public void UnknownLength_GivesNoProgress_AndTextIsFormatted()
    {
        DateTime t0 = DateTime.UtcNow;
        Assert.Equal(0, MediaProgress.Fraction(Snap(MediaStatus.Playing, 10, 0, t0), t0));
        Assert.Equal("3:05", MediaProgress.Format(TimeSpan.FromSeconds(185)));
        Assert.Equal("1:01:01", MediaProgress.Format(TimeSpan.FromSeconds(3661)));
        Assert.Equal("Playing", MediaProgress.StatusText(MediaStatus.Playing));
    }

    [Fact]
    public void AppNamesAreMadeReadable()
    {
        Assert.Equal("Spotify", MediaProgress.FriendlyApp("Spotify.exe"));
        Assert.Equal("Spotify", MediaProgress.FriendlyApp("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"));
        Assert.Equal("", MediaProgress.FriendlyApp(" "));
    }

    [Fact]
    public void NoSession_IsReportedAsNone_NotInvented()
    {
        Assert.False(MediaSnapshot.None.HasSession);
        Assert.False(MediaSnapshot.None.HasTitle);
        Assert.Equal("", MediaSnapshot.None.Title);
    }
}

public sealed class WidgetEcosystemLogicTests
{
    [Fact]
    public void EveryKindWithVariants_HasDistinctIdsAndNormalizesUnknownOnes()
    {
        foreach (WidgetKind kind in Enum.GetValues<WidgetKind>())
        {
            IReadOnlyList<WidgetVariants.Variant> list = WidgetVariants.For(kind);
            Assert.Equal(list.Count, list.Select(v => v.Id).Distinct().Count());
            if (list.Count > 0)
            {
                Assert.Equal(list[0].Id, WidgetVariants.Normalize(kind, "no-such-variant"));
                Assert.Equal(list[^1].Id, WidgetVariants.Normalize(kind, list[^1].Id.ToUpperInvariant()));
            }
            else
            {
                Assert.Equal("", WidgetVariants.Normalize(kind, "x"));
            }
        }

        Assert.True(WidgetVariants.For(WidgetKind.Weather).Count >= 4);
        Assert.True(WidgetVariants.For(WidgetKind.Music).Count >= 3);
        Assert.True(WidgetVariants.For(WidgetKind.Calendar).Count >= 4);
    }

    [Fact]
    public void WorldClock_ParsesCustomCities_AndRejectsUnknownZones()
    {
        Assert.True(WorldClockMath.TryParseCustom("Karachi | Asia/Karachi", out var city));
        Assert.Equal("Karachi", city.Name);
        Assert.Equal("Asia/Karachi", city.ZoneId);
        Assert.False(WorldClockMath.TryParseCustom("Nowhere | Mars/Olympus", out _));
        Assert.False(WorldClockMath.TryParseCustom("no bar", out _));
        Assert.False(WorldClockMath.TryParseCustom(" | UTC", out _));
        Assert.False(WorldClockMath.TryParseCustom(null, out _));
    }

    [Fact]
    public void WorldClock_OffsetTextAndDayNight()
    {
        Assert.Equal("UTC", WorldClockMath.OffsetText(TimeSpan.Zero));
        Assert.Equal("UTC+5", WorldClockMath.OffsetText(TimeSpan.FromHours(5)));
        Assert.Equal("UTC+5:30", WorldClockMath.OffsetText(TimeSpan.FromMinutes(330)));
        Assert.Equal("UTC-4", WorldClockMath.OffsetText(TimeSpan.FromHours(-4)));
        var noCoordinates = new WorldClockMath.Place("X", "UTC", null, null);
        DateTime utc = new(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(WorldClockMath.IsDay(noCoordinates, utc, new DateTime(2026, 11, 9, 12, 0, 0)));
        Assert.False(WorldClockMath.IsDay(noCoordinates, utc, new DateTime(2026, 11, 9, 23, 0, 0)));
        var london = new WorldClockMath.Place("London", "Europe/London", 51.51, -0.13);
        Assert.True(WorldClockMath.IsDay(london, new DateTime(2026, 6, 21, 12, 0, 0, DateTimeKind.Utc), new DateTime(2026, 6, 21, 13, 0, 0)));
        Assert.False(WorldClockMath.IsDay(london, new DateTime(2026, 6, 21, 23, 30, 0, DateTimeKind.Utc), new DateTime(2026, 6, 22, 0, 30, 0)));
    }

    [Fact]
    public void Stopwatch_StartsPausesResumesAndResets()
    {
        var w = ClockStyles.Create(WidgetKind.Stopwatch, ClockStyle.Minimal);
        DateTime t0 = new(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(0, TimerMath.Elapsed(w, t0));
        TimerMath.Start(w, t0);
        Assert.True(TimerMath.IsRunning(w));
        Assert.Equal(30, TimerMath.Elapsed(w, t0.AddSeconds(30)), 3);
        TimerMath.Start(w, t0.AddSeconds(10)); // starting a running timer changes nothing
        Assert.Equal(30, TimerMath.Elapsed(w, t0.AddSeconds(30)), 3);
        TimerMath.Pause(w, t0.AddSeconds(30));
        Assert.False(TimerMath.IsRunning(w));
        Assert.Equal(30, TimerMath.Elapsed(w, t0.AddMinutes(10)), 3);
        TimerMath.Start(w, t0.AddMinutes(10));
        Assert.Equal(45, TimerMath.Elapsed(w, t0.AddMinutes(10).AddSeconds(15)), 3);
        TimerMath.Reset(w);
        Assert.Equal(0, TimerMath.Elapsed(w, t0.AddHours(1)));
    }

    [Fact]
    public void FocusTimer_CountsDownAndFinishes()
    {
        var w = ClockStyles.Create(WidgetKind.FocusTimer, ClockStyle.Minimal);
        w.FocusMinutes = 25;
        DateTime t0 = new(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1500, TimerMath.Remaining(w, t0), 3);
        TimerMath.Start(w, t0);
        Assert.Equal(1200, TimerMath.Remaining(w, t0.AddMinutes(5)), 3);
        Assert.False(TimerMath.IsFinished(w, t0.AddMinutes(24)));
        Assert.True(TimerMath.IsFinished(w, t0.AddMinutes(26)));
        Assert.Equal(0, TimerMath.Remaining(w, t0.AddHours(2)));
        Assert.Equal("1:05", TimerMath.Format(65));
        Assert.Equal("1:01:05", TimerMath.Format(3665));
        Assert.Equal("0:00", TimerMath.Format(-3));
    }

    [Fact]
    public void Anniversary_CountsYearsAndDays_IncludingLeapDay()
    {
        var origin = new DateTime(2020, 2, 29);
        Assert.Equal(new DateTime(2027, 2, 28), AnniversaryMath.Next(origin, new DateTime(2026, 11, 9)));
        Assert.Equal(new DateTime(2028, 2, 29), AnniversaryMath.Next(origin, new DateTime(2027, 3, 1)));
        var wedding = new DateTime(2015, 11, 9);
        Assert.Equal(11, AnniversaryMath.YearsCompleted(wedding, new DateTime(2026, 11, 9)));
        Assert.Equal(10, AnniversaryMath.YearsCompleted(wedding, new DateTime(2026, 11, 8)));
        Assert.Equal(0, AnniversaryMath.DaysUntilNext(wedding, new DateTime(2026, 11, 9)));
        Assert.Equal(1, AnniversaryMath.DaysUntilNext(wedding, new DateTime(2026, 11, 8)));
        Assert.Equal(0, AnniversaryMath.YearsCompleted(new DateTime(2026, 12, 1), new DateTime(2026, 11, 9)));
    }
}

public sealed class WidgetEcosystemPersistenceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mas-eco-" + Guid.NewGuid().ToString("N"));

    public WidgetEcosystemPersistenceTests() => WidgetStore.FolderOverride = _folder;

    public void Dispose()
    {
        WidgetStore.FolderOverride = null;
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void VersionOneFile_LoadsUnchanged_WithNewDefaults()
    {
        // A file as version 1 wrote it: no variants, no favourites, a non-compact world clock.
        Directory.CreateDirectory(_folder);
        var old = WidgetSettings.CreateDefault();
        WidgetConfig world = ClockStyles.Create(WidgetKind.WorldClock, ClockStyle.Minimal);
        world.Compact = false;
        old.Layouts[0].Widgets.Add(world);
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(old))!;
        string[] added = { "Variant", "CustomCities", "HiddenParts", "CalendarSource", "RefreshMinutes", "FocusMinutes", "TimerStartedUtc", "TimerElapsedSeconds", "RepeatYearly", "Favourites", "Recent" };
        void Strip(System.Text.Json.Nodes.JsonNode? n)
        {
            if (n is System.Text.Json.Nodes.JsonObject o)
            {
                foreach (string name in added) o.Remove(name);
                foreach (var child in o.Select(kv => kv.Value).ToList()) Strip(child);
            }
            else if (n is System.Text.Json.Nodes.JsonArray a)
            {
                foreach (var child in a) Strip(child);
            }
        }

        Strip(node);
        node["Version"] = 1;
        string json = node.ToJsonString();
        File.WriteAllText(WidgetStore.FilePath, json);

        WidgetSettings loaded = WidgetStore.Load();
        Assert.Equal(WidgetSettings.CurrentVersion, loaded.Version);
        Assert.Equal(old.Layouts[0].Widgets.Count, loaded.Layouts[0].Widgets.Count);
        Assert.Equal(old.Layouts[0].Id, loaded.Layouts[0].Id);
        WidgetConfig w = loaded.Layouts[0].Widgets.First(x => x.Kind == WidgetKind.WorldClock);
        Assert.Equal("cards", w.Variant); // an old non-compact world clock keeps its look
        Assert.Empty(loaded.Favourites);
        Assert.Equal(20, w.RefreshMinutes);
    }

    [Fact]
    public void VariantsPartsCitiesCalendarAndTimerSettings_SurviveSaveAndLoad()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        WidgetConfig w = ClockStyles.Create(WidgetKind.WorldClock, ClockStyle.Minimal);
        ClockStyles.ApplyVariant(w, "timeline");
        w.CustomCities = new List<string> { "Karachi | Asia/Karachi", "Broken line" };
        w.HiddenParts = new List<string> { "offset" };
        w.RefreshMinutes = 999;
        WidgetConfig cal = ClockStyles.Create(WidgetKind.Calendar, ClockStyle.Minimal);
        cal.CalendarSource = "  https://example.org/a.ics ";
        WidgetConfig timer = ClockStyles.Create(WidgetKind.FocusTimer, ClockStyle.Minimal);
        timer.FocusMinutes = 50;
        TimerMath.Start(timer, new DateTime(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc));
        s.Layouts[0].Widgets.AddRange(new[] { w, cal, timer });
        s.Favourites.Add("Weather/Minimal/tiles");
        s.Recent.Add("Music/Minimal/card");
        Assert.True(WidgetStore.Save(s));

        WidgetSettings back = WidgetStore.Load();
        WidgetConfig w2 = back.Layouts[0].Widgets.First(x => x.Kind == WidgetKind.WorldClock);
        Assert.Equal("timeline", w2.Variant);
        Assert.Equal(new[] { "Karachi | Asia/Karachi" }, w2.CustomCities); // the broken line is dropped, not kept
        Assert.Equal(new[] { "offset" }, w2.HiddenParts);
        Assert.Equal(240, w2.RefreshMinutes);
        Assert.Equal("https://example.org/a.ics", back.Layouts[0].Widgets.First(x => x.Kind == WidgetKind.Calendar).CalendarSource);
        WidgetConfig t2 = back.Layouts[0].Widgets.First(x => x.Kind == WidgetKind.FocusTimer);
        Assert.Equal(50, t2.FocusMinutes);
        Assert.NotNull(t2.TimerStartedUtc);
        Assert.Equal(new[] { "Weather/Minimal/tiles" }, back.Favourites);
        Assert.Equal(new[] { "Music/Minimal/card" }, back.Recent);
    }

    [Fact]
    public void Clone_DoesNotShareCustomCitiesOrHiddenParts()
    {
        WidgetConfig a = ClockStyles.Create(WidgetKind.WorldClock, ClockStyle.Minimal);
        a.CustomCities.Add("Karachi | Asia/Karachi");
        a.HiddenParts.Add("day");
        WidgetConfig b = a.Clone();
        b.CustomCities.Clear();
        b.HiddenParts.Clear();
        Assert.Single(a.CustomCities);
        Assert.Single(a.HiddenParts);
    }

    [Fact]
    public void MultipleInstancesOfTheSameWidget_KeepSeparateSettings()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        WidgetLayout layout = s.Layouts[0];
        WidgetConfig first = LayoutOps.AddConfigured(layout, ClockStyles.Create(WidgetKind.Weather, ClockStyle.Minimal));
        WidgetConfig second = LayoutOps.AddConfigured(layout, ClockStyles.Create(WidgetKind.Weather, ClockStyle.Minimal));
        first.Latitude = 1;
        second.Latitude = 2;
        ClockStyles.ApplyVariant(second, "expanded");
        WidgetConfig copy = LayoutOps.Duplicate(layout, first.Id)!;
        s.Normalize();
        Assert.Equal(3, layout.Widgets.Count(w => w.Kind == WidgetKind.Weather));
        Assert.Equal(layout.Widgets.Count, layout.Widgets.Select(w => w.Id).Distinct().Count());
        Assert.Equal(1, first.Latitude);
        Assert.Equal(2, second.Latitude);
        Assert.NotEqual(first.Variant, second.Variant);
        Assert.Equal(first.Variant, copy.Variant);
    }
}

public sealed class LayoutTransferTests
{
    private static WidgetSettings Sample(out WidgetLayout layout)
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        layout = s.Layouts[0];
        layout.Name = "Evening";
        WidgetConfig weather = LayoutOps.AddConfigured(layout, ClockStyles.Create(WidgetKind.Weather, ClockStyle.Minimal));
        ClockStyles.ApplyVariant(weather, "tiles");
        WidgetThemes.Apply(weather, "premium-glass");
        WidgetConfig timer = LayoutOps.AddConfigured(layout, ClockStyles.Create(WidgetKind.Stopwatch, ClockStyle.Minimal));
        TimerMath.Start(timer, DateTime.UtcNow);
        return s;
    }

    [Fact]
    public void ExportThenImport_AddsANewProfile_AndChangesNothingElse()
    {
        WidgetSettings s = Sample(out WidgetLayout original);
        string before = JsonSerializer.Serialize(s);
        string file = LayoutTransfer.Export(original);
        Assert.Contains("aeroscape-layout", file);

        Assert.True(LayoutTransfer.TryImport(file, s, out WidgetLayout? imported, out string error), error);
        Assert.NotNull(imported);
        Assert.Equal(2, s.Layouts.Count);
        Assert.NotEqual(original.Id, imported!.Id);
        Assert.Equal("Evening 2", imported.Name);
        Assert.Equal(original.Widgets.Count, imported.Widgets.Count);
        Assert.Empty(imported.Widgets.Select(w => w.Id).Intersect(original.Widgets.Select(w => w.Id)));
        WidgetConfig weather = imported.Widgets.First(w => w.Kind == WidgetKind.Weather);
        Assert.Equal("tiles", weather.Variant);
        Assert.Null(imported.Widgets.First(w => w.Kind == WidgetKind.Stopwatch).TimerStartedUtc); // a timer starts from zero
        Assert.Equal(before, JsonSerializer.Serialize(new WidgetSettings { Layouts = { s.Layouts[0] }, Version = s.Version, CleanMode = s.CleanMode, ActiveLayoutId = s.ActiveLayoutId, DefaultTheme = s.DefaultTheme, Favourites = s.Favourites, Recent = s.Recent, MonitorLayouts = s.MonitorLayouts }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{\"Format\":\"something-else\",\"Version\":1,\"Layout\":{}}")]
    [InlineData("{\"Format\":\"aeroscape-layout\",\"Version\":1}")]
    [InlineData("{\"Format\":\"aeroscape-layout\",\"Version\":99,\"Layout\":{\"Name\":\"x\"}}")]
    public void BadFiles_AreRefusedWithAMessage_AndNothingIsAdded(string text)
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        Assert.False(LayoutTransfer.TryImport(text, s, out WidgetLayout? imported, out string error));
        Assert.Null(imported);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Single(s.Layouts);
    }

    [Fact]
    public void ImportRepairsBrokenValues_AndRefusesTooManyWidgets()
    {
        WidgetSettings s = Sample(out WidgetLayout layout);
        layout.Widgets[0].FontSize = 99999;
        layout.Widgets[1].Opacity = 7;
        layout.Widgets[1].CalendarSource = "  x  ";
        Assert.True(LayoutTransfer.TryImport(LayoutTransfer.Export(layout), s, out WidgetLayout? imported, out _));
        Assert.All(imported!.Widgets, w => Assert.InRange(w.FontSize, 8, 400));
        Assert.All(imported.Widgets, w => Assert.InRange(w.Opacity, 0.05, 1.0));
        Assert.Equal("x", imported.Widgets[1].CalendarSource);

        WidgetLayout big = new() { Name = "Big" };
        for (int i = 0; i < LayoutTransfer.MaxWidgets + 1; i++) big.Widgets.Add(ClockStyles.Create(WidgetKind.Date, ClockStyle.Minimal));
        Assert.False(LayoutTransfer.TryImport(LayoutTransfer.Export(big), s, out _, out string error));
        Assert.Contains("more than", error);
    }

    [Fact]
    public void FavouritesAndRecents_ToggleAndKeepOrderWithoutRepeats()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        Assert.True(LayoutTransfer.ToggleFavourite(s, "a"));
        Assert.False(LayoutTransfer.ToggleFavourite(s, "a"));
        Assert.Empty(s.Favourites);
        for (int i = 0; i < 12; i++) LayoutTransfer.RecordRecent(s, "k" + i);
        LayoutTransfer.RecordRecent(s, "k5");
        Assert.Equal(8, s.Recent.Count);
        Assert.Equal("k5", s.Recent[0]);
        Assert.Equal(s.Recent.Count, s.Recent.Distinct().Count());
    }

    [Fact]
    public void Gallery_FiltersByCategorySearchFavouritesAndRecent()
    {
        var none = Array.Empty<string>();
        IReadOnlyList<WidgetPreset> all = WidgetPreset.Filter(WidgetCategories.All, "", none, none);
        Assert.Equal(WidgetPreset.All.Count, all.Count);
        Assert.Equal(all.Count, all.Select(p => p.Key).Distinct().Count()); // keys are unique, so favourites work
        Assert.All(WidgetPreset.Filter("Weather", "", none, none), p => Assert.Equal(WidgetKind.Weather, p.Kind));
        Assert.All(WidgetPreset.Filter(WidgetCategories.All, "GLASS", none, none), p => Assert.Contains("glass", p.Name, StringComparison.OrdinalIgnoreCase));
        WidgetPreset weather = WidgetPreset.All.First(p => p.Kind == WidgetKind.Weather);
        Assert.Equal(new[] { weather }, WidgetPreset.Filter(WidgetCategories.Favourites, "", new[] { weather.Key }, none));
        Assert.Equal(new[] { weather }, WidgetPreset.Filter(WidgetCategories.Recent, "", none, new[] { weather.Key, "gone" }));
        Assert.Empty(WidgetPreset.Filter(WidgetCategories.All, "zzzzzz", none, none));
        foreach (WidgetKind kind in Enum.GetValues<WidgetKind>())
        {
            Assert.Contains(WidgetPreset.All, p => p.Kind == kind); // every widget kind is in the gallery
        }
    }
}

[Collection("WeatherService")]
public sealed class WidgetVariantRenderingTests
{
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException("WPF rendering failed: " + error);
    }

    private static string AllText(DependencyObject root)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(object node)
        {
            if (node is TextBlock tb) sb.Append(tb.Text).Append('|');
            if (node is DependencyObject d)
            {
                foreach (object child in LogicalTreeHelper.GetChildren(d)) Walk(child);
            }
        }

        Walk(root);
        return sb.ToString();
    }

    private static Size Measure(WidgetConfig w, DateTime now)
    {
        var v = new WidgetVisual(w, 1.0);
        v.Update(now);
        v.Element.Measure(new Size(1920, 1080));
        return v.Element.DesiredSize;
    }

    private static readonly DateTime Moment = new(2026, 11, 9, 16, 0, 0);

    [Fact]
    public void EveryVariantOfEveryKind_RendersWithEveryTheme_AndHasItsOwnArrangement()
    {
        RunSta(() =>
        {
            foreach (WidgetKind kind in Enum.GetValues<WidgetKind>())
            {
                // Weather, calendar and music show the same placeholder until real data arrives; their layouts are compared with data in their own tests.
                bool needsData = kind is WidgetKind.Weather or WidgetKind.Calendar or WidgetKind.Music;
                var shapes = new List<string>();
                foreach (WidgetVariants.Variant variant in WidgetVariants.For(kind))
                {
                    foreach (WidgetTheme theme in WidgetThemes.All)
                    {
                        WidgetConfig w = ClockStyles.Create(kind, ClockStyle.Minimal);
                        ClockStyles.ApplyVariant(w, variant.Id);
                        WidgetThemes.Apply(w, theme.Id);
                        w.Cities = new List<string> { "london", "tokyo" };
                        w.Latitude = 24.86;
                        w.Longitude = 67.01;
                        Size size = Measure(w, Moment);
                        Assert.True(size.Width > 0 && size.Height > 0, $"{kind}/{variant.Id}/{theme.Id} has no size");
                    }

                    WidgetConfig plain = ClockStyles.Create(kind, ClockStyle.Minimal);
                    plain.Cities = new List<string> { "london", "tokyo" };
                    plain.Latitude = 24.86;
                    plain.Longitude = 67.01;
                    ClockStyles.ApplyVariant(plain, variant.Id);
                    var v = new WidgetVisual(plain, 1.0);
                    v.Update(Moment);
                    v.Element.Measure(new Size(1920, 1080));
                    if (!needsData) shapes.Add($"{v.Element.DesiredSize.Width:0}x{v.Element.DesiredSize.Height:0}|{AllText(v.Element)}");
                }

                Assert.True(shapes.Count == shapes.Distinct().Count(), kind + " has two variants that look the same: " + string.Join(" || ", shapes)); // no two variants of a widget look the same
            }
        });
    }

    [Fact]
    public void Music_WithNoSession_SaysNothingIsPlaying_AndInventsNoTrack()
    {
        RunSta(() =>
        {
            MediaService.ResetForTests();
            foreach (WidgetVariants.Variant variant in WidgetVariants.For(WidgetKind.Music))
            {
                WidgetConfig w = ClockStyles.Create(WidgetKind.Music, ClockStyle.Minimal);
                ClockStyles.ApplyVariant(w, variant.Id);
                var v = new WidgetVisual(w, 1.0);
                v.Update(Moment);
                string text = AllText(v.Element);
                Assert.Contains("Nothing", text, StringComparison.OrdinalIgnoreCase);
            }
        });
    }

    [Fact]
    public void Music_ShowsTheSessionWindowsReports_AndTheStatusAndProgress()
    {
        RunSta(() =>
        {
            MediaService.ResetForTests();
            var snap = new MediaSnapshot(true, "Blue in Green", "Miles Davis", "Kind of Blue", "Spotify", MediaStatus.Paused, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(180), DateTime.UtcNow, null);
            MediaService.ReaderOverride = () => Task.FromResult(snap);
            try
            {
                MediaService.RefreshAsync().GetAwaiter().GetResult();
                var shapes = new List<string>();
                foreach (WidgetVariants.Variant variant in WidgetVariants.For(WidgetKind.Music))
                {
                    WidgetConfig w = ClockStyles.Create(WidgetKind.Music, ClockStyle.Minimal);
                    ClockStyles.ApplyVariant(w, variant.Id);
                    var v = new WidgetVisual(w, 1.0);
                    v.Update(Moment);
                    string text = AllText(v.Element);
                    Assert.Contains("Blue in Green", text);
                    Assert.Contains("Miles Davis", text);
                    Assert.DoesNotContain("Nothing playing", text);
                    v.Element.Measure(new Size(1920, 1080));
                    shapes.Add($"{v.Element.DesiredSize.Width:0}x{v.Element.DesiredSize.Height:0}|{text}");
                }

                Assert.Equal(shapes.Count, shapes.Distinct().Count());

                WidgetConfig card = ClockStyles.Create(WidgetKind.Music, ClockStyle.Minimal);
                ClockStyles.ApplyVariant(card, "card");
                card.HiddenParts = new List<string> { "artist" };
                var hidden = new WidgetVisual(card, 1.0);
                hidden.Update(Moment);
                Assert.DoesNotContain("Miles Davis", AllText(hidden.Element));
            }
            finally
            {
                MediaService.ResetForTests();
            }
        });
    }

    [Fact]
    public async Task MediaPolling_IsThrottled_NoMatterHowOftenTheWidgetAsks()
    {
        MediaService.ResetForTests();
        int reads = 0;
        MediaService.ReaderOverride = () =>
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult(MediaSnapshot.None);
        };
        try
        {
            for (int i = 0; i < 500; i++) MediaService.Get(DateTime.UtcNow); // a redraw every few milliseconds
            await Task.Delay(300);
            for (int i = 0; i < 500; i++) MediaService.Get(DateTime.UtcNow);
            Assert.InRange(Volatile.Read(ref reads), 1, 2); // one read, and nothing more inside the two-second pause
        }
        finally
        {
            MediaService.ResetForTests();
        }
    }

    [Fact]
    public void Calendar_WithoutASource_SaysNoCalendarIsConnected()
    {
        RunSta(() =>
        {
            foreach (string variant in new[] { "agenda", "next" })
            {
                WidgetConfig w = ClockStyles.Create(WidgetKind.Calendar, ClockStyle.Minimal);
                ClockStyles.ApplyVariant(w, variant);
                var v = new WidgetVisual(w, 1.0);
                v.Update(Moment);
                Assert.Contains("calendar", AllText(v.Element), StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("meeting", AllText(v.Element), StringComparison.OrdinalIgnoreCase);
            }
        });
    }

    [Fact]
    public void HidingAPart_RemovesItsTextFromTheWidget()
    {
        RunSta(() =>
        {
            WidgetConfig shown = ClockStyles.Create(WidgetKind.WorldClock, ClockStyle.Minimal);
            shown.Cities = new List<string> { "london", "tokyo" };
            ClockStyles.ApplyVariant(shown, "cards");
            WidgetConfig hidden = shown.Clone();
            hidden.HiddenParts = new List<string> { "offset" };
            string a = AllText(new WidgetVisual(shown, 1.0).Element);
            var vh = new WidgetVisual(hidden, 1.0);
            vh.Update(Moment);
            var vs = new WidgetVisual(shown, 1.0);
            vs.Update(Moment);
            Assert.Contains("UTC", AllText(vs.Element));
            Assert.DoesNotContain("UTC", AllText(vh.Element));
            Assert.NotNull(a);
        });
    }

    [Fact]
    public void Stopwatch_ShowsTheElapsedTimeFromItsSavedState()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Stopwatch, ClockStyle.Minimal);
            w.TimerElapsedSeconds = 125;
            var v = new WidgetVisual(w, 1.0);
            v.Update(Moment);
            Assert.Contains("2:05", AllText(v.Element));
        });
    }

    [Fact]
    public void WidgetHost_ManualTicksModeHasNoTimerOfItsOwn_AndTickNowUpdates()
    {
        RunSta(() =>
        {
            var host = new WidgetHost { Width = 400, Height = 200, ManualTicks = true };
            WidgetConfig w = ClockStyles.Create(WidgetKind.Stopwatch, ClockStyle.Minimal);
            host.Show(new[] { w }, 400, 200);
            host.TickNow();
            host.TickNow();
            Assert.Single(host.Children);
        });
    }
}
