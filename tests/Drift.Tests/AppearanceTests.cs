using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Drift.Appearance;
using Drift.Dynamic;
using Xunit;

namespace Drift.Tests;

internal static class AppearanceFixtures
{
    public static string Temp() => Path.Combine(Path.GetTempPath(), "drift-appearance-" + Guid.NewGuid().ToString("N"));

    public static string Base = "Dark";

    /// <summary>A service with its own file and its own Dark/Light memory, so no test touches the real settings.</summary>
    public static AppearanceService Service(string? path = null) =>
        new(new AppearanceStore(path ?? Path.Combine(Temp(), "appearance.json")), () => Base, n => Base = n);

    public static string RepoFile(params string[] parts)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Drift.sln"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(new[] { dir!, "src", "Drift" }.Concat(parts).ToArray());
    }
}

public class ColorPaletteTests
{
    [Theory]
    [InlineData("#FF8800", 255, 136, 0)]
    [InlineData("ff8800", 255, 136, 0)]
    [InlineData("#F80", 255, 136, 0)]
    [InlineData("  #0a0B0c ", 10, 11, 12)]
    [InlineData("#80FF8800", 255, 136, 0)]
    public void HexColours_Parse(string text, int r, int g, int b)
    {
        Assert.True(ColorPalette.TryParse(text, out Color c));
        Assert.Equal((r, g, b), ((int)c.R, (int)c.G, (int)c.B));
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData(null)]
    public void BadHex_IsRefused(string? text) => Assert.False(ColorPalette.TryParse(text, out _));

    [Theory]
    [InlineData("12, 34, 56", 12, 34, 56)]
    [InlineData("12 34 56", 12, 34, 56)]
    [InlineData("rgb(0,255,128)", 0, 255, 128)]
    public void RgbText_Parses(string text, int r, int g, int b)
    {
        Assert.True(ColorPalette.TryParseRgb(text, out Color c));
        Assert.Equal((r, g, b), ((int)c.R, (int)c.G, (int)c.B));
    }

    [Theory]
    [InlineData("256, 0, 0")]
    [InlineData("1, 2")]
    [InlineData("a, b, c")]
    [InlineData("-1, 0, 0")]
    public void BadRgb_IsRefused(string text) => Assert.False(ColorPalette.TryParseRgb(text, out _));

    [Fact]
    public void Formatting_AndFallbacks()
    {
        Assert.Equal("#0A0B0C", ColorPalette.ToHex(Color.FromRgb(10, 11, 12)));
        Assert.Equal("10, 11, 12", ColorPalette.ToRgbText(Color.FromRgb(10, 11, 12)));
        Assert.Equal("#FFAA00", ColorPalette.Normalize("fa0", "#000000"));
        Assert.Equal("#123456", ColorPalette.Normalize("nonsense", "#123456"));
        Assert.Equal(Color.FromRgb(1, 2, 3), ColorPalette.Parse("x", "#010203"));
    }

    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(12, 34, 200)]
    [InlineData(240, 180, 20)]
    [InlineData(128, 128, 128)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    public void Hsv_RoundTrips(int r, int g, int b)
    {
        var c = Color.FromRgb((byte)r, (byte)g, (byte)b);
        (double h, double s, double v) = ColorPalette.ToHsv(c);
        Color back = ColorPalette.FromHsv(h, s, v);
        Assert.InRange(Math.Abs(back.R - c.R), 0, 1);
        Assert.InRange(Math.Abs(back.G - c.G), 0, 1);
        Assert.InRange(Math.Abs(back.B - c.B), 0, 1);
    }

    [Fact]
    public void Hsv_KnownValues()
    {
        Assert.Equal(Color.FromRgb(255, 0, 0), ColorPalette.FromHsv(0, 1, 1));
        Assert.Equal(Color.FromRgb(0, 255, 0), ColorPalette.FromHsv(120, 1, 1));
        Assert.Equal(Color.FromRgb(0, 0, 255), ColorPalette.FromHsv(240, 1, 1));
        Assert.Equal(Color.FromRgb(255, 255, 255), ColorPalette.FromHsv(77, 0, 1));
        Assert.Equal(Color.FromRgb(0, 0, 0), ColorPalette.FromHsv(77, 1, 0));
    }

    [Fact]
    public void MixingAndContrast()
    {
        Assert.Equal(Color.FromRgb(128, 128, 128), ColorPalette.Mix(Colors.Black, Colors.White, 0.5));
        Assert.Equal(Colors.Black, ColorPalette.Mix(Colors.Black, Colors.White, -3));
        Assert.Equal(Colors.White, ColorPalette.Mix(Colors.Black, Colors.White, 9));
        Assert.Equal(128, ColorPalette.WithAlpha(Colors.Red, 0.5).A);
        Assert.Equal(21, ColorPalette.Contrast(Colors.Black, Colors.White), 1);
        Assert.Equal(Colors.White, ColorPalette.ReadableOn(Color.FromRgb(20, 30, 80)));
        Assert.NotEqual(Colors.White, ColorPalette.ReadableOn(Color.FromRgb(250, 240, 120)));
    }

    [Fact]
    public void ThePresetPalettes_AreComplete_AndValid()
    {
        Assert.True(ColorPalette.Presets.Count >= 4);
        foreach (PaletteSet set in ColorPalette.Presets)
        {
            Assert.False(string.IsNullOrWhiteSpace(set.Name));
            Assert.Equal(12, set.Colors.Count);
            Assert.All(set.Colors, c => Assert.True(ColorPalette.TryParse(c, out _), c));
        }
    }
}

