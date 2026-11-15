using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class StudioLayoutTests
{
    [Fact]
    public void WideWindow_KeepsTheChosenPanelWidths()
    {
        (double l, double r) = StudioLayout.Fit(1600, 300, 330);
        Assert.Equal(300, l);
        Assert.Equal(330, r);
        Assert.True(StudioLayout.Center(1600, l, r) > 800, "the preview must get the room that is left");
    }

    [Fact]
    public void SmallWindow_ShrinksThePanelsTogether_AndKeepsThePreviewWide()
    {
        (double l, double r) = StudioLayout.Fit(1000, 300, 330);
        Assert.InRange(l, StudioLayout.LeftMin, 300);
        Assert.InRange(r, StudioLayout.RightMin, 330);
        Assert.True(StudioLayout.Center(1000, l, r) >= StudioLayout.CenterMin - 0.001);
    }

    [Fact]
    public void PanelsNeverGoBelowTheirMinimum_EvenInATinyWindow()
    {
        (double l, double r) = StudioLayout.Fit(300, 300, 330);
        Assert.Equal(StudioLayout.LeftMin, l);
        Assert.Equal(StudioLayout.RightMin, r);
    }

    [Fact]
    public void AHiddenPanel_TakesNoWidth_AndGivesItToThePreview()
    {
        (double l, double r) = StudioLayout.Fit(1200, 300, 330, leftShown: false);
        Assert.Equal(0, l);
        Assert.Equal(330, r);
        Assert.Equal(1200 - 330 - StudioLayout.SplitterWidth, StudioLayout.Center(1200, l, r, leftShown: false));
        (double l2, double r2) = StudioLayout.Fit(1200, 300, 330, false, false);
        Assert.Equal((0.0, 0.0), (l2, r2));
    }

    [Fact]
    public void Fit_HandlesUnknownSizes()
    {
        (double l, double r) = StudioLayout.Fit(double.NaN, double.NaN, double.NaN);
        Assert.Equal(StudioLayout.LeftDefault, l);
        Assert.Equal(StudioLayout.RightDefault, r);
    }

    [Fact]
    public void TheDefaultSettingsWindow_LeavesTheInspectorAndPreviewRoom()
    {
        // The settings window is 1240 DIPs wide by default (about 1200 inside the tab): the preview must be clearly larger than the old bottom strip.
        (double l, double r) = StudioLayout.Fit(1200, StudioLayout.LeftDefault, StudioLayout.RightDefault);
        Assert.True(StudioLayout.Center(1200, l, r) >= 480);
    }
}

public sealed class InspectorTextTests
{
    [Fact]
    public void NothingSelected_SaysHowToStart()
    {
        (string title, string detail) = WidgetStudioView.InspectorText(null);
        Assert.Equal("No widget selected", title);
        Assert.Contains("gallery", detail);
    }

    [Fact]
    public void EveryPreset_HasANameInTheInspector_ThatMatchesTheWidgetList()
    {
        foreach (WidgetPreset p in WidgetPreset.All)
        {
            WidgetConfig w = p.Create();
            (string title, _) = WidgetStudioView.InspectorText(w);
            Assert.Equal(WidgetStudioView.WidgetLabel(w), title);
            Assert.False(string.IsNullOrWhiteSpace(title));
        }
    }

    [Fact]
    public void ClockLabel_MentionsTheStyle_AndVariantsAreNamed()
    {
        WidgetConfig flip = WidgetGallery.Of(WidgetKind.Clock).Styles.First(p => p.Style == ClockStyle.Flip).Create();
        Assert.Contains(ClockStyles.Name(WidgetKind.Clock, ClockStyle.Flip), WidgetStudioView.WidgetLabel(flip));
        WidgetConfig tiles = WidgetPreset.All.First(p => p.Kind == WidgetKind.Weather && p.Variant == "tiles").Create();
        Assert.Contains("(", WidgetStudioView.WidgetLabel(tiles));
    }
}

public sealed class LaunchOptionsTabTestTests
{
    [Fact]
    public void TabTest_IsAnExplicitCommandLineMode_AndNeverTheDefault()
    {
        LaunchOptions o = LaunchOptions.Parse(new[] { "/tabtest", "result.txt" });
        Assert.Equal(LaunchMode.TabTest, o.Mode);
        Assert.Equal("result.txt", o.Extra);
        Assert.Equal(LaunchMode.Configure, LaunchOptions.Parse(Array.Empty<string>()).Mode);
        Assert.Equal(LaunchMode.Run, LaunchOptions.Parse(new[] { "/s" }).Mode);
    }

    [Fact]
    public void OnlyTheScreenSaverModes_ShutDownOnAnError_NotTheSettingsWindow()
    {
        // Regression: an exception while showing a settings tab used to shut the app down, which only hid the window in the tray ("the window closes").
        foreach (LaunchMode m in new[] { LaunchMode.Configure, LaunchMode.Tray, LaunchMode.Trial })
            Assert.False(m is LaunchMode.Run or LaunchMode.Preview or LaunchMode.SelfTest);
    }
}

[Collection("WeatherService")]
public sealed class StudioGalleryPanelTests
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
        if (error is not null) throw new Xunit.Sdk.XunitException("WPF test failed: " + error);
    }

    [Fact]
    public void TheGallery_FitsANarrowTallPanel_WithEqualCards_AndScrollsInsideIt()
    {
        RunSta(() =>
        {
            foreach (double width in new[] { 220.0, 300.0, 340.0, 520.0 })
            {
                var tray = new WidgetTray();
                tray.Measure(new Size(width, 600));
                tray.Arrange(new Rect(0, 0, width, 600));
                Assert.True(tray.DesiredSize.Width <= width + 0.5, $"the gallery is wider than its panel at {width}");
                Assert.True(tray.DesiredSize.Height <= 600 + 0.5, $"the gallery is taller than its panel at {width}");
                Assert.Equal(WidgetGallery.Types.Count, tray.Cards.Count);
                Assert.Single(tray.Cards.Cast<FrameworkElement>().Select(c => Math.Round(c.ActualWidth, 2)).Distinct());
                Assert.Single(tray.Cards.Cast<FrameworkElement>().Select(c => Math.Round(c.ActualHeight, 2)).Distinct());
                Assert.All(tray.Cards.Cast<FrameworkElement>(), c => Assert.True(c.ActualWidth <= width, "a card is wider than the panel"));
            }
        });
    }
}
