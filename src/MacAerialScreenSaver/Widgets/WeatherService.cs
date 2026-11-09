using System.Globalization;
using System.IO;
using System.Net.Http;

namespace MacAerialScreenSaver.Widgets;

internal enum WeatherStatus { NoPlace, Loading, Ready, Error }

/// <summary>What a weather widget shows. <see cref="Stale"/> means the last refresh failed and the reading is older data.</summary>
internal sealed record WeatherState(WeatherStatus Status, WeatherReading? Reading, string Message, DateTime? FetchedUtc, bool Stale);

/// <summary>
/// Current weather from Open-Meteo (open-meteo.com, free, no account or key, data licensed CC BY 4.0, so widgets show its name).
/// One request per place at most every 20 minutes; everything runs in the background and never blocks drawing.
/// </summary>
internal static class WeatherService
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(20);
    private static readonly object Gate = new();
    private static readonly Dictionary<string, WeatherState> Cache = new();
    private static readonly HashSet<string> Busy = new();
    private static readonly Dictionary<string, DateTime> NextTry = new();
    private static HttpClient? _client;

    /// <summary>Lets tests supply a fake network. Null means the real network.</summary>
    internal static HttpMessageHandler? HandlerOverride { get; set; }

    private static bool _useDisk = true;

    /// <summary>The folder of the last good answers (one small file per place). Lets a widget show old data right after a restart without internet.</summary>
    internal static string? CacheFolderOverride { get; set; }

    private static string CacheFolder => CacheFolderOverride ?? Path.Combine(SettingsStore.FolderPath, "weather-cache");

    internal static void EnableDiskCacheForTests(string folder)
    {
        CacheFolderOverride = folder;
        _useDisk = true;
    }

    internal static void ResetForTests()
    {
        _useDisk = false;
        CacheFolderOverride = null;
        lock (Gate)
        {
            Cache.Clear();
            Busy.Clear();
            NextTry.Clear();
            _client = null;
        }
    }

    public static string Url(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.####}&longitude={longitude:0.####}&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,is_day,wind_speed_10m&hourly=temperature_2m,weather_code,is_day,precipitation_probability&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,precipitation_probability_max&forecast_days=7&timezone=auto");

    /// <summary>The state to draw right now. Starts a background refresh when the data is missing or older than <see cref="MaxAge"/>.</summary>
    public static WeatherState Get(double? latitude, double? longitude, DateTime utcNow, int refreshMinutes = 20)
    {
        if (latitude is null || longitude is null) return new WeatherState(WeatherStatus.NoPlace, null, "Choose a city or enter a latitude and longitude", null, false);
        string key = string.Create(CultureInfo.InvariantCulture, $"{latitude:0.####},{longitude:0.####}");
        WeatherState? cached;
        bool start;
        lock (Gate)
        {
            Cache.TryGetValue(key, out cached);
            bool due = !NextTry.TryGetValue(key, out DateTime next) || utcNow >= next;
            start = due && Busy.Add(key);
            if (cached is null)
            {
                // Right after a start: show the last answer saved on disk (marked old) while the new one loads.
                cached = LoadFromDisk(key) ?? new WeatherState(WeatherStatus.Loading, null, "Loading weather...", null, false);
                Cache[key] = cached;
            }
        }

        if (start) _ = Task.Run(() => RefreshAsync(key, latitude.Value, longitude.Value, refreshMinutes));
        return cached;
    }

    /// <summary>Fetches and stores one place. Public so tests can await it.</summary>
    internal static async Task RefreshAsync(string key, double latitude, double longitude, int refreshMinutes = 20)
    {
        WeatherState result;
        try
        {
            HttpClient client;
            lock (Gate) client = _client ??= HandlerOverride is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : new HttpClient(HandlerOverride, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
            string json = await client.GetStringAsync(Url(latitude, longitude)).ConfigureAwait(false);
            WeatherReading? reading = WeatherParser.Parse(json);
            if (reading is not null) SaveToDisk(key, json);
            result = reading is null
                ? Failure(key, "The weather service sent an answer this version cannot read")
                : new WeatherState(WeatherStatus.Ready, reading, "", DateTime.UtcNow, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            result = Failure(key, "Weather unavailable (no internet or the service did not answer)");
        }

        lock (Gate)
        {
            Cache[key] = result;
            Busy.Remove(key);
            NextTry[key] = DateTime.UtcNow + (result.Status == WeatherStatus.Ready && !result.Stale ? TimeSpan.FromMinutes(Math.Clamp(refreshMinutes, 5, 240)) : TimeSpan.FromMinutes(2));
        }
    }

    private static string DiskFile(string key) => Path.Combine(CacheFolder, string.Concat(key.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_')) + ".json");

    private static void SaveToDisk(string key, string json)
    {
        if (!_useDisk) return;
        try
        {
            Directory.CreateDirectory(CacheFolder);
            File.WriteAllText(DiskFile(key), json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The cache is only a convenience.
        }
    }

    private static WeatherState? LoadFromDisk(string key)
    {
        if (!_useDisk) return null;
        try
        {
            string file = DiskFile(key);
            if (!File.Exists(file)) return null;
            WeatherReading? reading = WeatherParser.Parse(File.ReadAllText(file));
            return reading is null ? null : new WeatherState(WeatherStatus.Ready, reading, "Showing saved data", File.GetLastWriteTimeUtc(file), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static WeatherState Failure(string key, string message)
    {
        lock (Gate)
        {
            // Keep showing the last good reading, marked as old; the next try is scheduled by the caller.
            if (Cache.TryGetValue(key, out WeatherState? last) && last.Reading is not null)
            {
                return new WeatherState(WeatherStatus.Ready, last.Reading, message, last.FetchedUtc, true);
            }
        }

        return new WeatherState(WeatherStatus.Error, null, message, null, false);
    }
}