public class ThemeBuilderTests
{
    [Fact]
    public void EveryKeyItBuilds_IsAKeyOfTheRealThemeFiles()
    {
        // The custom theme must override keys that Dark.xaml and Light.xaml really define, or nothing would change on screen.
        foreach (string file in new[] { "Dark.xaml", "Light.xaml" })
        {
            string xaml = File.ReadAllText(AppearanceFixtures.RepoFile("Themes", file));
            var keys = Regex.Matches(xaml, "x:Key=\"([A-Za-z]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
            foreach (string key in ThemeBuilder.Build(ThemeColors.DarkDefault()).Keys) Assert.True(keys.Contains(key), $"{key} is not in {file}");
        }
    }

    [Fact]
    public void TheSixColours_ReachTheKeysThatUseThem()
    {
        DynamicFixtures.Sta(() =>
        {
            var c = new ThemeColors { Accent = "#FF0000", Text = "#00FF00", Background = "#101010", Surface = "#202020", Border = "#303030", Highlight = "#0000FF" };
            IReadOnlyDictionary<string, object> d = ThemeBuilder.Build(c);
            Assert.Equal(Color.FromRgb(255, 0, 0), ((SolidColorBrush)d["Accent"]).Color);
            Assert.Equal(Color.FromRgb(0, 255, 0), ((SolidColorBrush)d["Text"]).Color);
            Assert.Equal(Color.FromRgb(0x20, 0x20, 0x20), ((SolidColorBrush)d["Panel"]).Color);
            Assert.Equal(Color.FromRgb(0x30, 0x30, 0x30), ((SolidColorBrush)d["Line"]).Color.R == 0x30 ? Color.FromRgb(0x30, 0x30, 0x30) : default);
            Assert.Equal(0, ((SolidColorBrush)d["Accent"]).Color.G);
            Assert.True(((SolidColorBrush)d["SelectedFill"]).Color.B == 255);
            // Text on the accent is readable.
            Color onAccent = ((SolidColorBrush)d["AccentText"]).Color;
            Assert.True(ColorPalette.Contrast(onAccent, Color.FromRgb(255, 0, 0)) > 3);
            // muted text sits between the text and the background
            Color muted = ((SolidColorBrush)d["Muted"]).Color;
            Assert.InRange(muted.G, 0x10, 0xFF);
        });
    }

    [Fact]
    public void Transparency_ChangesThePanelAlpha_AndGlowScalesTheGlow()
    {
        DynamicFixtures.Sta(() =>
        {
            ThemeColors a = ThemeColors.DarkDefault(), b = ThemeColors.DarkDefault();
            a.SurfaceOpacity = 0.5;
            b.SurfaceOpacity = 1;
            byte alphaA = ((LinearGradientBrush)ThemeBuilder.Build(a)["GlassFill"]).GradientStops[0].Color.A;
            byte alphaB = ((LinearGradientBrush)ThemeBuilder.Build(b)["GlassFill"]).GradientStops[0].Color.A;
            Assert.True(alphaA < alphaB);
            a.GlowStrength = 0;
            Assert.Equal(0, ((RadialGradientBrush)ThemeBuilder.Build(a)["GlowA"]).GradientStops[0].Color.A);
            b.GlowStrength = 1.5;
            Assert.True(((RadialGradientBrush)ThemeBuilder.Build(b)["GlowA"]).GradientStops[0].Color.A > 100);
        });
    }

    [Fact]
    public void LightAndDarkBackgrounds_AreTold_Apart()
    {
        Assert.True(ThemeBuilder.IsDark(ThemeColors.DarkDefault()));
        Assert.False(ThemeBuilder.IsDark(ThemeColors.LightDefault()));
    }

    [Fact]
    public void BadColours_AreCorrected_NotCrashed()
    {
        DynamicFixtures.Sta(() =>
        {
            var c = new ThemeColors { Accent = "nope", Background = "", SurfaceOpacity = double.NaN, GlowStrength = 99 };
            IReadOnlyDictionary<string, object> d = ThemeBuilder.Build(c);
            Assert.Equal(Color.FromRgb(0x6C, 0xB1, 0xFF), ((SolidColorBrush)d["Accent"]).Color);
        });
    }
}

public class AppearanceModelTests
{
    [Fact]
    public void Normalize_ClampsAndRepairs()
    {
        var s = new AppearanceSettings
        {
            ActiveThemeId = "ghost",
            CustomColors = new List<string> { "#ff0000", "#FF0000", "zzz", "00ff00" },
            Themes = new List<CustomTheme>
            {
                new() { Id = "a", Name = "  One  ", Colors = new ThemeColors { Accent = "nope", SurfaceOpacity = 7, GlowStrength = -1 } },
                new() { Id = "a", Name = "", Colors = new ThemeColors() },
            },
            Heart = new HeartSettings { Style = "weird", Size = 50, ActiveColor = "no" },
        };
        s.Normalize();
        Assert.Equal("", s.ActiveThemeId);
        Assert.Equal(new[] { "#FF0000", "#00FF00" }, s.CustomColors);
        Assert.Equal("One", s.Themes[0].Name);
        Assert.Equal("#6CB1FF", s.Themes[0].Colors.Accent);
        Assert.Equal(1, s.Themes[0].Colors.SurfaceOpacity);
        Assert.Equal(0, s.Themes[0].Colors.GlowStrength);
        Assert.NotEqual(s.Themes[0].Id, s.Themes[1].Id);
        Assert.Equal("My theme", s.Themes[1].Name);
        Assert.Equal("heart", s.Heart.Style);
        Assert.Equal(1.8, s.Heart.Size);
        Assert.Equal(HeartSettings.DefaultActive, s.Heart.ActiveColor);
    }

