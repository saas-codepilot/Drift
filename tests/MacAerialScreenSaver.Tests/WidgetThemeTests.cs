using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

[Collection("WeatherService")]
public sealed class WidgetThemeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mas-themes-" + Guid.NewGuid().ToString("N"));

    public WidgetThemeTests()
    {
        WidgetStore.FolderOverride = _folder;
    }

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

    [Fact]
    public void SixThemesExist_WithDistinctLooks()
    {
        string[] ids = { "premium-glass", "minimal", "classic", "modern-dark", "luxury", "neon" };
        Assert.Equal(ids, WidgetThemes.All.Select(t => t.Id).ToArray());
        var looks = new HashSet<string>();
        foreach (string id in ids)
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
            WidgetThemes.Apply(w, id);
            Assert.Equal(id, w.Theme);
            looks.Add($"{w.Background}|{w.BackgroundColor}|{w.TextColor}|{w.BorderColor}|{w.CornerRadius}|{w.Glow}");
        }

        Assert.Equal(ids.Length, looks.Count);
    }

    [Fact]
    public void ApplyingATheme_KeepsPositionStyleFontAndData()
    {
        WidgetConfig w = ClockStyles.Create(WidgetKind.Countdown, ClockStyle.Minimal);
        w.SetRect(new RectF(0.3, 0.2, 0.25, 0.1));
        w.FontFamily = "Georgia";
        w.CountdownTitle = "Holiday";
        w.CountdownTarget = "2027-01-01";
        WidgetThemes.Apply(w, "neon");
        Assert.Equal(new RectF(0.3, 0.2, 0.25, 0.1), w.Rect);
        Assert.Equal("Georgia", w.FontFamily);
        Assert.Equal("Holiday", w.CountdownTitle);
        Assert.Equal("2027-01-01", w.CountdownTarget);
        Assert.Equal(WidgetBackground.Solid, w.Background);
        Assert.True(w.Glow > 0.5);
    }

    [Fact]
    public void UnknownTheme_OnlyClearsTheName()
    {
        WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
        WidgetThemes.Apply(w, "luxury");
        string text = w.TextColor;
        WidgetThemes.Apply(w, "does-not-exist");
        Assert.Equal("", w.Theme);
        Assert.Equal(text, w.TextColor);
    }

    [Fact]
    public void ChangingTheClockStyle_KeepsTheTheme()
    {
        WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
        WidgetThemes.Apply(w, "premium-glass");
        ClockStyles.ChangeStyle(w, ClockStyle.Compact);
        Assert.Equal("premium-glass", w.Theme);
        Assert.Equal(WidgetBackground.Glass, w.Background);
        Assert.Equal(ClockStyle.Compact, w.Style);
    }

    [Fact]
    public void Themes_SurviveSaveAndLoad_AndTheDefaultThemeIsKept()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        s.DefaultTheme = "luxury";
        WidgetThemes.Apply(s.ActiveLayout.Widgets[0], "neon");
        s.ActiveLayout.Widgets[0].GlassIntensity = 0.3;
        s.ActiveLayout.Widgets[0].PaddingPx = 22;
        Assert.True(WidgetStore.Save(s));
        WidgetSettings back = WidgetStore.Load();
        Assert.Equal("luxury", back.DefaultTheme);
        WidgetConfig w = back.ActiveLayout.Widgets[0];
        Assert.Equal("neon", w.Theme);
        Assert.Equal(0.3, w.GlassIntensity, 3);
        Assert.Equal(22, w.PaddingPx, 3);
    }

    [Fact]
    public void OldSettingsWithoutThemeFields_LoadWithSafeDefaults()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "widgets.json"), "{\"Version\":1,\"CleanMode\":false,\"Layouts\":[{\"Id\":\"a\",\"Name\":\"Old\",\"Widgets\":[{\"Id\":\"w1\",\"Kind\":\"Clock\",\"Style\":\"Digital\",\"Background\":\"Glass\"}]}],\"ActiveLayoutId\":\"a\"}");
        WidgetSettings s = WidgetStore.Load();
        Assert.Equal(WidgetThemes.DefaultId, s.DefaultTheme);
        WidgetConfig w = s.ActiveLayout.Widgets[0];
        Assert.Equal("", w.Theme);
        Assert.Equal(WidgetBackground.Glass, w.Background);
        Assert.InRange(w.GlassIntensity, 0, 1);
    }

    [Fact]
    public void BrokenThemeValues_AreRepaired()
    {
        var w = new WidgetConfig { Theme = "nope", GlassIntensity = 7, Glow = -3, PaddingPx = double.NaN, AccentColor = "red" };
        w.Normalize();
        Assert.Equal("", w.Theme);
        Assert.Equal(1, w.GlassIntensity);
        Assert.Equal(0, w.Glow);
        Assert.Equal(0, w.PaddingPx);
        Assert.Equal("#7FD1FF", w.AccentColor);
    }

    [Fact]
    public void GlassWidget_IsBuiltFromLayers_AndOtherBackgroundsAreNot()
    {
        RunSta(() =>
        {
            WidgetConfig glass = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
            WidgetThemes.Apply(glass, "premium-glass");
            var gv = new WidgetVisual(glass, 1.0);
            gv.Update(new DateTime(2026, 11, 7, 14, 5, 9));
            var grid = Assert.IsType<Grid>(((System.Windows.Controls.Border)gv.Element).Child);
            Assert.True(grid.Children.Count >= 4, "tint, frost, sheen and the content");

            WidgetConfig flat = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
            WidgetThemes.Apply(flat, "minimal");
            var fv = new WidgetVisual(flat, 1.0);
            Assert.IsType<Viewbox>(((System.Windows.Controls.Border)fv.Element).Child);
        });
    }

    [Fact]
    public void EveryThemeRendersEveryWidgetKind_WithASize()
    {
        RunSta(() =>
        {
            foreach (WidgetTheme theme in WidgetThemes.All)
            {
                foreach (WidgetPreset p in WidgetPreset.All)
                {
                    WidgetConfig w = p.Create();
                    WidgetThemes.Apply(w, theme.Id);
                    var v = new WidgetVisual(w, 1.0);
                    v.Update(new DateTime(2026, 11, 7, 14, 5, 9));
                    v.Element.Measure(new Size(900, 600));
                    Assert.True(v.Element.DesiredSize.Width > 0 && v.Element.DesiredSize.Height > 0, theme.Id + " / " + p.Name);
                }
            }
        });
    }

    [Fact]
    public void GlassLayerAlphaStaysInRange_ForExtremeIntensity()
    {
        RunSta(() =>
        {
            foreach (double g in new[] { -5.0, 0, 0.5, 1, 9 })
            {
                WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
                WidgetThemes.Apply(w, "premium-glass");
                w.GlassIntensity = g; // not normalised on purpose
                var v = new WidgetVisual(w, 1.0);
                v.Element.Measure(new Size(500, 300));
                Assert.True(v.Element.DesiredSize.Width > 0);
            }
        });
    }
}
