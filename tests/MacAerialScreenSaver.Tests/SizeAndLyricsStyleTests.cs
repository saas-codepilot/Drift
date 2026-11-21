using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MacAerialScreenSaver.Dynamic;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class IslandSizeSettingsTests
{
    [Fact]
    public void Defaults_AreThePresetsOwnSizes()
    {
        var s = new IslandSettings();
        IslandPreset classic = IslandPresets.Find("classic"), card = IslandPresets.Find("artwork"), bar = IslandPresets.Find("bar");
        Assert.Equal(376, IslandSizes.ExpandedWidth(s, classic));
        Assert.Equal(352, IslandSizes.ExpandedWidth(s, card));
        Assert.Equal(262, IslandSizes.CompactWidth(s, classic));
        Assert.Equal(300, IslandSizes.CompactWidth(s, card));
        Assert.Equal(360, IslandSizes.CompactWidth(s, bar));
        Assert.Equal(IslandSizes.DefaultLyricsHeight, s.LyricsHeight);
    }

    [Fact]
    public void Normalize_KeepsEverySizeInRange_AndRepairsGarbage()
    {
        var s = new IslandSettings { ExpandedWidth = 5000, CompactWidth = 3, LyricsHeight = double.NaN, CompactExtraHeight = -9 };
        s.Normalize();
        Assert.Equal(IslandSizes.MaxExpandedWidth, s.ExpandedWidth);
        Assert.Equal(IslandSizes.MinCompactWidth, s.CompactWidth);
        Assert.Equal(IslandSizes.DefaultLyricsHeight, s.LyricsHeight);
        Assert.Equal(0, s.CompactExtraHeight);
        var neg = new IslandSettings { ExpandedWidth = -4, CompactWidth = double.NaN };
        neg.Normalize();
        Assert.Equal(0, neg.ExpandedWidth);
        Assert.Equal(0, neg.CompactWidth);
    }

    [Fact]
    public void ASettingsFileFromBefore_LoadsWithDefaults_AndNewValuesSurviveASaveAndLoad()
    {
        IslandSettings old = JsonSerializer.Deserialize<IslandSettings>("{\"Scale\":1.2}")!;
        old.Normalize();
        Assert.Equal(1.2, old.Scale);
        Assert.Equal(0, old.ExpandedWidth);
        Assert.Equal(15, old.LyricsText.Size);

        var s = new IslandSettings { ExpandedWidth = 520, LyricsHeight = 180, CompactWidth = 300, CompactExtraHeight = 10 };
        s.LyricsText.Size = 22;
        s.LyricsText.Font = "Georgia";
        s.LyricsText.Color = "#FFD166";
        IslandSettings back = s.Clone();
        back.Normalize();
        Assert.Equal(520, back.ExpandedWidth);
        Assert.Equal(180, back.LyricsHeight);
        Assert.Equal(300, back.CompactWidth);
        Assert.Equal(10, back.CompactExtraHeight);
        Assert.Equal(22, back.LyricsText.Size);
        Assert.Equal("Georgia", back.LyricsText.Font);
        Assert.Equal("#FFD166", back.LyricsText.Color);
    }

    [Fact]
    public void TheGripDrag_ChangesWidthAndHeightOnTheirOwn_WithinLimits()
    {
        (double w, double h) = IslandResize.Sizes(376, 100, 50, 30);
        Assert.Equal(476, w); // the Island is centred, so the width grows twice as far as the pointer
        Assert.Equal(130, h);
        (w, h) = IslandResize.Sizes(376, 100, 0, 80);
        Assert.Equal(376, w);
        Assert.Equal(180, h);
        (w, h) = IslandResize.Sizes(376, 100, -500, -500);
        Assert.Equal(IslandSizes.MinExpandedWidth, w);
        Assert.Equal(IslandSizes.MinLyricsHeight, h);
        (w, h) = IslandResize.Sizes(376, 100, 5000, 5000);
        Assert.Equal(IslandSizes.MaxExpandedWidth, w);
        Assert.Equal(IslandSizes.MaxLyricsHeight, h);
    }
}

