namespace MacAerialScreenSaver.Library;

internal enum ResolutionFilter { Any, UhdOnly, FullHdOrBetter }

internal enum DurationFilter { Any, UnderOneMinute, OneToThreeMinutes, OverThreeMinutes }

internal enum StatusFilter { All, NotDownloaded, Downloaded, NeedsAttention, Favorites }

/// <summary>Maps the catalogue's source categories onto the eight gallery categories (plus "Landscapes" for what fits none).</summary>
internal static class CategoryMap
{
    public static readonly IReadOnlyList<string> Main = new[]
    {
        "Cities", "Oceans", "Mountains", "Forests", "Islands", "Deserts", "Space", "Underwater",
    };

    public const string Landscapes = "Landscapes";

    public static string Display(string raw) => (raw ?? "").Trim().ToLowerInvariant() switch
    {
        "cityscapes" or "cities" => "Cities",
        "oceans & coastlines" or "oceans" => "Oceans",
        "mountains" => "Mountains",
        "forests & nature" or "forests" => "Forests",
        "islands" => "Islands",
        "deserts" => "Deserts",
        "earth from space" or "space" => "Space",
        "underwater" => "Underwater",
        _ => Landscapes,
    };
}

internal enum SortKey { Default, TitleAZ, Longest, Shortest, LargestFile, SmallestFile, HighestResolution, FavouritesFirst }

/// <summary>Search, category, resolution, duration and download-status filters for the library grid. No window code.</summary>
internal sealed class LibraryFilter
{
    public const string AllCategories = "All categories";

    public string Category { get; set; } = AllCategories;

    public string Search { get; set; } = "";

    public ResolutionFilter Resolution { get; set; } = ResolutionFilter.Any;

    public DurationFilter Duration { get; set; } = DurationFilter.Any;

    /// <summary>Clips CI measured as too fast, too short or cut up are hidden unless this is on (or you already downloaded them).</summary>
    public bool ShowRejected { get; set; }

    public StatusFilter Status { get; set; } = StatusFilter.All;

    public IReadOnlyList<LibraryItemViewModel> Apply(IEnumerable<LibraryItemViewModel> items) => items.Where(Matches).ToList();

    public bool Matches(LibraryItemViewModel item)
    {
        if (Category != AllCategories && !string.Equals(item.Category, Category, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (item.IsRejected && !ShowRejected && item.State != ItemState.Ready)
        {
            return false;
        }

        string needle = Search.Trim();
        if (needle.Length > 0)
        {
            string hay = $"{item.Title} {item.Category} {item.Description} {item.LicenseShort}";
            if (!needle.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => hay.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        int longSide = Math.Max(item.PixelWidth, item.PixelHeight);
        switch (Resolution)
        {
            case ResolutionFilter.UhdOnly when longSide < 3400:
            case ResolutionFilter.FullHdOrBetter when longSide < 1900:
                return false;
        }

        double d = item.DurationSeconds;
        switch (Duration)
        {
            case DurationFilter.UnderOneMinute when d <= 0 || d >= 60:
            case DurationFilter.OneToThreeMinutes when d < 60 || d > 180:
            case DurationFilter.OverThreeMinutes when d <= 180:
                return false;
        }

        return Status switch
        {
            StatusFilter.Downloaded => item.State == ItemState.Ready,
            StatusFilter.NotDownloaded => item.State != ItemState.Ready,
            StatusFilter.NeedsAttention => item.State == ItemState.Failed || item.Unavailable || (item.State == ItemState.NotDownloaded && item.PartialBytes > 0),
            StatusFilter.Favorites => item.IsFavorite,
            _ => true,
        };
    }
}
