using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class SolarTimesTests
{
    [Fact]
    public void London_SummerSolstice_MatchesPublishedTimesWithinFiveMinutes()
    {
        // Published for 21 June at London: sunrise about 04:43 BST (03:43 UTC), sunset about 21:21 BST (20:21 UTC).
        SolarTimes.Result r = SolarTimes.Compute(new DateTime(2026, 6, 21, 12, 0, 0, DateTimeKind.Utc), 51.51, -0.13);
        Assert.NotNull(r.Sunrise);
        Assert.NotNull(r.Sunset);
        Assert.InRange(Math.Abs((r.Sunrise!.Value - new DateTime(2026, 6, 21, 3, 43, 0, DateTimeKind.Utc)).TotalMinutes), 0, 5);
        Assert.InRange(Math.Abs((r.Sunset!.Value - new DateTime(2026, 6, 21, 20, 21, 0, DateTimeKind.Utc)).TotalMinutes), 0, 5);
        Assert.True(r.EveningGoldenStart < r.Sunset && r.EveningGoldenStart > new DateTime(2026, 6, 21, 17, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Equator_AtTheEquinox_HasTwelveHoursOfDaylight()
    {
        SolarTimes.Result r = SolarTimes.Compute(new DateTime(2026, 3, 20, 12, 0, 0, DateTimeKind.Utc), 0, 0);
        double hours = (r.Sunset!.Value - r.Sunrise!.Value).TotalHours;
        Assert.InRange(hours, 11.9, 12.2);
    }

    [Fact]
    public void FarNorth_InSummerAndWinter_HasPolarDayAndNight()
    {
        SolarTimes.Result summer = SolarTimes.Compute(new DateTime(2026, 6, 21, 12, 0, 0, DateTimeKind.Utc), 78.2, 15.6);
        Assert.True(summer.PolarDay);
        Assert.Null(summer.Sunrise);
        SolarTimes.Result winter = SolarTimes.Compute(new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc), 78.2, 15.6);
        Assert.True(winter.PolarNight);
        Assert.Equal("The sun does not rise today", DaylightText.Remaining(new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc), winter));
    }

    [Fact]
    public void DaylightText_DescribesBeforeDuringAndAfter()
    {
        SolarTimes.Result r = SolarTimes.Compute(new DateTime(2026, 6, 21, 12, 0, 0, DateTimeKind.Utc), 51.51, -0.13);
        Assert.StartsWith("Sunrise in", DaylightText.Remaining(new DateTime(2026, 6, 21, 1, 0, 0, DateTimeKind.Utc), r));
        Assert.EndsWith("of daylight left", DaylightText.Remaining(new DateTime(2026, 6, 21, 12, 0, 0, DateTimeKind.Utc), r));
        Assert.Equal("The sun has set", DaylightText.Remaining(new DateTime(2026, 6, 21, 23, 0, 0, DateTimeKind.Utc), r));
        Assert.Equal("1 h 30 min", DaylightText.Span(TimeSpan.FromMinutes(90)));
    }
}

[Collection("WeatherService")]
public sealed class WidgetLogicTests
{
    [Fact]
    public void WordClock_SaysTheTimeInWords()
    {
        Assert.Equal("It's two o'clock", WordClock.Words(new DateTime(2026, 1, 1, 14, 0, 5)));
        Assert.Equal("It's half past ten", WordClock.Words(new DateTime(2026, 1, 1, 10, 31, 0)));
        Assert.Equal("It's quarter to eleven", WordClock.Words(new DateTime(2026, 1, 1, 10, 44, 0)));
        Assert.Equal("It's five to one", WordClock.Words(new DateTime(2026, 1, 1, 12, 56, 0)));
        Assert.Equal("It's twelve o'clock", WordClock.Words(new DateTime(2026, 1, 1, 11, 58, 0)));
    }

    [Fact]
    public void Countdown_ParsesAndSplitsTheTimeLeft()
    {
        Assert.True(CountdownMath.TryParse("2027-01-01 00:00", out DateTime a));
        Assert.True(CountdownMath.TryParse("2027-01-01", out DateTime b));
        Assert.Equal(a, b);
        Assert.False(CountdownMath.TryParse("next friday", out _));
        Assert.False(CountdownMath.TryParse("", out _));
        (int d, int h, int m, bool passed) = CountdownMath.Remaining(new DateTime(2026, 11, 10, 15, 30, 0), new DateTime(2026, 11, 7, 13, 0, 0));
        Assert.Equal((3, 2, 30, false), (d, h, m, passed));
        Assert.True(CountdownMath.Remaining(new DateTime(2026, 11, 1), new DateTime(2026, 11, 7)).Passed);
    }

    [Fact]
    public void Quotes_ParseCustomLines_AndRotateOnSchedule()
    {
        List<QuoteBook.Quote> custom = QuoteBook.ParseCustom("Stay curious | Me\n\n  Just text  \n");
        Assert.Equal(2, custom.Count);
        Assert.Equal("Me", custom[0].Author);
        Assert.Equal("Just text", custom[1].Text);
        Assert.Equal("", custom[1].Author);

        Assert.Equal(QuoteBook.BuiltIn.Count, QuoteBook.Active(true, "").Count);
        Assert.Equal(2, QuoteBook.Active(false, "a\nb").Count);
        Assert.Equal(QuoteBook.BuiltIn.Count, QuoteBook.Active(false, "").Count); // nothing of the user's own: falls back to the built-in set

        var quotes = QuoteBook.BuiltIn;
        var noon = new DateTime(2026, 11, 7, 12, 0, 0);
        Assert.Equal(QuoteBook.Pick(quotes, noon, 0), QuoteBook.Pick(quotes, noon.AddHours(5), 0));       // daily: same all day
        Assert.NotEqual(QuoteBook.Pick(quotes, noon, 0), QuoteBook.Pick(quotes, noon.AddDays(1), 0));
        Assert.Equal(QuoteBook.Pick(quotes, noon, 30), QuoteBook.Pick(quotes, noon.AddMinutes(10), 30)); // same half hour
        Assert.NotEqual(QuoteBook.Pick(quotes, noon, 30), QuoteBook.Pick(quotes, noon.AddMinutes(35), 30));
        Assert.Null(QuoteBook.Pick(new List<QuoteBook.Quote>(), noon, 30));
    }

    [Fact]
    public void QuoteBook_EveryBuiltInQuoteHasTextAndAnAuthor()
    {
        foreach (QuoteBook.Quote q in QuoteBook.BuiltIn)
        {
            Assert.False(string.IsNullOrWhiteSpace(q.Text));
            Assert.False(string.IsNullOrWhiteSpace(q.Author));
        }
    }

    [Fact]
    public void Cities_HaveUniqueKeysSaneCoordinatesAndKnownTimeZones()
    {
        Assert.Equal(WorldCities.All.Count, WorldCities.All.Select(c => c.Key).Distinct().Count());
        foreach (City c in WorldCities.All)
        {
            Assert.InRange(c.Latitude, -90, 90);
            Assert.InRange(c.Longitude, -180, 180);
        }

        DateTime utc = new(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime? london = WorldCities.LocalTime(WorldCities.Find("london")!, utc);
        DateTime? karachi = WorldCities.LocalTime(WorldCities.Find("karachi")!, utc);
        Assert.Equal(13, london!.Value.Hour);   // British Summer Time
        Assert.Equal(17, karachi!.Value.Hour);  // UTC+5, no daylight saving
        Assert.Null(WorldCities.Find("atlantis"));
        Assert.Null(WorldCities.LocalTime(new City("x", "X", "Not/AZone", 0, 0), utc));
    }

    [Fact]
    public void CpuPercent_IsBusyShareOfKernelPlusUserTime()
    {
        double? p = SystemStats.CpuPercent((100, 1000, 500), (200, 1400, 700));   // 100 idle of 400+200 total
        Assert.Equal((1.0 - 100.0 / 600.0) * 100.0, p!.Value, 6);
        Assert.Null(SystemStats.CpuPercent((1, 1, 1), (1, 1, 1)));
    }

    [Fact]
    public void SystemReading_HasMemoryAndNetworkOnThisMachine()
    {
        SystemReading r = SystemStats.Read();
        Assert.NotNull(r.MemoryPercent);
        Assert.InRange(r.MemoryPercent!.Value, 0, 100);
        Assert.True(r.MemoryTotalGb > 0);
        Assert.False(string.IsNullOrEmpty(r.Network));
    }

    [Fact]
    public void WeatherCodes_AreDescribed()
    {
        Assert.Equal("Clear sky", WeatherCodes.Describe(0));
        Assert.Equal("Thunderstorm", WeatherCodes.Describe(95));
        Assert.Equal("Unknown conditions", WeatherCodes.Describe(1234));
    }

    private const string SampleJson = """{"current":{"time":"2026-11-07T14:00","temperature_2m":27.4,"relative_humidity_2m":41,"weather_code":2,"is_day":1},"daily":{"time":["2026-11-07"],"sunrise":["2026-11-07T06:41"],"sunset":["2026-11-07T17:48"]}}""";

    [Fact]
    public void WeatherParser_ReadsTheOpenMeteoShape_AndRejectsGarbage()
    {
        WeatherReading? r = WeatherParser.Parse(SampleJson);
        Assert.NotNull(r);
        Assert.Equal(27.4, r!.TemperatureC);
        Assert.Equal(41, r.Humidity);
        Assert.Equal(2, r.Code);
        Assert.True(r.IsDay);
        Assert.Equal(new DateTime(2026, 11, 7, 6, 41, 0), r.Sunrise);
        Assert.Equal(new DateTime(2026, 11, 7, 17, 48, 0), r.Sunset);
        Assert.Equal(81.32, WeatherParser.ToFahrenheit(27.4), 2);
        Assert.Null(WeatherParser.Parse("not json"));
        Assert.Null(WeatherParser.Parse("{}"));
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public int Calls;
        public Func<HttpResponseMessage> Respond = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(SampleJson) };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(Respond());
        }
    }

    private const string RichJson = """{"current":{"time":"2026-11-07T14:00","temperature_2m":27.4,"relative_humidity_2m":41,"apparent_temperature":29.1,"weather_code":2,"is_day":1,"wind_speed_10m":12.5},"hourly":{"time":["2026-11-07T13:00","2026-11-07T14:00","2026-11-07T15:00","2026-11-07T16:00"],"temperature_2m":[26,27.4,27,25],"weather_code":[1,2,3,61],"is_day":[1,1,1,1],"precipitation_probability":[0,5,20,60]},"daily":{"time":["2026-11-07","2026-11-08","2026-11-09"],"weather_code":[2,3,61],"temperature_2m_max":[28,27,25],"temperature_2m_min":[19,18,17],"sunrise":["2026-11-07T06:41","2026-11-08T06:42","2026-11-09T06:43"],"sunset":["2026-11-07T17:48","2026-11-08T17:47","2026-11-09T17:46"],"precipitation_probability_max":[5,30,70]}}""";

    [Fact]
    public void WeatherParser_ReadsFeelsLikeWindHourlyAndDailyForecast()
    {
        WeatherReading r = WeatherParser.Parse(RichJson)!;
        Assert.Equal(29.1, r.FeelsLikeC);
        Assert.Equal(12.5, r.WindKmh);
        Assert.Equal(3, r.Hourly!.Count); // the hour before "now" is dropped
        Assert.Equal(new DateTime(2026, 11, 7, 14, 0, 0), r.Hourly[0].Time);
        Assert.Equal(60, r.Hourly[2].RainChance);
        Assert.Equal(3, r.Daily!.Count);
        Assert.Equal(28, r.Daily[0].MaxC);
        Assert.Equal(17, r.Daily[2].MinC);
        Assert.Equal(70, r.Daily[2].RainChance);

        // A response without the extras still parses; missing values are NaN or empty, never invented.
        WeatherReading plain = WeatherParser.Parse(SampleJson)!;
        Assert.False(plain.HasFeelsLike);
        Assert.False(plain.HasWind);
        Assert.Empty(plain.Hourly!);
    }

    private static T OnSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                result = work();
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
        return result;
    }

    private static string TextOf(DependencyObject root)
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

    [Fact]
    public async Task WeatherWidget_WithRealForecastData_HasFourDifferentLayouts_AndHidesParts()
    {
        var fake = new FakeHandler { Respond = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(RichJson) } };
        WeatherService.ResetForTests();
        WeatherService.HandlerOverride = fake;
        try
        {
            WeatherService.Get(24.86, 67.01, DateTime.UtcNow);
            for (int i = 0; i < 100 && WeatherService.Get(24.86, 67.01, DateTime.UtcNow).Status != WeatherStatus.Ready; i++) await Task.Delay(50);
            Assert.Equal(WeatherStatus.Ready, WeatherService.Get(24.86, 67.01, DateTime.UtcNow).Status);

            List<string> shapes = OnSta(() =>
            {
                var list = new List<string>();
                foreach (WidgetVariants.Variant variant in WidgetVariants.For(WidgetKind.Weather))
                {
                    WidgetConfig w = ClockStyles.Create(WidgetKind.Weather, ClockStyle.Minimal);
                    ClockStyles.ApplyVariant(w, variant.Id);
                    w.Latitude = 24.86;
                    w.Longitude = 67.01;
                    var v = new WidgetVisual(w, 1.0);
                    v.Update(new DateTime(2026, 11, 7, 14, 5, 0));
                    v.Element.Measure(new Size(1920, 1080));
                    string text = TextOf(v.Element);
                    Assert.DoesNotContain("Loading", text);
                    list.Add($"{v.Element.DesiredSize.Width:0}x{v.Element.DesiredSize.Height:0}|{text}");
                }

                return list;
            });
            Assert.Equal(shapes.Count, shapes.Distinct().Count());

            (string shown, string hidden) = OnSta(() =>
            {
                WidgetConfig w = ClockStyles.Create(WidgetKind.Weather, ClockStyle.Minimal);
                ClockStyles.ApplyVariant(w, "expanded");
                w.Latitude = 24.86;
                w.Longitude = 67.01;
                WidgetConfig h = w.Clone();
                h.HiddenParts = new List<string> { "hourly", "daily", "humidity", "wind" };
                var a = new WidgetVisual(w, 1.0);
                a.Update(DateTime.Now);
                var b = new WidgetVisual(h, 1.0);
                b.Update(DateTime.Now);
                return (TextOf(a.Element), TextOf(b.Element));
            });
            Assert.True(hidden.Length < shown.Length);
        }
        finally
        {
            WeatherService.HandlerOverride = null;
            WeatherService.ResetForTests();
        }
    }

    [Fact]
    public async Task WeatherService_FetchesCachesAndReportsErrors()
    {
        var fake = new FakeHandler();
        WeatherService.ResetForTests();
        WeatherService.HandlerOverride = fake;
        try
        {
            Assert.Equal(WeatherStatus.NoPlace, WeatherService.Get(null, null, DateTime.UtcNow).Status);
            Assert.Equal(WeatherStatus.Loading, WeatherService.Get(24.86, 67.01, DateTime.UtcNow).Status);
            for (int i = 0; i < 100 && WeatherService.Get(24.86, 67.01, DateTime.UtcNow).Status != WeatherStatus.Ready; i++) await Task.Delay(50);
            WeatherState ready = WeatherService.Get(24.86, 67.01, DateTime.UtcNow);
            Assert.Equal(WeatherStatus.Ready, ready.Status);
            Assert.Equal(27.4, ready.Reading!.TemperatureC);
            int callsAfterFirst = fake.Calls;
            WeatherService.Get(24.86, 67.01, DateTime.UtcNow);
            Assert.Equal(callsAfterFirst, fake.Calls); // cached: no second request within 20 minutes

            // A failure after the cache expired keeps the old reading, marked as old.
            fake.Respond = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
            DateTime later = DateTime.UtcNow.AddMinutes(25);
            WeatherService.Get(24.86, 67.01, later);
            for (int i = 0; i < 100 && fake.Calls == callsAfterFirst; i++) await Task.Delay(50);
            WeatherState stale = WeatherService.Get(24.86, 67.01, later);
            for (int i = 0; i < 100 && !stale.Stale; i++)
            {
                await Task.Delay(50);
                stale = WeatherService.Get(24.86, 67.01, later);
            }

            Assert.True(stale.Stale);
            Assert.NotNull(stale.Reading);
            Assert.Contains("unavailable", stale.Message);

            // A place never fetched before, with the network failing, is an error (not fake data).
            WeatherService.Get(1.0, 1.0, DateTime.UtcNow);
            WeatherState err = WeatherService.Get(1.0, 1.0, DateTime.UtcNow);
            for (int i = 0; i < 100 && err.Status != WeatherStatus.Error; i++)
            {
                await Task.Delay(50);
                err = WeatherService.Get(1.0, 1.0, DateTime.UtcNow);
            }

            Assert.Equal(WeatherStatus.Error, err.Status);
            Assert.Null(err.Reading);
        }
        finally
        {
            WeatherService.HandlerOverride = null;
            WeatherService.ResetForTests();
        }
    }

    [Fact]
    public void Url_UsesInvariantNumbersAndNoApiKey()
    {
        string url = WeatherService.Url(24.86, 67.01);
        Assert.StartsWith("https://api.open-meteo.com/v1/forecast?latitude=24.86&longitude=67.01", url);
        Assert.DoesNotContain("key", url, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Normalize_RepairsDataWidgetSettings()
    {
        var w = new WidgetConfig
        {
            Kind = WidgetKind.WorldClock,
            Cities = new List<string> { "london", "LONDON", "atlantis", "tokyo", "paris", "rome", "berlin", "madrid", "moscow", "cairo", "lagos" },
            RotateMinutes = 99999,
            Latitude = 123,
            Longitude = double.NaN,
        };
        w.Normalize();
        Assert.Equal(8, w.Cities.Count);
        Assert.DoesNotContain("atlantis", w.Cities);
        Assert.Single(w.Cities, k => k == "london");
        Assert.Equal(1440, w.RotateMinutes);
        Assert.Null(w.Latitude);
        Assert.Null(w.Longitude);
        w.Cities = null!;
        w.Normalize();
        Assert.Empty(w.Cities);
    }

    [Fact]
    public void Clone_DoesNotShareTheCityList()
    {
        WidgetConfig a = ClockStyles.Create(WidgetKind.WorldClock, ClockStyle.Minimal);
        WidgetConfig b = a.Clone();
        b.Cities.Add("paris");
        Assert.DoesNotContain("paris", a.Cities);
    }

    [Fact]
    public void DataSettings_SurviveSaveAndLoad()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aeroscape-data-" + Guid.NewGuid().ToString("N"));
        WidgetStore.FolderOverride = folder;
        try
        {
            WidgetSettings s = WidgetSettings.CreateDefault();
            WidgetConfig c = LayoutOps.AddConfigured(s.Layouts[0], ClockStyles.Create(WidgetKind.Countdown, ClockStyle.Minimal));
            c.CountdownTitle = "Holiday";
            c.CountdownTarget = "2027-03-01 09:30";
            WidgetConfig q = LayoutOps.AddConfigured(s.Layouts[0], ClockStyles.Create(WidgetKind.Quote, ClockStyle.Minimal));
            q.CustomQuotes = "One | Me\nTwo";
            q.UseBuiltInQuotes = false;
            q.RotateMinutes = 5;
            WidgetConfig wx = LayoutOps.AddConfigured(s.Layouts[0], ClockStyles.Create(WidgetKind.Weather, ClockStyle.Minimal));
            wx.PlaceKey = "";
            wx.Latitude = 12.5;
            wx.Longitude = -45.25;
            wx.Celsius = false;
            Assert.True(WidgetStore.Save(s));
            WidgetSettings loaded = WidgetStore.Load();
            WidgetConfig c2 = loaded.Layouts[0].Widgets.First(w => w.Kind == WidgetKind.Countdown);
            Assert.Equal("Holiday", c2.CountdownTitle);
            Assert.Equal("2027-03-01 09:30", c2.CountdownTarget);
            WidgetConfig q2 = loaded.Layouts[0].Widgets.First(w => w.Kind == WidgetKind.Quote);
            Assert.Equal("One | Me\nTwo", q2.CustomQuotes);
            Assert.False(q2.UseBuiltInQuotes);
            Assert.Equal(5, q2.RotateMinutes);
            WidgetConfig w2 = loaded.Layouts[0].Widgets.First(w => w.Kind == WidgetKind.Weather);
            Assert.Equal(12.5, w2.Latitude);
            Assert.Equal(-45.25, w2.Longitude);
            Assert.False(w2.Celsius);
        }
        finally
        {
            WidgetStore.FolderOverride = null;
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void Reset_RestoresDataDefaults()
    {
        WidgetConfig w = ClockStyles.Create(WidgetKind.Countdown, ClockStyle.Minimal);
        string original = w.CountdownTarget;
        w.CountdownTarget = "2030-01-01";
        w.CountdownTitle = "Other";
        LayoutOps.ResetWidget(w);
        Assert.Equal(original, w.CountdownTarget);
        Assert.Equal("New Year", w.CountdownTitle);
    }

    [Fact]
    public void ParseCoordinate_AcceptsNumbersOnly()
    {
        Assert.Equal(24.86, WidgetStudioView.ParseCoordinate(" 24.86 "));
        Assert.Equal(-67.0, WidgetStudioView.ParseCoordinate("-67"));
        Assert.Null(WidgetStudioView.ParseCoordinate("abc"));
        Assert.Null(WidgetStudioView.ParseCoordinate(""));
    }
}

[Collection("WeatherService")]
public sealed class WidgetPresetRenderingTests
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

    private static readonly DateTime Moment = new(2026, 11, 7, 14, 5, 9);

    [Fact]
    public void EveryPreset_DrawsSomethingWithASize_AndNeverThrows()
    {
        RunSta(() =>
        {
            foreach (WidgetPreset p in WidgetPreset.All)
            {
                WidgetConfig w = p.Create();
                var v = new WidgetVisual(w, 1.0);
                v.Update(Moment);
                v.Update(Moment.AddSeconds(1));
                v.Element.Measure(new Size(1920, 1080));
                Assert.True(v.Element.DesiredSize.Width > 0 && v.Element.DesiredSize.Height > 0, p.Name + " has no size");
            }
        });
    }

    [Fact]
    public void WordsClock_ShowsWords_AndStackedShowsHoursOverMinutes()
    {
        RunSta(() =>
        {
            var words = new WidgetVisual(ClockStyles.Create(WidgetKind.Clock, ClockStyle.Words), 1.0);
            words.Update(Moment);
            Assert.Contains("five past two", AllText(words.Element));

            WidgetConfig sw = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Stacked);
            sw.Use24Hour = true;
            var stacked = new WidgetVisual(sw, 1.0);
            stacked.Update(Moment);
            string text = AllText(stacked.Element);
            Assert.Contains("14|05|", text);
        });
    }

    [Fact]
    public void BinaryClock_ShowsTheRightDigitsAsDots()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Binary);
            w.Use24Hour = true;
            w.ShowSeconds = false;
            var v = new WidgetVisual(w, 1.0);
            v.Update(new DateTime(2026, 1, 1, 13, 37, 0));
            var canvas = (Canvas)FindFirst(v.Element, typeof(Canvas))!;
            // Columns for 1 3 3 7: count lit dots = bits set in 1,3,3,7 = 1 + 2 + 2 + 3.
            int lit = canvas.Children.OfType<System.Windows.Shapes.Ellipse>().Count(e => e.Fill is System.Windows.Media.SolidColorBrush b && b.Color.A > 200);
            Assert.Equal(8, lit);
        });
    }

    private static DependencyObject? FindFirst(DependencyObject root, Type type)
    {
        if (type.IsInstanceOfType(root)) return root;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d && FindFirst(d, type) is { } hit) return hit;
        }

        return null;
    }

    [Fact]
    public void WorldClock_ShowsEachCitysOwnTime()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.WorldClock, ClockStyle.Minimal);
            w.Cities = new List<string> { "london", "tokyo" };
            w.Use24Hour = true;
            w.ShowSeconds = false;
            var v = new WidgetVisual(w, 1.0);
            DateTime now = DateTime.Now;
            v.Update(now);
            string text = AllText(v.Element);
            DateTime utc = now.ToUniversalTime();
            string london = WorldCities.LocalTime(WorldCities.Find("london")!, utc)!.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
            string tokyo = WorldCities.LocalTime(WorldCities.Find("tokyo")!, utc)!.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
            Assert.Contains("London", text);
            Assert.Contains("Tokyo", text);
            Assert.Contains(london, text);
            Assert.Contains(tokyo, text);
        });
    }

    [Fact]
    public void Countdown_ShowsRemainingTime_AndAnHonestMessageWithoutADate()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Countdown, ClockStyle.Minimal);
            w.CountdownTitle = "Trip";
            w.CountdownTarget = "2026-11-10 15:30";
            var v = new WidgetVisual(w, 1.0);
            v.Update(new DateTime(2026, 11, 7, 13, 0, 0));
            string text = AllText(v.Element);
            Assert.Contains("Trip", text);
            Assert.Contains("3 d  02 h  30 min", text);

            w.CountdownTarget = "";
            var empty = new WidgetVisual(w, 1.0);
            empty.Update(Moment);
            Assert.Contains("No date set", AllText(empty.Element));
        });
    }

    [Fact]
    public void Weather_WithoutAPlace_SaysSo_AndSunriseDoesToo()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Weather, ClockStyle.Minimal);
            w.PlaceKey = "";
            w.Latitude = null;
            w.Longitude = null;
            var v = new WidgetVisual(w, 1.0);
            v.Update(Moment);
            Assert.Contains("Choose a city", AllText(v.Element));

            WidgetConfig s = ClockStyles.Create(WidgetKind.Sunrise, ClockStyle.Minimal);
            s.PlaceKey = "";
            var sv = new WidgetVisual(s, 1.0);
            sv.Update(Moment);
            Assert.Contains("Choose a city", AllText(sv.Element));
        });
    }

    [Fact]
    public void Sunrise_ForACity_ShowsTimes()
    {
        RunSta(() =>
        {
            WidgetConfig s = ClockStyles.Create(WidgetKind.Sunrise, ClockStyle.Minimal);
            s.PlaceKey = "london";
            s.Use24Hour = true;
            var sv = new WidgetVisual(s, 1.0);
            sv.Update(DateTime.Now);
            string text = AllText(sv.Element);
            Assert.Contains("London", text);
            Assert.Contains("Sunrise", text);
            Assert.Contains("Sunset", text);
            Assert.DoesNotContain("--:--", text);
        });
    }

    [Fact]
    public void Calendar_MarksTodayAndShowsTheMonth()
    {
        RunSta(() =>
        {
            var v = new WidgetVisual(ClockStyles.Create(WidgetKind.Calendar, ClockStyle.Minimal), 1.0);
            v.Update(new DateTime(2026, 11, 7));
            string text = AllText(v.Element);
            Assert.Contains("November 2026", text);
            Assert.Contains("|30|", text);
            Assert.DoesNotContain("|31|", text);
        });
    }

    [Fact]
    public void Quote_ShowsOneOfTheUsersOwnQuotes()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Quote, ClockStyle.Minimal);
            w.UseBuiltInQuotes = false;
            w.CustomQuotes = "Only one | Someone";
            var v = new WidgetVisual(w, 1.0);
            v.Update(Moment);
            string text = AllText(v.Element);
            Assert.Contains("Only one", text);
            Assert.Contains("Someone", text);
        });
    }

    [Fact]
    public void SystemMonitor_ShowsAllFourLines()
    {
        RunSta(() =>
        {
            var v = new WidgetVisual(ClockStyles.Create(WidgetKind.SystemMonitor, ClockStyle.Minimal), 1.0);
            v.Update(Moment);
            string text = AllText(v.Element);
            Assert.Contains("CPU", text);
            Assert.Contains("Memory", text);
            Assert.Contains("Battery", text);
            Assert.Contains("Network", text);
        });
    }
}