[Collection("LyricsTiming")]
public class IslandSizeViewTests
{
    private static MediaSessionInfo Track() => DynamicFixtures.Session("Spotify.exe", "Midnight Drive");

    private static IslandView Build(IslandSettings s, bool expanded)
    {
        var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded };
        MediaSessionInfo t = Track();
        v.Update(new[] { t }, t, DateTime.UtcNow, false);
        v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        v.Arrange(new Rect(new Point(0, 0), v.DesiredSize));
        return v;
    }

    [Fact]
    public void TheExpandedWidth_Follows_TheSetting()
    {
        DynamicFixtures.Sta(() =>
        {
            double narrow = Build(new IslandSettings { ExpandedWidth = 400 }, true).DesiredSize.Width;
            double wide = Build(new IslandSettings { ExpandedWidth = 600 }, true).DesiredSize.Width;
            Assert.Equal(200, wide - narrow, 1);
        });
    }

    [Fact]
    public void TheCollapsedWidthAndHeight_FollowTheirSettings_Independently()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandView normal = Build(new IslandSettings(), false);
            IslandView wide = Build(new IslandSettings { CompactWidth = 400 }, false);
            IslandView tall = Build(new IslandSettings { CompactExtraHeight = 20 }, false);
            Assert.Equal(138, wide.DesiredSize.Width - normal.DesiredSize.Width, 1);
            Assert.Equal(normal.DesiredSize.Height, wide.DesiredSize.Height, 1);
            Assert.Equal(20, tall.DesiredSize.Height - normal.DesiredSize.Height, 1);
            Assert.Equal(normal.DesiredSize.Width, tall.DesiredSize.Width, 1);
        });
    }

    [Fact]
    public void TheLyricsHeight_ChangesOnlyTheHeight_AndApplySizesDoesNotRebuild()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings { ShowLyrics = true };
            IslandView v = Build(s, true);
            LyricsPanel panel = v.Lyrics!;
            double w = v.DesiredSize.Width, h = v.DesiredSize.Height;
            Assert.Equal(LyricsPanel.HeaderHeight + 100 + 4, panel.Height);
            s.LyricsHeight = 220;
            s.ExpandedWidth = 500;
            v.ApplySizes();
            Assert.Same(panel, v.Lyrics); // changed in place, nothing rebuilt
            Assert.Equal(LyricsPanel.HeaderHeight + 220 + 4, panel.Height);
            Assert.Equal(500, v.ExpandedContentWidth);
            IslandView fresh = Build(s, true); // a view built with the same settings is exactly that much bigger
            Assert.Equal(120, fresh.DesiredSize.Height - h, 1);
            Assert.Equal(124, fresh.DesiredSize.Width - w, 1);
        });
    }

    [Fact]
    public void TheScale_StillScalesEverythingTogether()
    {
        DynamicFixtures.Sta(() =>
        {
            Size one = Build(new IslandSettings { Scale = 1.0 }, true).DesiredSize;
            Size two = Build(new IslandSettings { Scale = 1.5 }, true).DesiredSize;
            Assert.Equal(1.5, two.Width / one.Width, 2);
            Assert.Equal(1.5, two.Height / one.Height, 2);
        });
    }
}

[Collection("LyricsTiming")]
public class LyricsTextStyleTests
{
    private static LyricsState Found(string key = "k") =>
        new(LyricsStatus.Found, key, Enumerable.Range(0, 20).Select(i => new LyricLine(TimeSpan.FromSeconds(i * 10), "line " + i)).ToList(), "", "", "LRCLIB");

    private static LyricsPanel Panel(LyricsStyle? style = null, double height = 100)
    {
        var p = new LyricsPanel(Brushes.White, Brushes.Gray, style, height);
        p.Show(Found(), "k", TimeSpan.FromSeconds(105)); // line 10
        return p;
    }

