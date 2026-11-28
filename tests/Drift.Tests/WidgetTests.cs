using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

public sealed class ClockFormatterTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [Fact]
    public void TwentyFourHour_PadsAndOmitsSuffix()
    {
        TimeParts t = ClockFormatter.Time(new DateTime(2026, 11, 7, 7, 5, 9), true, true, Inv);
        Assert.Equal("07:05:09", t.Text);
        Assert.Equal("", t.Suffix);
    }

    [Theory]
    [InlineData(0, "12", "AM")]
    [InlineData(9, "9", "AM")]
    [InlineData(12, "12", "PM")]
    [InlineData(15, "3", "PM")]
    [InlineData(23, "11", "PM")]
    public void TwelveHour_UsesTwelveAndSuffix(int hour, string expectedHour, string suffix)
    {
        TimeParts t = ClockFormatter.Time(new DateTime(2026, 11, 7, hour, 30, 0), false, false, Inv);
        Assert.Equal(expectedHour, t.Hours);
        Assert.Equal(suffix, t.Suffix);
        Assert.Equal("", t.Seconds);
        Assert.Equal($"{expectedHour}:30 {suffix}", t.Text);
    }

    [Fact]
    public void Date_FormatsAndWeekday()
    {
        var d = new DateTime(2026, 11, 7);
        Assert.Equal("7 November 2026", ClockFormatter.Date(d, "Long", false, Inv));
        Assert.Equal("Saturday, 7 November 2026", ClockFormatter.Date(d, "Long", true, Inv));
        Assert.Equal("2026-11-07", ClockFormatter.Date(d, "ISO", false, Inv));
        Assert.Equal("11/07/2026", ClockFormatter.Date(d, "US short", false, Inv));
        Assert.Equal("7 November", ClockFormatter.Date(d, "Day and month", false, Inv));
        Assert.Equal("7 November 2026", ClockFormatter.Date(d, "no such format", false, Inv)); // falls back to Long
    }

    [Fact]
    public void AnalogAngles_AreCorrect()
    {
        (double h, double m, double s) = ClockFormatter.AnalogAngles(new DateTime(2026, 1, 1, 3, 0, 0));
        Assert.Equal(90, h, 3);
        Assert.Equal(0, m, 3);
        Assert.Equal(0, s, 3);
        (h, m, s) = ClockFormatter.AnalogAngles(new DateTime(2026, 1, 1, 12, 30, 30));
        Assert.Equal(15.25, h, 3);
        Assert.Equal(183, m, 3);
        Assert.Equal(180, s, 3);
    }
}

public sealed class LayoutMathTests
{
    [Fact]
    public void PlaceAt_UsesMarginsAndStaysOnScreen()
    {
        RectF tl = LayoutMath.PlaceAt(WidgetAnchor.TopLeft, 0.2, 0.1);
        Assert.Equal(LayoutMath.EdgeMargin, tl.X, 6);
        Assert.Equal(LayoutMath.EdgeMargin, tl.Y, 6);
        RectF br = LayoutMath.PlaceAt(WidgetAnchor.BottomRight, 0.2, 0.1);
        Assert.Equal(1 - LayoutMath.EdgeMargin, br.Right, 6);
        Assert.Equal(1 - LayoutMath.EdgeMargin, br.Bottom, 6);
        RectF c = LayoutMath.PlaceAt(WidgetAnchor.Center, 0.2, 0.1);
        Assert.Equal(0.5, c.CenterX, 6);
        Assert.Equal(0.5, c.CenterY, 6);
        RectF huge = LayoutMath.PlaceAt(WidgetAnchor.TopLeft, 5, 5);
        Assert.Equal(1.0, huge.W);
        Assert.Equal(0.0, huge.X);
    }

    [Fact]
    public void Clamp_KeepsRectangleOnScreenAndAboveMinimum()
    {
        RectF r = LayoutMath.Clamp(new RectF(0.95, -0.2, 0.2, 0.001));
        Assert.True(r.X >= 0 && r.Right <= 1.0000001);
        Assert.True(r.Y >= 0 && r.Bottom <= 1.0000001);
        Assert.True(r.H >= LayoutMath.MinH);
    }

    [Fact]
    public void SnapMove_SnapsCentreToScreenCentreWithinThreshold()
    {
        var moving = new RectF(0.395, 0.2, 0.2, 0.1); // centre x = 0.495
        SnapResult s = LayoutMath.SnapMove(moving, Array.Empty<RectF>(), 0.01);
        Assert.Equal(0.5, s.Rect.CenterX, 6);
        Assert.Contains(0.5, s.VerticalGuides);
    }

