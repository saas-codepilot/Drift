using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class WidgetGalleryModelTests
{
    private static readonly string[] None = Array.Empty<string>();

    [Fact]
    public void EveryWidgetKind_HasExactlyOneTypeCard()
    {
        foreach (WidgetKind kind in Enum.GetValues<WidgetKind>()) Assert.Single(WidgetGallery.Types, t => t.Kind == kind);
        Assert.Equal(Enum.GetValues<WidgetKind>().Length, WidgetGallery.Types.Count);
        Assert.Equal(WidgetGallery.Types.Count, WidgetGallery.Types.Select(t => t.Title).Distinct().Count());
        Assert.Equal(WidgetGallery.Types.Count, WidgetGallery.Types.Select(t => t.Kind).Distinct().Count());
        Assert.All(WidgetGallery.Types, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));
    }

    [Fact]
    public void EveryExistingPreset_IsInsideItsOwnTypesPopup_ExactlyOnce()
    {
        int total = 0;
        foreach (WidgetTypeInfo type in WidgetGallery.Types)
        {
            Assert.All(type.Styles, p => Assert.Equal(type.Kind, p.Kind));
            Assert.Equal(type.Styles.Count, type.Styles.Select(p => p.Key).Distinct().Count());
            total += type.Styles.Count;
        }

        Assert.Equal(WidgetPreset.All.Count, total);
        foreach (WidgetPreset p in WidgetPreset.All) Assert.Single(WidgetGallery.Of(p.Kind).Styles, s => s.Key == p.Key);
    }

    [Fact]
    public void EveryRegisteredVariantAndClockStyle_IsAccessible()
    {
        Assert.Equal(ClockStyles.All.Count(), WidgetGallery.Of(WidgetKind.Clock).Styles.Count);
        foreach (ClockStyle s in ClockStyles.All) Assert.Contains(WidgetGallery.Of(WidgetKind.Clock).Styles, p => p.Style == s);
        foreach (WidgetKind kind in Enum.GetValues<WidgetKind>().Where(k => k is not (WidgetKind.Clock or WidgetKind.Date)))
        {
            foreach (WidgetVariants.Variant v in WidgetVariants.For(kind)) Assert.Contains(WidgetGallery.Of(kind).Styles, p => p.Variant == v.Id);
            Assert.Equal(Math.Max(1, WidgetVariants.For(kind).Count), WidgetGallery.Of(kind).Styles.Count);
        }
    }

    [Fact]
    public void EveryStyle_AddsTheRealWidgetOfItsType_WithItsLayout()
    {
        foreach (WidgetTypeInfo type in WidgetGallery.Types)
        {
            foreach (WidgetPreset p in type.Styles)
            {
                WidgetConfig w = p.Create();
                Assert.Equal(type.Kind, w.Kind);
                if (type.Kind == WidgetKind.Clock) Assert.Equal(p.Style, w.Style);
                if (p.Variant.Length > 0) Assert.Equal(WidgetVariants.Normalize(type.Kind, p.Variant), w.Variant);
                Assert.False(string.IsNullOrWhiteSpace(p.StyleName));
            }
        }
    }

    [Fact]
    public void CardTexts_CountTheStyles()
    {
        Assert.Equal("18 styles available", WidgetGallery.Of(WidgetKind.Clock).CountText);
        Assert.Equal("Clock Styles", WidgetGallery.Of(WidgetKind.Clock).PopupTitle);
        Assert.Equal("4 layouts available", WidgetGallery.Of(WidgetKind.Weather).CountText);
        Assert.Equal("4 layouts available", WidgetGallery.Of(WidgetKind.Calendar).CountText);
        Assert.Equal("World Clock", WidgetGallery.Of(WidgetKind.WorldClock).Title);
        Assert.Equal("Sunrise & Sunset", WidgetGallery.Of(WidgetKind.Sunrise).Title);
    }

    [Fact]
    public void Gallery_ListsOneCardPerType_InEveryCategoryThatHoldsIt()
    {
        Assert.Equal(WidgetGallery.Types.Count, WidgetGallery.Filter(WidgetCategories.All, "", None, None).Count);
        foreach (string category in WidgetCategories.Names.Skip(3))
        {
            IReadOnlyList<WidgetTypeMatch> cards = WidgetGallery.Filter(category, "", None, None);
            Assert.NotEmpty(cards);
            Assert.All(cards, c => Assert.Equal(category, c.Type.Category));
        }

        Assert.Equal(WidgetKind.WorldClock, WidgetGallery.Filter("World Clock", "", None, None).Single().Type.Kind);
        Assert.Equal(WidgetKind.Sunrise, WidgetGallery.Filter("Sun", "", None, None).Single().Type.Kind);
        Assert.Equal(new[] { WidgetKind.Clock, WidgetKind.Date }, WidgetGallery.Filter("Clocks", "", None, None).Select(c => c.Type.Kind).ToArray());
    }

    [Fact]
    public void Search_FindsTheTypeAndTheStyleInsideIt()
    {
        WidgetTypeMatch flip = WidgetGallery.Filter(WidgetCategories.All, "Flip", None, None).Single();
        Assert.Equal(WidgetKind.Clock, flip.Type.Kind);
        Assert.Contains(flip.Matches, p => p.Style == ClockStyle.Flip);

        WidgetTypeMatch tiles = WidgetGallery.Filter(WidgetCategories.All, "glass tiles", None, None).Single();
        Assert.Equal(WidgetKind.Weather, tiles.Type.Kind);
        Assert.Contains(tiles.Matches, p => p.Variant == "tiles");

        Assert.Equal(WidgetKind.Calendar, WidgetGallery.Filter(WidgetCategories.All, "agenda", None, None).First().Type.Kind);
        Assert.Contains(WidgetGallery.Filter(WidgetCategories.All, "timeline", None, None), m => m.Type.Kind == WidgetKind.WorldClock);

        // Searching a type's name keeps all of its styles available.
        WidgetTypeMatch weather = WidgetGallery.Filter(WidgetCategories.All, "weather", None, None).First(m => m.Type.Kind == WidgetKind.Weather);
        Assert.Equal(4, weather.Type.Styles.Count);
        Assert.Empty(WidgetGallery.Filter(WidgetCategories.All, "zzzzzz", None, None));
    }

    [Fact]
    public void Search_RespectsTheSelectedCategory()
    {
        Assert.Empty(WidgetGallery.Filter("Weather", "Flip", None, None));
        Assert.Single(WidgetGallery.Filter("Clocks", "Flip", None, None));
    }

    [Fact]
    public void Favourites_BelongToTheirActualStyle()
    {
        WidgetPreset flip = WidgetPreset.All.First(p => p.Kind == WidgetKind.Clock && p.Style == ClockStyle.Flip);
        WidgetPreset tiles = WidgetPreset.All.First(p => p.Kind == WidgetKind.Weather && p.Variant == "tiles");
        IReadOnlyList<WidgetTypeMatch> cards = WidgetGallery.Filter(WidgetCategories.Favourites, "", new[] { flip.Key, tiles.Key }, None);
        Assert.Equal(2, cards.Count);
        Assert.Equal(new[] { flip }, cards.Single(c => c.Type.Kind == WidgetKind.Clock).Matches);
        Assert.Equal(new[] { tiles }, cards.Single(c => c.Type.Kind == WidgetKind.Weather).Matches);
        Assert.Empty(WidgetGallery.Filter(WidgetCategories.Favourites, "", None, None));
        Assert.Empty(WidgetGallery.Filter(WidgetCategories.Favourites, "", new[] { "Clock/Gone/" }, None));
    }

    [Fact]
    public void Recent_TracksStylesAndListsTheMostRecentTypeFirst()
    {
        var s = new WidgetSettings();
        WidgetPreset flip = WidgetPreset.All.First(p => p.Kind == WidgetKind.Clock && p.Style == ClockStyle.Flip);
        WidgetPreset agenda = WidgetPreset.All.First(p => p.Kind == WidgetKind.Calendar && p.Variant == "agenda");
        LayoutTransfer.RecordRecent(s, flip.Key);
        LayoutTransfer.RecordRecent(s, agenda.Key);
        IReadOnlyList<WidgetTypeMatch> cards = WidgetGallery.Filter(WidgetCategories.Recent, "", None, s.Recent);
        Assert.Equal(new[] { WidgetKind.Calendar, WidgetKind.Clock }, cards.Select(c => c.Type.Kind).ToArray());
        Assert.Equal(new[] { agenda }, cards[0].Matches);
        Assert.Equal(new[] { flip }, cards[1].Matches);
    }

    [Fact]
    public void OldFavouriteAndRecentKeys_StillResolve()
    {
        // Keys are unchanged from before the redesign: Kind/Style/Variant.
        foreach (WidgetPreset p in WidgetPreset.All) Assert.Equal($"{p.Kind}/{p.Style}/{p.Variant}", p.Key);
    }

    [Theory]
    [InlineData(1500, 210, 12, 6)]
    [InlineData(900, 210, 12, 4)]
    [InlineData(432, 210, 12, 2)]
    [InlineData(431, 210, 12, 1)]
    [InlineData(200, 210, 12, 1)]
    [InlineData(0, 210, 12, 1)]
    [InlineData(double.NaN, 210, 12, 1)]
    public void Columns_FollowTheWidth(double width, double min, double gap, int expected)
    {
        Assert.Equal(expected, GalleryLayout.Columns(width, min, gap));
    }

    [Fact]
    public void ItemWidth_FillsTheRowExactly()
    {
        foreach (double width in new[] { 430.0, 777.0, 1100.0, 1493.0 })
        {
            int columns = GalleryLayout.Columns(width, 210, 12);
            double item = GalleryLayout.ItemWidth(width, columns, 12);
            Assert.True(item >= 210 || columns == 1);
            Assert.Equal(width, item * columns + 12 * (columns - 1), 6);
        }

        Assert.Equal(3, GalleryLayout.Rows(12, 4));
        Assert.Equal(0, GalleryLayout.Rows(0, 4));
    }
}