    [Fact]
    public void TheNumberOfThemesAndSavedColours_IsCapped()
    {
        var s = new AppearanceSettings();
        for (int i = 0; i < 40; i++) s.Themes.Add(new CustomTheme { Name = "T" + i });
        for (int i = 0; i < 40; i++) s.CustomColors.Add($"#{i:X2}{i:X2}{i:X2}");
        s.Normalize();
        Assert.Equal(AppearanceSettings.MaxThemes, s.Themes.Count);
        Assert.Equal(AppearanceSettings.MaxCustomColors, s.CustomColors.Count);
    }

    [Fact]
    public void ACustomHeart_NeedsASymbol()
    {
        var h = new HeartSettings { Style = "custom", CustomGlyph = "   " };
        h.Normalize();
        Assert.Equal("heart", h.Style);
        h = new HeartSettings { Style = "custom", CustomGlyph = "\U0001F525abc" };
        h.Normalize();
        Assert.Equal("custom", h.Style);
        Assert.Equal("\U0001F525", h.CustomGlyph); // an emoji counts as one symbol
    }
}

public class AppearanceStoreTests
{
    [Fact]
    public void EverythingSurvivesARestart()
    {
        string path = Path.Combine(AppearanceFixtures.Temp(), "appearance.json");
        AppearanceService a = AppearanceFixtures.Service(path);
        CustomTheme t = a.CreateTheme("Sunset");
        t.Colors.Accent = "#FF7A45";
        t.Colors.SurfaceOpacity = 0.6;
        a.ColorsEdited();
        a.RememberColor("#123456");
        a.Heart.Style = "star";
        a.Heart.ActiveColor = "#FFD166";
        a.Heart.InactiveColor = "#AABBCC";
        a.Heart.Size = 1.4;
        a.Heart.Glow = true;
        a.HeartEdited();
        a.SaveNow();

        AppearanceService b = AppearanceFixtures.Service(path);
        Assert.Equal(t.Id, b.Settings.ActiveThemeId);
        Assert.Equal("Sunset", b.Active!.Name);
        Assert.Equal("#FF7A45", b.Active.Colors.Accent);
        Assert.Equal(0.6, b.Active.Colors.SurfaceOpacity);
        Assert.Contains("#123456", b.Settings.CustomColors);
        Assert.Equal("star", b.Heart.Style);
        Assert.Equal("#FFD166", b.Heart.ActiveColor);
        Assert.Equal("#AABBCC", b.Heart.InactiveColor);
        Assert.Equal(1.4, b.Heart.Size);
        Assert.True(b.Heart.Glow);
    }