    [Fact]
    public void SnapMove_SnapsToOtherWidgetEdge()
    {
        var other = new RectF(0.6, 0.6, 0.2, 0.1);
        var moving = new RectF(0.2, 0.597, 0.2, 0.06); // top is 0.003 away from the other widget's top
        SnapResult s = LayoutMath.SnapMove(moving, new[] { other }, 0.01);
        Assert.Equal(0.6, s.Rect.Y, 6);
        Assert.Contains(0.6, s.HorizontalGuides);
    }

    [Fact]
    public void SnapMove_DoesNothingOutsideThreshold()
    {
        var moving = new RectF(0.23, 0.31, 0.2, 0.1);
        SnapResult s = LayoutMath.SnapMove(moving, Array.Empty<RectF>(), 0.005);
        Assert.Equal(moving, s.Rect);
        Assert.Empty(s.VerticalGuides);
        Assert.Empty(s.HorizontalGuides);
    }

    [Fact]
    public void Resize_BottomRight_KeepsTopLeftFixed()
    {
        var start = new RectF(0.2, 0.2, 0.2, 0.1);
        RectF r = LayoutMath.Resize(start, ResizeHandle.BottomRight, 0.1, 0.05);
        Assert.Equal(0.2, r.X, 6);
        Assert.Equal(0.2, r.Y, 6);
        Assert.Equal(0.3, r.W, 6);
        Assert.Equal(0.15, r.H, 6);
    }

    [Fact]
    public void Resize_TopLeft_KeepsBottomRightFixed_AndHasMinimumSize()
    {
        var start = new RectF(0.2, 0.2, 0.2, 0.1);
        RectF r = LayoutMath.Resize(start, ResizeHandle.TopLeft, 0.5, 0.5); // dragged past the opposite corner
        Assert.Equal(start.Right, r.Right, 6);
        Assert.Equal(start.Bottom, r.Bottom, 6);
        Assert.True(r.W >= LayoutMath.MinW - 1e-9);
        Assert.True(r.H >= LayoutMath.MinH - 1e-9);
    }

    [Fact]
    public void Resize_CannotLeaveTheScreen()
    {
        RectF r = LayoutMath.Resize(new RectF(0.8, 0.8, 0.1, 0.1), ResizeHandle.BottomRight, 0.5, 0.5);
        Assert.True(r.Right <= 1.0000001 && r.Bottom <= 1.0000001);
    }

    [Fact]
    public void HitTest_PicksTheTopmostWidget()
    {
        var back = new WidgetConfig { Id = "a", ZIndex = 1 };
        back.SetRect(new RectF(0.1, 0.1, 0.3, 0.3));
        var front = new WidgetConfig { Id = "b", ZIndex = 2 };
        front.SetRect(new RectF(0.2, 0.2, 0.3, 0.3));
        Assert.Equal("b", LayoutMath.HitTest(new[] { back, front }, 0.3, 0.3)?.Id);
        Assert.Equal("a", LayoutMath.HitTest(new[] { back, front }, 0.12, 0.12)?.Id);
        Assert.Null(LayoutMath.HitTest(new[] { back, front }, 0.9, 0.9));
    }

    [Fact]
    public void HandleAt_FindsCorners()
    {
        var r = new RectF(0.2, 0.2, 0.2, 0.1);
        Assert.Equal(ResizeHandle.BottomRight, LayoutMath.HandleAt(r, 0.4, 0.3, 0.01, 0.01));
        Assert.Equal(ResizeHandle.TopLeft, LayoutMath.HandleAt(r, 0.205, 0.195, 0.01, 0.01));
        Assert.Null(LayoutMath.HandleAt(r, 0.3, 0.25, 0.01, 0.01));
    }
}

