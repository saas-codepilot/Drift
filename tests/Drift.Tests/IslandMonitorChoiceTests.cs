using System.IO;
using System.Text.Json;
using System.Windows;
using Drift.Dynamic;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

/// <summary>Choosing which monitor the desktop Island floats on: the pick rules, the saved setting, the live move and the Studio control.</summary>
[Collection("IslandStore")]
public sealed class IslandMonitorChoiceTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public IslandMonitorChoiceTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    private static readonly MonitorInfo Main = new(new Rect(0, 0, 1920, 1080), @"\\.\DISPLAY1", true, 0);
    private static readonly MonitorInfo Side = new(new Rect(1920, 0, 2560, 1440), @"\\.\DISPLAY2", false, 1);

    [Fact]
    public void NoChoice_PicksTheMainMonitor_EvenWhenItIsNotFirst()
    {
        Assert.Same(Main, IslandMonitorChoice.Pick(new[] { Side, Main }, ""));
        Assert.Same(Main, IslandMonitorChoice.Pick(new[] { Side, Main }, null));
    }

    [Fact]
    public void ANamedMonitor_IsPicked_IgnoringCase()
    {
        Assert.Same(Side, IslandMonitorChoice.Pick(new[] { Main, Side }, "DISPLAY2"));
        Assert.Same(Side, IslandMonitorChoice.Pick(new[] { Main, Side }, " display2 "));
    }

    [Fact]
    public void AMonitorThatIsNotAttached_FallsBackToTheMainOne()
    {
        Assert.Same(Main, IslandMonitorChoice.Pick(new[] { Main, Side }, "DISPLAY7"));
        MonitorInfo noMain = Side;
        Assert.Same(noMain, IslandMonitorChoice.Pick(new[] { noMain }, "DISPLAY7")); // no main flag at all: the first one
        Assert.Null(IslandMonitorChoice.Pick(Array.Empty<MonitorInfo>(), "DISPLAY2"));
    }

    [Fact]
    public void TheChoice_DefaultsToMain_AndOlderFilesKeepThat()
    {
        Assert.Equal("", new IslandSettings().DesktopMonitor);
        var old = JsonSerializer.Deserialize<IslandSettings>("{\"DesktopEnabled\":true}")!;
        old.Normalize();
        Assert.Equal("", old.DesktopMonitor);
        var nulled = JsonSerializer.Deserialize<IslandSettings>("{\"DesktopMonitor\":null}")!;
        nulled.Normalize();
        Assert.Equal("", nulled.DesktopMonitor);
    }

    [Fact]
    public void TheChoice_IsSaved_AndReadBack()
    {
        var s = new IslandSettings { DesktopMonitor = "DISPLAY2" };
        Assert.True(IslandStore.Save(s));
        Assert.Equal("DISPLAY2", IslandStore.Load().DesktopMonitor);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void ChangingTheChoice_MovesTheRunningIslandToThatMonitor_AndBack()
    {
        DynamicFixtures.Sta(() =>
        {
            var monitors = new[] { Main, Side };
            DesktopIslandController? controller = null;
            controller = new DesktopIslandController(() => IslandMonitorChoice.Pick(monitors, controller!.Settings.DesktopMonitor)!.Bounds);
            controller.SetEnabled(true);
            try
            {
                Assert.Equal(Main.Bounds, controller.Area);

                controller.Settings.DesktopMonitor = "DISPLAY2";
                Assert.True(controller.WorkAreaMaybeChanged());
                Assert.Equal(Side.Bounds, controller.Area);
                Assert.True(controller.IsRunning);

                controller.Settings.DesktopMonitor = "";
                Assert.True(controller.WorkAreaMaybeChanged());
                Assert.Equal(Main.Bounds, controller.Area);
            }
            finally
            {
                controller.SetEnabled(false);
            }
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheStudioControl_StartsOnMainMonitor_AndSavesAChosenMonitor()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandSettings shared = DesktopIslandController.Shared.Settings;
            string before = shared.DesktopMonitor;
            try
            {
                shared.DesktopMonitor = "";
                var studio = new DynamicStudioView();
                Assert.Equal("Main monitor", studio.DesktopMonitorBox.Items[0]);
                Assert.Equal(0, studio.DesktopMonitorBox.SelectedIndex);

                if (studio.DesktopMonitorBox.Items.Count > 1)
                {
                    studio.DesktopMonitorBox.SelectedIndex = 1;
                    Assert.Equal(MonitorHelper.GetMonitors()[0].Key, shared.DesktopMonitor);
                    studio.DesktopMonitorBox.SelectedIndex = 0;
                    Assert.Equal("", shared.DesktopMonitor);
                }
            }
            finally
            {
                shared.DesktopMonitor = before;
            }
        });
    }
}