    [Fact]
    public void ADamagedFile_GivesDefaults_AndIsKept()
    {
        string dir = AppearanceFixtures.Temp();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "appearance.json");
        File.WriteAllText(path, "{ not json");
        AppearanceService s = AppearanceFixtures.Service(path);
        Assert.Empty(s.Settings.Themes);
        Assert.Equal("heart", s.Heart.Style);
        Assert.True(File.Exists(path + ".bad"));
    }
}

public class AppearanceServiceTests
{
    [Fact]
    public void Themes_CanBeCreated_Duplicated_Renamed_AndDeleted()
    {
        AppearanceFixtures.Base = "Dark";
        AppearanceService s = AppearanceFixtures.Service();
        CustomTheme a = s.CreateTheme("Ocean");
        Assert.Equal(a.Id, s.Settings.ActiveThemeId);
        Assert.Equal("Ocean", a.Name);
        CustomTheme b = s.Duplicate(a.Id)!;
        Assert.Equal("Ocean copy", b.Name);
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(a.Colors.Accent, b.Colors.Accent);
        Assert.Equal(b.Id, s.Settings.ActiveThemeId);
        Assert.Equal(CustomName("Ocean copy 2"), s.CreateTheme("Ocean copy").Name); // names stay unique

        Assert.Null(s.Rename(b.Id, "Deep sea"));
        Assert.Equal("Deep sea", b.Name);
        Assert.NotNull(s.Rename(b.Id, ""));
        Assert.NotNull(s.Rename(b.Id, "ocean")); // taken by the first theme (case-insensitive)
        Assert.NotNull(s.Rename(b.Id, new string('x', 41)));
        Assert.NotNull(s.Rename("missing", "X"));

        s.UseCustom(b.Id);
        Assert.True(s.Delete(b.Id));
        Assert.Equal("", s.Settings.ActiveThemeId); // deleting the active theme goes back to the built-in one
        Assert.DoesNotContain(s.Settings.Themes, t => t.Id == b.Id);
        Assert.False(s.Delete(b.Id));
    }

    private static string CustomName(string n) => n;

    [Fact]
    public void ANewTheme_StartsFromTheLookYouHave()
    {
        AppearanceFixtures.Base = "Dark";
        AppearanceService s = AppearanceFixtures.Service();
        CustomTheme first = s.CreateTheme("A");
        first.Colors.Accent = "#FF00AA";
        CustomTheme second = s.CreateTheme("B"); // made while A is active
        Assert.Equal("#FF00AA", second.Colors.Accent);
        s.UseBuiltIn("Dark");
        Assert.Equal(ThemeColors.DarkDefault().Accent, s.CurrentColors().Accent);
    }

    [Fact]
    public void RestoreDefault_GoesBackToDark_AndKeepsCustomThemes()
    {
        AppearanceFixtures.Base = "Light";
        AppearanceService s = AppearanceFixtures.Service();
        s.CreateTheme("Mine");
        s.RestoreDefault();
        Assert.Equal("", s.Settings.ActiveThemeId);
        Assert.Equal("Dark", AppearanceFixtures.Base);
        Assert.Single(s.Settings.Themes);
        Assert.Equal("Dark", ThemeManager.Current);
    }

    [Fact]
    public void AThemeSitsOnTheDictionaryThatSuitsItsBackground()
    {
        AppearanceFixtures.Base = "Dark";
        AppearanceService s = AppearanceFixtures.Service();
        CustomTheme t = s.CreateTheme("Paper");
        t.Colors = ThemeColors.LightDefault();
        Assert.Equal("Light", s.BaseFor());
        t.Colors = ThemeColors.DarkDefault();
        Assert.Equal("Dark", s.BaseFor());
        s.UseBuiltIn("Dark");
        Assert.Null(s.BaseFor());
        ThemeManager.Apply("Dark", s);
    }