public sealed class WidgetSettingsTests
{
    [Fact]
    public void NewInstall_StartsInCleanModeWithADefaultLayout()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        Assert.True(s.CleanMode);
        Assert.Single(s.Layouts);
        Assert.Equal(2, s.ActiveLayout.Widgets.Count);
        Assert.Empty(s.EffectiveWidgets(null));
    }

    [Fact]
    public void CleanMode_HidesEverything_AndTurningItOffRestoresTheSavedLayout()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        s.CleanMode = false;
        List<(string, RectF)> before = s.EffectiveWidgets(null).Select(w => (w.Id, w.Rect)).ToList();
        Assert.Equal(2, before.Count);

        s.CleanMode = true;
        Assert.Empty(s.EffectiveWidgets("DISPLAY1"));

        s.CleanMode = false;
        List<(string, RectF)> after = s.EffectiveWidgets(null).Select(w => (w.Id, w.Rect)).ToList();
        Assert.Equal(before, after);
    }

    [Fact]
    public void EffectiveWidgets_SkipsHiddenAndOrdersByLayer()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        s.CleanMode = false;
        WidgetLayout layout = s.ActiveLayout;
        layout.Widgets[0].ZIndex = 5;
        layout.Widgets[1].ZIndex = 2;
        string backId = layout.Widgets[1].Id;
        Assert.Equal(backId, s.EffectiveWidgets(null)[0].Id);
        layout.Widgets[0].Visible = false;
        Assert.Single(s.EffectiveWidgets(null));
    }

    [Fact]
    public void LayoutFor_UsesTheMonitorsOwnLayoutOtherwiseTheDefault()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        WidgetLayout second = LayoutOps.NewLayout(s, "Second");
        LayoutOps.AssignMonitor(s, "DISPLAY2", second.Id);
        Assert.Equal(second.Id, s.LayoutFor("DISPLAY2").Id);
        Assert.Equal(s.ActiveLayout.Id, s.LayoutFor("DISPLAY1").Id);
        Assert.Equal(s.ActiveLayout.Id, s.LayoutFor(null).Id);

        s.CleanMode = false;
        second.Widgets.Clear();
        Assert.Empty(s.EffectiveWidgets("DISPLAY2"));
        Assert.Equal(2, s.EffectiveWidgets("DISPLAY1").Count);
    }

    [Fact]
    public void Normalize_RepairsBrokenValuesWithoutDroppingLayouts()
    {
        var s = new WidgetSettings { Version = 0, ActiveLayoutId = "missing" };
        s.Layouts.Add(new WidgetLayout { Id = "x", Name = "" });
        s.Layouts.Add(new WidgetLayout { Id = "x", Name = "Dup" });
        s.Layouts[0].Widgets.Add(new WidgetConfig { Id = "w", W = double.NaN, H = 9, X = 5, FontSize = -4, Opacity = 0, TextColor = "nonsense", DateFormat = "zzz", FontWeight = "Heavy" });
        s.Layouts[0].Widgets.Add(new WidgetConfig { Id = "w" });
        s.MonitorLayouts["DISPLAY9"] = "gone";

        s.Normalize();

        Assert.Equal(WidgetSettings.CurrentVersion, s.Version);
        Assert.Equal(2, s.Layouts.Count);
        Assert.NotEqual(s.Layouts[0].Id, s.Layouts[1].Id);
        Assert.Equal("Layout", s.Layouts[0].Name);
        Assert.Equal(s.Layouts[0].Id, s.ActiveLayoutId);
        Assert.Empty(s.MonitorLayouts);
        WidgetConfig w = s.Layouts[0].Widgets[0];
        Assert.InRange(w.W, 0.04, 1.0);
        Assert.InRange(w.H, 0.03, 1.0);
        Assert.InRange(w.X, 0.0, 1.0 - w.W + 1e-9);
        Assert.InRange(w.FontSize, 8, 400);
        Assert.True(w.Opacity >= 0.05);
        Assert.Equal("#FFFFFF", w.TextColor);
        Assert.Equal("Long", w.DateFormat);
        Assert.Equal("Normal", w.FontWeight);
        Assert.NotEqual(s.Layouts[0].Widgets[0].Id, s.Layouts[0].Widgets[1].Id);
    }
}

public sealed class LayoutOpsTests
{
    [Fact]
    public void AddRemoveDuplicate_Work()
    {
        WidgetLayout l = WidgetSettings.DefaultLayout("t");
        WidgetConfig added = LayoutOps.AddWidget(l, WidgetKind.Clock, ClockStyle.Analog);
        Assert.Equal(3, l.Widgets.Count);
        Assert.Equal(l.Widgets.Max(w => w.ZIndex), added.ZIndex);

        WidgetConfig? copy = LayoutOps.Duplicate(l, added.Id);
        Assert.NotNull(copy);
        Assert.NotEqual(added.Id, copy!.Id);
        Assert.Equal(added.Style, copy.Style);
        Assert.Equal(4, l.Widgets.Count);

        Assert.True(LayoutOps.RemoveWidget(l, added.Id));
        Assert.False(LayoutOps.RemoveWidget(l, "nope"));
        Assert.Equal(3, l.Widgets.Count);
    }

