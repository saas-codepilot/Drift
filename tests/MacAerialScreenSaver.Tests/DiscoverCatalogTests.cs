using MacAerialScreenSaver;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class DiscoverCatalogTests
{
    private static List<LibraryItemViewModel> Load()
    {
        Catalog catalog = CatalogLoader.Load();
        CatalogQuality quality = CatalogQuality.LoadEmbedded();
        return catalog.Items.Select(i => new LibraryItemViewModel(i, catalog.FindSource(i.SourceId)) { Quality = quality.Find(i.Id) }).ToList();
    }

    [Fact]
    public void EmbeddedCatalogue_HasAllEntries_AndDefaultFilterShowsMoreThanFive()
    {
        List<LibraryItemViewModel> items = Load();
        Assert.True(items.Count >= 50, $"catalogue has {items.Count} entries");
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var filter = new LibraryFilter();
        IReadOnlyList<LibraryItemViewModel> shown = filter.Apply(items);
        Assert.True(shown.Count >= 30, $"default filter shows {shown.Count}");

        filter.ShowRejected = true;
        Assert.Equal(items.Count, filter.Apply(items).Count);
    }

    [Fact]
    public void Categories_AreTheRequestedEight_OrLandscapes()
    {
        var allowed = new HashSet<string>(CategoryMap.Main) { CategoryMap.Landscapes };
        foreach (LibraryItemViewModel i in Load())
        {
            Assert.Contains(i.Category, allowed);
        }

        Assert.Equal("Cities", CategoryMap.Display("Cityscapes"));
        Assert.Equal("Oceans", CategoryMap.Display("Oceans & Coastlines"));
        Assert.Equal("Forests", CategoryMap.Display("Forests & Nature"));
        Assert.Equal("Space", CategoryMap.Display("Earth from Space"));
        Assert.Equal("Landscapes", CategoryMap.Display("Other Aerial Views"));
    }

    [Fact]
    public void CategoryFilter_UsesDisplayNames()
    {
        List<LibraryItemViewModel> items = Load();
        var filter = new LibraryFilter { Category = "Cities", ShowRejected = true };
        Assert.All(filter.Apply(items), i => Assert.Equal("Cities", i.Category));
        Assert.NotEmpty(filter.Apply(items));
    }
}