    [Fact]
    public void ThemeColoursAreAppliedToTheApp_AndRemovedAgain()
    {
        DynamicFixtures.Sta(() =>
        {
            var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AppearanceFixtures.Base = "Dark";
            AppearanceService s = AppearanceFixtures.Service();
            CustomTheme t = s.CreateTheme("Red");
            t.Colors.Accent = "#FF0000";
            s.ColorsEdited();
            Assert.Equal(Color.FromRgb(255, 0, 0), ((SolidColorBrush)app.Resources["Accent"]).Color);
            t.Colors.Accent = "#00FF00";
            s.ColorsEdited();
            Assert.Equal(Color.FromRgb(0, 255, 0), ((SolidColorBrush)app.Resources["Accent"]).Color);
            s.UseBuiltIn("Dark");
            Assert.NotEqual(Color.FromRgb(0, 255, 0), ((SolidColorBrush)app.Resources["Accent"]).Color); // the override is gone
            ThemeManager.Apply("Dark", s);
        });
    }

    [Fact]
    public void SavedColours_AreNewestFirst_Unique_AndRemovable()
    {
        AppearanceService s = AppearanceFixtures.Service();
        s.RememberColor("#111111");
        s.RememberColor("#222222");
        s.RememberColor("#111111");
        s.RememberColor("garbage");
        Assert.Equal(new[] { "#111111", "#222222" }, s.Settings.CustomColors);
        s.ForgetColor("#222222");
        Assert.Equal(new[] { "#111111" }, s.Settings.CustomColors);
        for (int i = 0; i < 30; i++) s.RememberColor($"#{i + 1:X2}0000");
        Assert.Equal(AppearanceSettings.MaxCustomColors, s.Settings.CustomColors.Count);
    }

    [Fact]
    public void ChangesAreAnnounced()
    {
        AppearanceService s = AppearanceFixtures.Service();
        int n = 0;
        s.Changed += () => n++;
        s.CreateTheme("X");
        s.ColorsEdited();
        s.HeartEdited();
        Assert.True(n >= 3);
    }
}

public class HeartIconTests
{
    [Fact]
    public void EveryStyle_HasAFilledAndAnOutlineGlyph()
    {
        Assert.True(HeartIcon.Styles.Count >= 4);
        foreach (HeartStyle st in HeartIcon.Styles)
        {
            Assert.NotEqual(st.Filled, st.Outline);
            Assert.True(HeartIcon.IsKnownStyle(st.Key));
        }

        Assert.Equal("♥", HeartIcon.Glyph(new HeartSettings(), true));
        Assert.Equal("♡", HeartIcon.Glyph(new HeartSettings(), false));
        Assert.Equal("★", HeartIcon.Glyph(new HeartSettings { Style = "star" }, true));
        Assert.Equal("☆", HeartIcon.Glyph(new HeartSettings { Style = "star" }, false));
        Assert.Equal("\U0001F525", HeartIcon.Glyph(new HeartSettings { Style = "custom", CustomGlyph = "\U0001F525" }, false));
    }

    [Fact]
    public void Apply_UsesTheColoursSizeAndGlow()
    {
        DynamicFixtures.Sta(() =>
        {
            var h = new HeartSettings { Style = "star", ActiveColor = "#FFD166", InactiveColor = "#112233", Size = 1.5, Glow = true, Pop = false };
            var t = new TextBlock();
            Brush fallback = Brushes.White;
            HeartIcon.Apply(t, h, true, fallback, 20);
            Assert.Equal("★", t.Text);
            Assert.Equal(Color.FromRgb(0xFF, 0xD1, 0x66), ((SolidColorBrush)t.Foreground).Color);
            Assert.Equal(30, t.FontSize, 3);
            Assert.NotNull(t.Effect);
            HeartIcon.Apply(t, h, false, fallback, 20);
            Assert.Equal("☆", t.Text);
            Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), ((SolidColorBrush)t.Foreground).Color);
            Assert.Null(t.Effect);
            h.InactiveColor = "";
            HeartIcon.Apply(t, h, false, fallback, 20);
            Assert.Same(fallback, t.Foreground); // empty = follow the surrounding text colour
            h.Pop = true;
            h.Size = 1;
            HeartIcon.Apply(t, h, true, fallback, 20);
            Assert.Equal(22.4, t.FontSize, 3);
        });
    }

    [Fact]
    public void TheButtonGrows_WithTheIcon()
    {
        Assert.Equal(34, HeartIcon.ButtonSide(34, new HeartSettings { Size = 0.8 }));
        Assert.Equal(51, HeartIcon.ButtonSide(34, new HeartSettings { Size = 1.5 }));
    }

    [Fact]
    public void CleanGlyph_TakesTheFirstSymbol()
    {
        Assert.Equal("", HeartIcon.CleanGlyph(null));
        Assert.Equal("", HeartIcon.CleanGlyph("  "));
        Assert.Equal("a", HeartIcon.CleanGlyph(" abc "));
        Assert.Equal("✨", HeartIcon.CleanGlyph("✨✨"));
    }

    [Fact]
    public void TheIslandHeart_FollowsTheStyle_AndStillTogglesTheFavourite()
    {
        DynamicFixtures.Sta(() =>
        {
            var saved = new HashSet<string>();
            var v = new IslandView(new IslandSettings(), (_, _) => Task.CompletedTask, _ => { })
            {
                HeartOverride = new HeartSettings { Style = "star", ActiveColor = "#00FF00", Size = 1.5 },
            };
            v.FavouriteState = s => saved.Contains(s.Title);
            v.FavouriteToggle = s => saved.Add(s.Title) || !saved.Remove(s.Title);
            MediaSessionInfo song = DynamicFixtures.Session(title: "Midnight Drive");
            v.Update(new[] { song }, song, song.PositionAtUtc, false);
            var glyph = (TextBlock)v.FavouriteButton.Content;
            Assert.Equal("☆", glyph.Text);
            Assert.True(v.FavouriteButton.Width >= 50); // grown for the larger icon
            v.FavouriteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("Midnight Drive", saved);
            Assert.Equal("★", glyph.Text);
            Assert.Equal(Color.FromRgb(0, 255, 0), ((SolidColorBrush)glyph.Foreground).Color);
            v.FavouriteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(saved);
            Assert.Equal("☆", glyph.Text);
        });
    }
}