    [Fact]
    public void MoveZ_ReordersLayers()
    {
        WidgetLayout l = WidgetSettings.DefaultLayout("t");
        string front = l.Widgets.OrderBy(w => w.ZIndex).Last().Id;
        string back = l.Widgets.OrderBy(w => w.ZIndex).First().Id;
        Assert.False(LayoutOps.MoveZ(l, front, true));
        Assert.True(LayoutOps.MoveZ(l, back, true));
        Assert.Equal(back, l.Widgets.OrderBy(w => w.ZIndex).Last().Id);
    }

    [Fact]
    public void SetAnchor_MovesToPreset_AndCustomKeepsPosition()
    {
        WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
        LayoutOps.SetAnchor(w, WidgetAnchor.TopRight);
        Assert.Equal(WidgetAnchor.TopRight, w.Anchor);
        Assert.Equal(1 - LayoutMath.EdgeMargin, w.Rect.Right, 6);
        RectF before = w.Rect;
        LayoutOps.SetAnchor(w, WidgetAnchor.Custom);
        Assert.Equal(before, w.Rect);
    }

    [Fact]
    public void ChangeStyle_KeepsPositionAndVisibility_ChangesLook()
    {
        WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
        w.Visible = false;
        w.SetRect(new RectF(0.5, 0.5, 0.2, 0.1));
        w.Use24Hour = false;
        string id = w.Id;
        ClockStyles.ChangeStyle(w, ClockStyle.Luxury);
        Assert.Equal(ClockStyle.Luxury, w.Style);
        Assert.Equal("Georgia", w.FontFamily);
        Assert.Equal(id, w.Id);
        Assert.False(w.Visible);
        Assert.False(w.Use24Hour);
        Assert.Equal(new RectF(0.5, 0.5, 0.2, 0.1), w.Rect);
    }

    [Fact]
    public void ResetWidget_RestoresThePresetLook()
    {
        WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Minimal);
        w.FontSize = 200;
        w.TextColor = "#FF0000";
        w.Shadow = false;
        LayoutOps.ResetWidget(w);
        Assert.Equal(60, w.FontSize);
        Assert.Equal("#FFFFFF", w.TextColor);
        Assert.True(w.Shadow);
    }

    [Fact]
    public void Layouts_NewDuplicateDelete_AndMonitorFallback()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        string first = s.ActiveLayoutId;
        Assert.False(LayoutOps.DeleteLayout(s, first)); // the last layout stays

        WidgetLayout second = LayoutOps.DuplicateLayout(s, first);
        Assert.NotEqual(first, second.Id);
        Assert.Equal(s.Layouts[0].Widgets.Count, second.Widgets.Count);
        Assert.All(second.Widgets, w => Assert.DoesNotContain(s.Layouts[0].Widgets, o => o.Id == w.Id));

        LayoutOps.AssignMonitor(s, "DISPLAY2", second.Id);
        Assert.True(LayoutOps.DeleteLayout(s, second.Id));
        Assert.False(s.MonitorLayouts.ContainsKey("DISPLAY2"));
        Assert.Equal(first, s.LayoutFor("DISPLAY2").Id);

        s.ActiveLayoutId = LayoutOps.NewLayout(s, "Third").Id;
        string third = s.ActiveLayoutId;
        Assert.True(LayoutOps.DeleteLayout(s, third));
        Assert.Equal(first, s.ActiveLayoutId);
    }

    [Fact]
    public void UniqueName_AvoidsClashes()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        Assert.Equal("default 2", LayoutOps.UniqueName(s, "default"));
        Assert.Equal("Layout", LayoutOps.UniqueName(s, "  "));
    }

    [Fact]
    public void Bounds_CoversAllWidgetsPlusMargin()
    {
        WidgetLayout l = WidgetSettings.DefaultLayout("t");
        RectF b = LayoutOps.Bounds(l.Widgets, 0.01)!.Value;
        foreach (WidgetConfig w in l.Widgets)
        {
            Assert.True(b.X <= w.X && b.Y <= w.Y && b.Right >= w.Rect.Right && b.Bottom >= w.Rect.Bottom);
        }

        Assert.Null(LayoutOps.Bounds(Array.Empty<WidgetConfig>(), 0.01));
    }

    [Fact]
    public void MonitorKeys_AreStableAndHaveFallbacks()
    {
        Assert.Equal("DISPLAY2", MonitorKeys.Make(@"\\.\DISPLAY2", 1));
        Assert.Equal("MONITOR-3", MonitorKeys.Make("", 3));
        Assert.Equal("MONITOR-0", MonitorKeys.Make(null, 0));
    }
}