    [Fact]
    public void Default_ShowsOneLineEachSide_LikeBefore()
    {
        DynamicFixtures.Sta(() =>
        {
            LyricsPanel p = Panel();
            Assert.Equal(3, p.SyncedLineCount);
            Assert.Equal("line 10", p.CurrentLine);
            Assert.Equal(new[] { "line 9", "line 11" }, p.SurroundingBlocks.Select(b => b.Text).ToArray());
            Assert.Equal(15, p.CurrentBlock.FontSize);
            Assert.Equal(TextAlignment.Center, p.CurrentBlock.TextAlignment);
        });
    }

    [Fact]
    public void MoreLinesAround_AreShown_WhenTheLyricsAreTallEnough_AndLimitedWhenNot()
    {
        DynamicFixtures.Sta(() =>
        {
            LyricsPanel tall = Panel(new LyricsStyle { ContextLines = 3 }, 260);
            Assert.Equal(7, tall.SyncedLineCount);
            Assert.Equal(new[] { "line 7", "line 8", "line 9", "line 11", "line 12", "line 13" }, tall.SurroundingBlocks.Select(b => b.Text).ToArray());
            LyricsPanel small = Panel(new LyricsStyle { ContextLines = 4 }, 100);
            Assert.Equal(3, small.SyncedLineCount); // 4 were asked for, one fits
            LyricsPanel none = Panel(new LyricsStyle { ContextLines = 0 });
            Assert.Equal(1, none.SyncedLineCount);
            Assert.Equal("line 10", none.CurrentLine);
        });
    }

    [Fact]
    public void TheNearEndOfTheSong_ShowsEmptyLinesInsteadOfCrashing()
    {
        DynamicFixtures.Sta(() =>
        {
            var p = new LyricsPanel(Brushes.White, Brushes.Gray, new LyricsStyle { ContextLines = 3 }, 260);
            p.Show(Found(), "k", TimeSpan.FromSeconds(195));
            Assert.Equal("line 19", p.CurrentLine);
            Assert.Equal(new[] { "line 16", "line 17", "line 18", "", "", "" }, p.SurroundingBlocks.Select(b => b.Text).ToArray());
        });
    }

    [Fact]
    public void FontSizeWeightColourAlignmentSpacingAndOpacity_AreApplied()
    {
        DynamicFixtures.Sta(() =>
        {
            var style = new LyricsStyle
            {
                Font = "Georgia", Size = 24, Weight = "bold", Italic = true, Align = "left", LineSpacing = 1.8,
                Color = "#FFD166", OtherColor = "#336699", OtherOpacity = 0.5,
            };
            LyricsPanel p = Panel(style, 200);
            TextBlock cur = p.CurrentBlock;
            Assert.Equal("Georgia", cur.FontFamily.Source);
            Assert.Equal(24, cur.FontSize);
            Assert.Equal(FontWeights.Bold, cur.FontWeight);
            Assert.Equal(FontStyles.Italic, cur.FontStyle);
            Assert.Equal(TextAlignment.Left, cur.TextAlignment);
            Assert.Equal(24 * 1.8, cur.LineHeight, 3);
            Assert.Equal(Color.FromRgb(0xFF, 0xD1, 0x66), ((SolidColorBrush)cur.Foreground).Color);
            TextBlock other = p.SurroundingBlocks[0];
            Assert.Equal(24 * 0.8, other.FontSize, 3);
            Assert.Equal(Color.FromRgb(0x33, 0x66, 0x99), ((SolidColorBrush)other.Foreground).Color);
            Assert.Equal(0.5, other.Opacity);
            Assert.Equal(FontWeights.Normal, other.FontWeight);
        });
    }