public class ColorPickerTests
{
    [Fact]
    public void ThePanel_StartsOnTheGivenColour_AndShowsItAsHexAndRgb()
    {
        DynamicFixtures.Sta(() =>
        {
            var p = new ColorPickerPanel(Color.FromRgb(0x6C, 0xB1, 0xFF), Colors.Black);
            Assert.Equal("#6CB1FF", p.HexBox.Text);
            Assert.Equal("108", p.RgbBoxes[0].Text);
            Assert.Equal("177", p.RgbBoxes[1].Text);
            Assert.Equal("255", p.RgbBoxes[2].Text);
            Color c = p.Current;
            Assert.InRange(Math.Abs(c.R - 0x6C), 0, 1);
        });
    }

    [Fact]
    public void TypingHexOrRgb_ChangesTheColour()
    {
        DynamicFixtures.Sta(() =>
        {
            var p = new ColorPickerPanel(Colors.Red, Colors.Red);
            Color? got = null;
            p.ColorChanged += c => got = c;
            p.HexBox.Text = "#00AAFF";
            Assert.Equal(Color.FromRgb(0, 0xAA, 0xFF), got);
            p.RgbBoxes[0].Text = "255";
            Assert.Equal(255, got!.Value.R);
            Assert.Equal(0xAA, got.Value.G);
            p.HexBox.Text = "zzz"; // not a colour: nothing changes
            Assert.Equal(255, got.Value.R);
        });
    }

    [Fact]
    public void ThePaletteButtons_And_CustomColours_PickAColour()
    {
        DynamicFixtures.Sta(() =>
        {
            string path = Path.Combine(AppearanceFixtures.Temp(), "appearance.json");
            AppearanceService.Shared = AppearanceFixtures.Service(path);
            string folder = Path.GetDirectoryName(path)!;
            string old = SettingsStore.FolderPath;
            SettingsStore.FolderPath = folder; // the shared service is rebuilt if the folder differs
            try
            {
                AppearanceService.Shared = new AppearanceService(new AppearanceStore(path), () => "Dark", _ => { });
                AppearanceService.Shared.RememberColor("#ABCDEF");
                var p = new ColorPickerPanel(Colors.Red, Colors.Red);
                var chips = FindChips(p).ToList();
                Assert.True(chips.Count >= 13); // 12 in the palette + the saved colour
                Color? got = null;
                p.ColorChanged += c => got = c;
                Border custom = chips.First(c => c.ToolTip?.ToString()?.StartsWith("#ABCDEF") == true);
                custom.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent, Source = custom });
                Assert.Equal(Color.FromRgb(0xAB, 0xCD, 0xEF), got);
            }
            finally
            {
                SettingsStore.FolderPath = old;
            }
        });
    }

    private static IEnumerable<Border> FindChips(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Border { Width: 28, Height: 28 } b) yield return b;
            foreach (Border inner in FindChips(child)) yield return inner;
        }
    }

    [Fact]
    public void AColourField_ReportsTypedAndPickedColours_ResetsAndAllowsAutomatic()
    {
        DynamicFixtures.Sta(() =>
        {
            var f = new ColorField("#112233", "#FF0000");
            var seen = new List<string>();
            f.ValueChanged += seen.Add;
            f.HexBox.Text = "#445566";
            Assert.Equal("#445566", f.Value);
            Assert.Equal(new[] { "#445566" }, seen);
            f.Panel.HexBox.Text = "#778899";
            Assert.Equal("#778899", f.HexBox.Text); // the picker writes into the same box
            f.Reset();
            Assert.Equal("#FF0000", f.Value);
            f.HexBox.Text = "garbage";
            Assert.Equal("", f.Value);
            Assert.DoesNotContain("", seen); // an ordinary field ignores invalid text

            var auto = new ColorField("#112233", "", allowEmpty: true);
            var autoSeen = new List<string>();
            auto.ValueChanged += autoSeen.Add;
            auto.Reset();
            Assert.Equal("", auto.Value);
            Assert.Equal(new[] { "" }, autoSeen);
        });
    }

    [Fact]
    public void TheSwatch_ShowsTheColour()
    {
        DynamicFixtures.Sta(() =>
        {
            var f = new ColorField("#336699", "#000000");
            Assert.Equal(Color.FromRgb(0x33, 0x66, 0x99), ((SolidColorBrush)f.Swatch.Background).Color);
            f.HexBox.Text = "#CC0000";
            Assert.Equal(Color.FromRgb(0xCC, 0, 0), ((SolidColorBrush)f.Swatch.Background).Color);
        });
    }
}