public sealed class SettingsHistoryTests
{
    [Fact]
    public void UndoRedo_RestoreEarlierStates()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        var h = new SettingsHistory();
        string originalName = s.Layouts[0].Name;

        h.Checkpoint(s);
        s.Layouts[0].Name = "Changed";
        Assert.True(h.CanUndo);

        WidgetSettings? back = h.Undo(s);
        Assert.NotNull(back);
        Assert.Equal(originalName, back!.Layouts[0].Name);
        Assert.True(h.CanRedo);

        WidgetSettings? forward = h.Redo(back);
        Assert.Equal("Changed", forward!.Layouts[0].Name);
        Assert.Null(h.Redo(forward));
    }

    [Fact]
    public void SameGroup_CountsAsOneStep_AndNewChangeClearsRedo()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        var h = new SettingsHistory();
        double original = s.Layouts[0].Widgets[0].FontSize;
        for (int i = 0; i < 5; i++)
        {
            h.Checkpoint(s, "slider");
            s.Layouts[0].Widgets[0].FontSize = 50 + i;
        }

        WidgetSettings? undone = h.Undo(s);
        Assert.Equal(original, undone!.Layouts[0].Widgets[0].FontSize); // back to before the whole drag
        Assert.False(h.CanUndo);

        h.Checkpoint(undone);
        Assert.False(h.CanRedo);
    }
}

public sealed class WidgetStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mas-widgets-" + Guid.NewGuid().ToString("N"));

    public WidgetStoreTests()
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

    [Fact]
    public void Load_WithNoFile_GivesTheDefaultLayout()
    {
        WidgetSettings s = WidgetStore.Load();
        Assert.True(s.CleanMode);
        Assert.Equal(2, s.ActiveLayout.Widgets.Count);
    }

    [Fact]
    public void SaveThenLoad_KeepsEverything()
    {
        WidgetSettings s = WidgetSettings.CreateDefault();
        s.CleanMode = false;
        WidgetConfig clock = s.ActiveLayout.Widgets[0];
        clock.Style = ClockStyle.Luxury;
        clock.FontFamily = "Georgia";
        clock.TextColor = "#E8D5A3";
        clock.SetRect(new RectF(0.5, 0.25, 0.3, 0.2));
        clock.Background = WidgetBackground.Glass;
        clock.Use24Hour = false;
        WidgetLayout second = LayoutOps.NewLayout(s, "Cinema");
        LayoutOps.AssignMonitor(s, "DISPLAY2", second.Id);

        Assert.True(WidgetStore.Save(s));
        WidgetSettings back = WidgetStore.Load();

        Assert.False(back.CleanMode);
        Assert.Equal(2, back.Layouts.Count);
        WidgetConfig c = back.ActiveLayout.Widgets.First(w => w.Id == clock.Id);
        Assert.Equal(ClockStyle.Luxury, c.Style);
        Assert.Equal("Georgia", c.FontFamily);
        Assert.Equal("#E8D5A3", c.TextColor);
        Assert.Equal(new RectF(0.5, 0.25, 0.3, 0.2), c.Rect);
        Assert.Equal(WidgetBackground.Glass, c.Background);
        Assert.False(c.Use24Hour);
        Assert.Equal(second.Id, back.MonitorLayouts["DISPLAY2"]);
        Assert.Contains("\"Luxury\"", File.ReadAllText(WidgetStore.FilePath)); // enums are stored as readable text
    }

    [Fact]
    public void DamagedFile_GivesDefaults_AndIsKeptAsBadCopy()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(WidgetStore.FilePath, "{ this is not json");
        WidgetSettings s = WidgetStore.Load();
        Assert.True(s.CleanMode);
        Assert.True(File.Exists(WidgetStore.FilePath + ".bad"));
        Assert.Equal("{ this is not json", File.ReadAllText(WidgetStore.FilePath + ".bad"));
    }

    [Fact]
    public void OlderFileWithoutVersion_IsMigrated_AndSaveKeepsABackup()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(WidgetStore.FilePath, "{\"CleanMode\":false,\"Layouts\":[{\"Id\":\"a\",\"Name\":\"Old\",\"Widgets\":[{\"Id\":\"w1\",\"Kind\":\"Clock\",\"FontSize\":77}]}],\"ActiveLayoutId\":\"a\"}");
        WidgetSettings s = WidgetStore.Load();
        Assert.Equal(WidgetSettings.CurrentVersion, s.Version);
        Assert.Equal("Old", s.ActiveLayout.Name);
        Assert.Equal(77, s.ActiveLayout.Widgets[0].FontSize);
        Assert.False(s.CleanMode);

        Assert.True(WidgetStore.Save(s));
        Assert.True(File.Exists(WidgetStore.FilePath + ".bak"));
        Assert.Contains("Old", File.ReadAllText(WidgetStore.FilePath + ".bak"));
    }

    [Fact]
    public void ALockedFile_GivesTheDefaultLayoutForNow_ButNeverOverwritesTheUsersLayout()
    {
        WidgetSettings mine = WidgetSettings.CreateDefault();
        mine.CleanMode = false;
        LayoutOps.NewLayout(mine, "Cinema");
        Assert.True(WidgetStore.Save(mine));
        string before = File.ReadAllText(WidgetStore.FilePath);
        using var pauses = new RetryPauses();
        WidgetSettings standIn;
        using (new HeldFile(WidgetStore.FilePath))
        {
            standIn = WidgetStore.Load();
            Assert.True(standIn.CleanMode); // the default layout while the file is busy
        }

        standIn.CleanMode = true;
        Assert.False(WidgetStore.Save(standIn));
        Assert.Equal(before, File.ReadAllText(WidgetStore.FilePath));
        Assert.False(File.Exists(WidgetStore.FilePath + ".bad"));
        WidgetSettings back = WidgetStore.Load();
        Assert.False(back.CleanMode);
        Assert.Contains(back.Layouts, l => l.Name == "Cinema");
    }
}