    [Fact]
    public void ChangingTheStyleLive_RedrawsTheSameLyrics_WithoutAskingAgain()
    {
        DynamicFixtures.Sta(() =>
        {
            LyricsPanel p = Panel();
            Assert.Equal(15, p.CurrentBlock.FontSize);
            p.TextStyle = new LyricsStyle { Size = 30, ContextLines = 0, Shadow = true };
            Assert.Equal(30, p.CurrentBlock.FontSize);
            Assert.Equal(1, p.SyncedLineCount);
            Assert.Equal("line 10", p.CurrentLine);
            p.SetBodyHeight(300);
            Assert.Equal(LyricsPanel.HeaderHeight + 300 + 4, p.Height);
        });
    }

    [Fact]
    public void Plain_AndUrdu_LyricsFollowTheStyleToo()
    {
        DynamicFixtures.Sta(() =>
        {
            var p = new LyricsPanel(Brushes.White, Brushes.Gray, new LyricsStyle { Font = "Georgia", Size = 20, Color = "#00FF00" }, 150);
            p.Show(new LyricsState(LyricsStatus.Found, "k", Array.Empty<LyricLine>(), "first\nsecond", "", "LRCLIB"), "k", TimeSpan.Zero);
            Assert.Equal("plain", p.Mode);
            Assert.Equal("first\nsecond", p.PlainText);

            var u = new LyricsPanel(Brushes.White, Brushes.Gray, new LyricsStyle { UrduFont = "Tahoma", Size = 16 }, 150);
            var lines = new List<LyricLine> { new(TimeSpan.Zero, "میں ہوں"), new(TimeSpan.FromSeconds(10), "تم ہو") };
            u.Show(new LyricsState(LyricsStatus.Found, "k", lines, "", "", "LRCLIB"), "k", TimeSpan.FromSeconds(1));
            Assert.True(u.IsRightToLeft);
            Assert.Equal("Tahoma", u.CurrentBlock.FontFamily.Source);
            Assert.Equal(16 * 1.3, u.CurrentBlock.FontSize, 3);
        });
    }

    [Fact]
    public void BadValues_FallBackToTheAutomaticLook()
    {
        var s = new LyricsStyle { Size = double.NaN, Weight = "heavy", Align = "diagonal", LineSpacing = 99, Color = "not a colour", OtherColor = "#12", OtherOpacity = -1, ContextLines = 99, PanelOpacity = 7 };
        s.Normalize();
        Assert.Equal(15, s.Size);
        Assert.Equal("semibold", s.Weight);
        Assert.Equal("center", s.Align);
        Assert.Equal(LyricsStyle.MaxSpacing, s.LineSpacing);
        Assert.Equal("", s.Color);
        Assert.Equal("", s.OtherColor);
        Assert.Equal(0.2, s.OtherOpacity);
        Assert.Equal(LyricsStyle.MaxContext, s.ContextLines);
        Assert.Equal(LyricsStyle.MaxPanelOpacity, s.PanelOpacity);
        Assert.Same(Brushes.Red, LyricsStyle.Pick("", Brushes.Red));
        Assert.Same(Brushes.Red, LyricsStyle.Pick("zzz", Brushes.Red));
    }

    [Fact]
    public void TheIslandPassesItsSettings_ToTheLyricsPanel()
    {
        DynamicFixtures.Sta(() =>
        {
            var s = new IslandSettings { ShowLyrics = true, LyricsHeight = 240 };
            s.LyricsText.ContextLines = 2;
            s.LyricsText.Size = 18;
            var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = true };
            MediaSessionInfo t = DynamicFixtures.Session("Spotify.exe", "Midnight Drive");
            string key = LyricsService.KeyFor(t);
            v.LyricsSource = _ => new LyricsState(LyricsStatus.Found, key, Enumerable.Range(0, 20).Select(i => new LyricLine(TimeSpan.FromSeconds(i), "line " + i)).ToList(), "", "", "LRCLIB");
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal(5, v.Lyrics!.SyncedLineCount);
            Assert.Equal(18, v.Lyrics.CurrentBlock.FontSize);
            Assert.Equal(LyricsPanel.HeaderHeight + 240 + 4, v.Lyrics.Height);
        });
    }
}