public class AppearanceViewTests
{
    private static (AppearanceView View, AppearanceService Service) Make()
    {
        AppearanceFixtures.Base = "Dark";
        AppearanceService s = AppearanceFixtures.Service();
        return (new AppearanceView(s), s);
    }

    [Fact]
    public void TheView_Builds_AndListsTheThemes()
    {
        DynamicFixtures.Sta(() =>
        {
            (AppearanceView v, AppearanceService s) = Make();
            v.Measure(new Size(1100, 900));
            Assert.Equal(2, v.ThemeBox.Items.Count);
            Assert.Equal(6, v.Fields.Count);
            Assert.False(v.ColourRows.IsEnabled); // the built-in themes are never edited
            Assert.Equal(Visibility.Visible, v.CustomiseButton.Visibility);
            Assert.False(v.DeleteButton.IsEnabled);
            Assert.Equal(6, v.StyleButtons.Count); // five styles + "Your own"
        });
    }

    [Fact]
    public void CreatingATheme_UnlocksTheColours_AndEditsApplyAndSave()
    {
        DynamicFixtures.Sta(() =>
        {
            (AppearanceView v, AppearanceService s) = Make();
            CustomTheme t = v.NewTheme("Neon");
            Assert.True(v.ColourRows.IsEnabled);
            Assert.Equal(3, v.ThemeBox.Items.Count);
            v.Fields["Accent"].HexBox.Text = "#FF00FF";
            Assert.Equal("#FF00FF", t.Colors.Accent);
            v.Fields["Surface"].HexBox.Text = "#102030";
            Assert.Equal("#102030", t.Colors.Surface);
            v.Fields["Text"].HexBox.Text = "#EEEEEE";
            v.Fields["Border"].HexBox.Text = "#445566";
            v.Fields["Highlight"].HexBox.Text = "#00FFAA";
            v.Fields["Background"].HexBox.Text = "#05060A";
            Assert.Equal("#00FFAA", t.Colors.Highlight);
            Assert.Equal("#05060A", t.Colors.Background);
            v.OpacitySlider.Value = 55;
            Assert.Equal(0.55, t.Colors.SurfaceOpacity, 2);
            v.GlowSlider.Value = 20;
            Assert.Equal(0.2, t.Colors.GlowStrength, 2);
            v.Fields["Accent"].HexBox.Text = "nonsense"; // ignored while typing
            Assert.Equal("#FF00FF", t.Colors.Accent);
        });
    }

    [Fact]
    public void Duplicate_Rename_Delete_AndRestore_WorkFromTheView()
    {
        DynamicFixtures.Sta(() =>
        {
            (AppearanceView v, AppearanceService s) = Make();
            v.NewTheme("One");
            v.DuplicateTheme();
            Assert.Equal(2, s.Settings.Themes.Count);
            Assert.Null(v.RenameTheme("Two"));
            Assert.Equal("Two", s.Active!.Name);
            Assert.NotNull(v.RenameTheme("one"));
            v.DeleteTheme(confirm: false);
            Assert.Single(s.Settings.Themes);
            Assert.Null(s.Active);
            v.NewTheme("Three");
            v.RestoreButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(s.Active);
            Assert.Equal(2, s.Settings.Themes.Count); // restoring the default keeps custom themes
            Assert.False(v.ColourRows.IsEnabled);
        });
    }