/// <summary>Rendering checks that need WPF, run on a single-threaded-apartment thread.</summary>
public sealed class WidgetRenderingTests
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
            if (node is TextBlock tb) sb.Append(tb.Text);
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
    public void EveryClockStyle_RendersTheRightTime()
    {
        RunSta(() =>
        {
            foreach (ClockStyle style in ClockStyles.All)
            {
                WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, style);
                w.ShowSeconds = true;
                w.Use24Hour = true;
                var v = new WidgetVisual(w, 1.0);
                v.Update(Moment);
                v.Element.Measure(new Size(800, 400));
                Assert.True(v.Element.DesiredSize.Width > 0 && v.Element.DesiredSize.Height > 0, style + " has no size");
                if (!ClockStyles.IsAnalog(style) && style != ClockStyle.Words && style != ClockStyle.Binary)
                {
                    string text = AllText(v.Element);
                    Assert.Contains("14", text);
                    Assert.Contains("05", text);
                    Assert.Contains("09", text);
                }
            }
        });
    }

    [Fact]
    public void Digital_ShowsSecondsOnlyWhenAsked_AndTwelveHourSuffix()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Digital);
            w.ShowSeconds = false;
            w.Use24Hour = false;
            var v = new WidgetVisual(w, 1.0);
            v.Update(Moment);
            string text = AllText(v.Element);
            Assert.Equal("2:05PM", text);
        });
    }

    [Fact]
    public void LetterSpacing_StillShowsTheSameText()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.LargeTypography);
            w.LetterSpacing = 8;
            w.ShowSeconds = false;
            var v = new WidgetVisual(w, 1.0);
            v.Update(Moment);
            Assert.Equal("14:05", AllText(v.Element));
        });
    }

    [Fact]
    public void DateWidget_ShowsWeekdayAndFormat()
    {
        RunSta(() =>
        {
            WidgetConfig w = ClockStyles.Create(WidgetKind.Date, ClockStyle.Minimal);
            w.DateFormat = "ISO";
            w.ShowWeekday = true;
            var v = new WidgetVisual(w, 1.0);
            v.Update(Moment);
            Assert.Equal("Saturday, 2026-11-07", AllText(v.Element));
            w.ShowWeekday = false;
            var v2 = new WidgetVisual(w, 1.0);
            v2.Update(Moment);
            Assert.Equal("2026-11-07", AllText(v2.Element));
        });
    }

    [Fact]
    public void BackgroundsAndBorders_Render()
    {
        RunSta(() =>
        {
            foreach (WidgetBackground bg in Enum.GetValues<WidgetBackground>())
            {
                WidgetConfig w = ClockStyles.Create(WidgetKind.Clock, ClockStyle.Flip);
                w.Background = bg;
                w.BorderThickness = 3;
                w.CornerRadius = 20;
                w.Opacity = 0.7;
                w.ShowDate = true;
                var v = new WidgetVisual(w, 0.5);
                v.Update(Moment);
                v.Element.Measure(new Size(600, 300));
                Assert.True(v.Element.DesiredSize.Width > 0);
                Assert.Equal(0.7, v.Element.Opacity, 3);
            }
        });
    }

    [Fact]
    public void Host_PlacesWidgetsFromScreenFractions_AndRepositionMovesOne()
    {
        RunSta(() =>
        {
            var host = new WidgetHost();
            WidgetLayout layout = WidgetSettings.DefaultLayout("t");
            WidgetConfig w = layout.Widgets[0];
            w.SetRect(new RectF(0.25, 0.5, 0.2, 0.1));
            host.Show(layout.Widgets, 1000, 800, offsetX: 100, offsetY: 0);
            FrameworkElement el = host.ElementOf(w.Id)!;
            Assert.Equal(150, Canvas.GetLeft(el), 3);
            Assert.Equal(400, Canvas.GetTop(el), 3);
            Assert.Equal(200, el.Width, 3);
            Assert.Equal(80, el.Height, 3);

            w.SetRect(new RectF(0.5, 0.5, 0.2, 0.1));
            host.Reposition(w);
            Assert.Equal(400, Canvas.GetLeft(el), 3);
            Assert.Same(el, host.ElementOf(w.Id)); // moved, not rebuilt
        });
    }
}

