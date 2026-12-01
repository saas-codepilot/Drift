using System.Windows;
using System.Windows.Controls.Primitives;
using Drift.Dynamic;
using Xunit;

namespace Drift.Tests;

/// <summary>The Island's X button must always hide it (also after the shortcut showed it), and a full-screen app is only believed when its window really fills the monitor.</summary>
public class IslandHideAndFrontTests
{
    private static void Click(System.Windows.Controls.Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static IslandWindow NewWindow() =>
        new(new Rect(0, 0, 1920, 1080), new IslandSettings { HideWhenNoMedia = false, AutoHide = false }, new MediaSessionService(new FakeBackend()), true);

    [Fact]
    [Trait("Category", "Windows")]
    public void TheXButton_HidesTheIsland()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandWindow w = NewWindow();
            w.TickForTest();
            Assert.True(w.IsShown);
            Click(w.View.HideButton);
            w.TickForTest();
            Assert.False(w.IsShown);
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheXButton_StillHidesTheIsland_AfterTheShortcutShowedIt()
    {
        DynamicFixtures.Sta(() =>
        {
            IslandWindow w = NewWindow();
            w.ForceShown(); // what the shortcut does when it starts the Island
            w.TickForTest();
            Assert.True(w.IsShown);

            Click(w.View.HideButton);
            w.TickForTest();
            Assert.False(w.IsShown, "the X must hide it even though the shortcut showed it");

            w.ToggleForced(); // and the shortcut brings it back
            w.TickForTest();
            Assert.True(w.IsShown);
        });
    }

    [Fact]
    public void AWindowThatFillsItsMonitor_CountsAsFullScreen_AnythingSmallerDoesNot()
    {
        var monitor = new Rect(1920, 0, 2560, 1440);
        Assert.True(DesktopContext.CoversMonitor(monitor, monitor));
        Assert.True(DesktopContext.CoversMonitor(new Rect(1919, -1, 2562, 1442), monitor)); // a window that overhangs a little (borders)
        Assert.True(DesktopContext.CoversMonitor(new Rect(1920, 0, 2559, 1440), monitor)); // a pixel of rounding
        Assert.False(DesktopContext.CoversMonitor(new Rect(1920, 0, 2560, 1400), monitor)); // maximised, taskbar still visible
        Assert.False(DesktopContext.CoversMonitor(new Rect(0, 0, 1920, 1080), monitor)); // a window on the other monitor
        Assert.False(DesktopContext.CoversMonitor(new Rect(2000, 100, 800, 600), monitor));
    }

    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("UnrealWindow", false)]
    public void TheDesktopItself_IsNotAFullScreenApp(string windowClass, bool isShell) => Assert.Equal(isShell, DesktopContext.IsShellClass(windowClass));

    [Fact]
    public void TheCheck_NeverThrows_AndExplainsItsAnswer()
    {
        DesktopContext.FrontInfo info = DesktopContext.InspectFront();
        Assert.False(string.IsNullOrWhiteSpace(info.Description));
        Assert.False(string.IsNullOrWhiteSpace(DesktopContext.DescribeFront()));
        _ = DesktopContext.FullScreenAppInFront();
    }
}