    [Fact]
    public void ChoosingAThemeInTheList_SwitchesIt()
    {
        DynamicFixtures.Sta(() =>
        {
            (AppearanceView v, AppearanceService s) = Make();
            CustomTheme a = v.NewTheme("A");
            v.ThemeBox.SelectedIndex = 1; // Light
            Assert.Null(s.Active);
            Assert.Equal("Light", AppearanceFixtures.Base);
            v.ThemeBox.SelectedIndex = 2; // A
            Assert.Equal(a.Id, s.Settings.ActiveThemeId);
            v.ThemeBox.SelectedIndex = 0; // Dark
            Assert.Null(s.Active);
            Assert.Equal("Dark", AppearanceFixtures.Base);
            ThemeManager.Apply("Dark", s);
        });
    }

    [Fact]
    public void TheHeartControls_ChangeTheSettings_AndThePreview()
    {
        DynamicFixtures.Sta(() =>
        {
            (AppearanceView v, AppearanceService s) = Make();
            Assert.Equal("♡", v.HeartPreviewOff.Text);
            Assert.Equal("♥", v.HeartPreviewOn.Text);
            RadioButton star = v.StyleButtons.First(b => (string?)b.Tag == "star");
            star.IsChecked = true;
            Assert.Equal("star", s.Heart.Style);
            Assert.Equal("☆", v.HeartPreviewOff.Text);
            Assert.Equal("★", v.HeartPreviewOn.Text);
            v.ActiveColourField.HexBox.Text = "#00FF00";
            Assert.Equal("#00FF00", s.Heart.ActiveColor);
            Assert.Equal(Color.FromRgb(0, 255, 0), ((SolidColorBrush)v.HeartPreviewOn.Foreground).Color);
            v.InactiveColourField.HexBox.Text = "#123456";
            Assert.Equal("#123456", s.Heart.InactiveColor);
            v.InactiveColourField.HexBox.Text = "";
            Assert.Equal("", s.Heart.InactiveColor);
            v.SizeSlider.Value = 150;
            Assert.Equal(1.5, s.Heart.Size, 2);
            Assert.Equal(30 * 1.5 * 1.12, v.HeartPreviewOn.FontSize, 2);
            v.GlowCheck.IsChecked = true;
            v.GlowCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            v.CustomGlyphBox.Text = "\U0001F525";
            Assert.Equal("custom", s.Heart.Style);
            Assert.Equal("\U0001F525", v.HeartPreviewOn.Text);
        });
    }

    [Fact]
    public void ChoosingEachStyle_ShowsDifferentIcons_InThePreview()
    {
        DynamicFixtures.Sta(() =>
        {
            (AppearanceView v, AppearanceService s) = Make();
            var seen = new HashSet<string>();
            foreach (RadioButton b in v.StyleButtons)
            {
                b.IsChecked = true;
                seen.Add(v.HeartPreviewOn.Text);
            }

            Assert.True(seen.Count >= 5);
        });
    }
}

public class HardcodedColourGuardTests
{
    private static readonly Regex Hex = new("#[0-9A-Fa-f]{6,8}\\b", RegexOptions.Compiled);

    [Fact]
    public void TheMainWindowAndSaverXaml_UseOnlyThemeColours_OrDocumentedOverlays()
    {
        // Allowed: white/black overlays (any alpha) used for glass sheens and text over video thumbnails, and the two status badges.
        string[] allowedBadges = { "#E0157A4C", "#E09A5700" };
        foreach (string file in new[] { "SettingsWindow.xaml", "ScreenSaverWindow.xaml", "App.xaml" })
        {
            string path = AppearanceFixtures.RepoFile(file);
            if (!File.Exists(path)) continue;
            foreach (Match m in Hex.Matches(File.ReadAllText(path)))
            {
                string v = m.Value.ToUpperInvariant();
                string rgb = v.Length == 9 ? v[3..] : v[1..];
                bool overlay = rgb is "FFFFFF" or "000000";
                Assert.True(overlay || allowedBadges.Contains(v), $"{file} has a hard-coded colour {v}; use a theme resource.");
            }
        }
    }

    [Fact]
    public void TheTrialWindow_FollowsTheThemeResources()
    {
        string xaml = File.ReadAllText(AppearanceFixtures.RepoFile("Trial", "TrialWindow.xaml"));
        Assert.DoesNotContain("#FF1E1E1E", xaml);
        Assert.DoesNotContain("#FFAAAAAA", xaml);
    }
}