/// <summary>Creates a real overlay window on the CI machine's desktop and checks its Windows properties. It does not check how it looks.</summary>
public sealed class WidgetOverlayWindowTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RawRect rect);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    private struct RawRect
    {
        public int Left, Top, Right, Bottom;
    }

    [Fact]
    public void Overlay_IsTopmostClickThroughAndCoversOnlyTheWidgets()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                WidgetLayout layout = WidgetSettings.DefaultLayout("t");
                var monitor = new Rect(0, 0, 1920, 1080);
                RectF area = LayoutOps.Bounds(layout.Widgets, 0.01)!.Value;
                var window = new WidgetOverlayWindow(monitor, layout.Widgets);
                window.Show();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                Assert.NotEqual(IntPtr.Zero, hwnd);
                Assert.True(GetWindowRect(hwnd, out RawRect r));
                Assert.InRange(r.Right - r.Left, area.W * 1920 - 2, area.W * 1920 + 2);
                Assert.InRange(r.Bottom - r.Top, area.H * 1080 - 2, area.H * 1080 + 2);
                Assert.True(r.Right - r.Left < 1920 / 2, "the overlay must not cover the whole monitor");

                int ex = GetWindowLong(hwnd, -20);
                Assert.NotEqual(0, ex & 0x20);       // WS_EX_TRANSPARENT: mouse clicks go through to the screen saver window
                Assert.NotEqual(0, ex & 0x08000000); // WS_EX_NOACTIVATE: never takes the keyboard focus
                Assert.NotEqual(0, ex & 0x8);        // WS_EX_TOPMOST
                Assert.False(window.IsActive);
                window.Close();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException("Overlay window check failed: " + error);
    }
}

/// <summary>The widget code must stay separate from video playback: it may not reference the player, the playlist or the saver window.</summary>
public sealed class WidgetArchitectureTests
{
    private static readonly string[] Forbidden = { "WebView2", "PlaylistController", "ScreenSaverWindow", "MediaElement", "Drift.Playback", "PlayerHtml" };