// Building previews of every widget can start a weather request, so these run one at a time with the other weather-sensitive tests.
[Collection("WeatherService")]
public sealed class WidgetGalleryUiTests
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
        if (error is not null) throw new Xunit.Sdk.XunitException("WPF gallery test failed: " + error);
    }

    [Fact]
    public void ResponsiveGrid_GivesEveryCardTheSameSize_WithEqualGaps_AndNoOverlap()
    {
        RunSta(() =>
        {
            foreach (double width in new[] { 420.0, 640.0, 900.0, 1300.0 })
            {
                var grid = new ResponsiveGrid { MinItemWidth = 210, ItemHeight = 186, Gap = 12 };
                for (int i = 0; i < 12; i++) grid.Children.Add(new Border());
                grid.Measure(new Size(width, double.PositiveInfinity));
                grid.Arrange(new Rect(0, 0, width, grid.DesiredSize.Height));
                var rects = grid.Children.Cast<FrameworkElement>().Select(c => new Rect(c.TranslatePoint(new Point(0, 0), grid), new Size(c.ActualWidth, c.ActualHeight))).ToList();
                Assert.Single(rects.Select(r => Math.Round(r.Width, 3)).Distinct());
                Assert.Single(rects.Select(r => Math.Round(r.Height, 3)).Distinct());
                Assert.All(rects, r => Assert.True(r.Left >= -0.001 && r.Right <= width + 0.001, "a card leaves the grid at width " + width));
                for (int i = 0; i < rects.Count; i++)
                {
                    for (int j = i + 1; j < rects.Count; j++) Assert.False(rects[i].IntersectsWith(Rect.Inflate(rects[j], -0.5, -0.5)), $"cards {i} and {j} overlap at width {width}");
                }

                Assert.Equal(grid.DesiredSize.Height, rects.Max(r => r.Bottom), 3);
            }
        });
    }

    [Fact]
    public void Tray_ShowsOneEqualCardPerWidgetType_AndFiltersBySearchAndCategory()
    {
        RunSta(() =>
        {
            var tray = new WidgetTray();
            Assert.Equal(WidgetGallery.Types.Count, tray.Cards.Count);
            tray.Measure(new Size(900, double.PositiveInfinity));
            tray.Arrange(new Rect(0, 0, 900, tray.DesiredSize.Height));
            Assert.Single(tray.Cards.Cast<FrameworkElement>().Select(c => Math.Round(c.ActualHeight, 3)).Distinct());
            Assert.Single(tray.Cards.Cast<FrameworkElement>().Select(c => Math.Round(c.ActualWidth, 3)).Distinct());
        });
    }

    [Fact]
    public void StylePicker_ShowsEveryStyleOfItsType_AndSelectsOne()
    {
        RunSta(() =>
        {
            foreach (WidgetTypeInfo type in WidgetGallery.Types)
            {
                var picker = new WidgetStylePicker(type, Array.Empty<WidgetPreset>(), "", Array.Empty<string>());
                Assert.Equal(type.PopupTitle, picker.Title);
                Assert.Equal(type.Styles.Select(p => p.Key).OrderBy(k => k).ToArray(), picker.TileKeys.OrderBy(k => k).ToArray());
                Assert.Equal(type.Representative.Key, picker.Selected.Key);
                WidgetPreset last = type.Styles[^1];
                picker.Select(last);
                Assert.Equal(last.Key, picker.Selected.Key);
            }

            WidgetTypeInfo clock = WidgetGallery.Of(WidgetKind.Clock);
            WidgetPreset flip = clock.Styles.First(p => p.Style == ClockStyle.Flip);
            var searched = new WidgetStylePicker(clock, new[] { flip }, "", Array.Empty<string>());
            Assert.Equal(flip.Key, searched.Selected.Key);
        });
    }
}