    [Fact]
    public void WidgetTypes_DoNotUseVideoTypes()
    {
        Assembly asm = typeof(WidgetHost).Assembly;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (Type type in asm.GetTypes().Where(t => t.Namespace == "Drift.Widgets"))
        {
            var used = new List<Type>();
            used.AddRange(type.GetFields(all).Select(f => f.FieldType));
            used.AddRange(type.GetProperties(all).Select(p => p.PropertyType));
            foreach (MethodBase m in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                used.AddRange(m.GetParameters().Select(p => p.ParameterType));
                if (m is MethodInfo mi) used.Add(mi.ReturnType);
            }

            foreach (Type u in used)
            {
                string name = u.FullName ?? u.Name;
                Assert.DoesNotContain(Forbidden, f => name.Contains(f, StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void WidgetSourceFiles_DoNotMentionVideoPlayback()
    {
        string? dir = AppContext.BaseDirectory;
        string? widgets = null;
        while (dir is not null)
        {
            string candidate = Path.Combine(dir, "src", "Drift", "Widgets");
            if (Directory.Exists(candidate))
            {
                widgets = candidate;
                break;
            }

            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(widgets);
        foreach (string file in Directory.GetFiles(widgets!, "*.cs"))
        {
            string text = File.ReadAllText(file);
            foreach (string word in Forbidden)
            {
                Assert.False(text.Contains(word, StringComparison.Ordinal), $"{Path.GetFileName(file)} mentions {word}");
            }
        }
    }

    [Fact]
    public void ChangingWidgets_DoesNotTouchSettingsThatDriveVideo()
    {
        // Widgets are stored in their own file and type; editing them cannot change the playlist, fade, fit or mute settings.
        Assert.NotEqual(SettingsStore.FilePath, WidgetStore.FilePath);
        Assert.Empty(typeof(WidgetSettings).GetProperties().Where(p => p.PropertyType == typeof(SaverSettings)));
    }
}

public sealed class WidgetTrayAndStageTests
{
    [Fact]
    public void StageFit_ComputesLargestScreenShapeThatFits()
    {
        (double W, double H)? fit = StageFit.Compute(1480, 400, 16.0 / 9.0);
        Assert.NotNull(fit);
        Assert.Equal(396 * 16.0 / 9.0, fit!.Value.W, 3);
        Assert.Equal(fit.Value.W / (16.0 / 9.0), fit.Value.H, 3);
        (double W, double H)? wide = StageFit.Compute(500, 900, 16.0 / 9.0);
        Assert.Equal(496, wide!.Value.W, 3);
    }

    [Fact]
    public void StageFit_RefusesTinyOrBrokenAreas()
    {
        Assert.Null(StageFit.Compute(0, 500, 1.7));
        Assert.Null(StageFit.Compute(500, 20, 1.7));
        Assert.Null(StageFit.Compute(double.NaN, 500, 1.7));
        Assert.Null(StageFit.Compute(500, 500, 0));
    }

    [Fact]
    public void StageFit_ANeverSetSizeAlwaysNeedsResize()
    {
        // The real-PC bug: a Canvas starts with Width = NaN, and NaN compared with ">" is always false, so the preview was never sized.
        Assert.True(StageFit.NeedsResize(double.NaN, double.NaN, 800, 450));
        Assert.True(StageFit.NeedsResize(100, 56, 800, 450));
        Assert.False(StageFit.NeedsResize(800, 450, 800.2, 450.3));
    }

    [Fact]
    public void Presets_CoverEveryClockStyleAndEveryWidgetKind_WithTheDefaultShapeFromTheRealPreset()
    {
        foreach (ClockStyle s in ClockStyles.All) Assert.Contains(WidgetPreset.All, p => p.Kind == WidgetKind.Clock && p.Style == s);
        foreach (WidgetKind k in Enum.GetValues<WidgetKind>().Where(k => k != WidgetKind.Clock)) Assert.Contains(WidgetPreset.All, p => p.Kind == k);
        Assert.True(WidgetPreset.All.Count >= 28);
        Assert.Equal(WidgetPreset.All.Count, WidgetPreset.All.Select(p => p.Name).Distinct().Count());
        foreach (WidgetPreset p in WidgetPreset.All)
        {
            WidgetConfig made = p.Create();
            Assert.Equal(made.Rect, p.DefaultRect);
            Assert.Equal(p.Kind, made.Kind);
            Assert.Contains("%", p.Shape);
            Assert.True(p.DefaultRect.W > 0 && p.DefaultRect.H > 0);
        }
    }

    [Fact]
    public void AddingAPreset_GivesTheDefaultLookAndShape()
    {
        WidgetLayout layout = WidgetSettings.DefaultLayout("t");
        int before = layout.Widgets.Count;
        WidgetPreset flip = WidgetPreset.All.First(p => p.Style == ClockStyle.Flip && p.Kind == WidgetKind.Clock);
        WidgetConfig added = LayoutOps.AddWidget(layout, flip.Kind, flip.Style);
        Assert.Equal(before + 1, layout.Widgets.Count);
        Assert.Equal(flip.DefaultRect, added.Rect);
        Assert.Equal(ClockStyle.Flip, added.Style);
    }
}
