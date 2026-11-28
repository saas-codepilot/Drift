using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Drift.Library;
using Drift.MultiMonitor;
using Drift.Tests.Library;
using Xunit;

namespace Drift.Tests;

// ---------------------------------------------------------------- P1-3: mixed-DPI placement

public sealed class SaverPlacementTests
{
    [Fact]
    public void AWindowRescaledByADpiChange_IsRecognisedAsMisplaced()
    {
        var wanted = new Rect(3840, 0, 1920, 1080);
        Assert.False(SaverPlacement.NeedsReplace(new Rect(3840, 0, 1920, 1080), wanted));
        Assert.False(SaverPlacement.NeedsReplace(new Rect(3840.4, 0, 1920, 1080), wanted)); // rounding is not a move
        Assert.True(SaverPlacement.NeedsReplace(new Rect(3840, 0, 1280, 720), wanted));      // shrunk by 150 % -> 100 %
        Assert.True(SaverPlacement.NeedsReplace(new Rect(3840, 0, 2880, 1620), wanted));     // grown by 100 % -> 150 %
        Assert.True(SaverPlacement.NeedsReplace(new Rect(3000, 0, 1920, 1080), wanted));     // moved
    }

    [Fact]
    public void WindowsSizeQuestionAtANewDpi_IsAnsweredWithTheSamePixels()
    {
        IntPtr size = Marshal.AllocHGlobal(8);
        try
        {
            Marshal.WriteInt32(size, 0, 1280); // what Windows would suggest
            Marshal.WriteInt32(size, 4, 720);
            Assert.True(SaverPlacement.AnswerScaledSize(size, new Rect(1920, 0, 2560, 1440)));
            Assert.Equal(2560, Marshal.ReadInt32(size, 0));
            Assert.Equal(1440, Marshal.ReadInt32(size, 4));

            Assert.False(SaverPlacement.AnswerScaledSize(IntPtr.Zero, new Rect(0, 0, 10, 10)));
            Assert.False(SaverPlacement.AnswerScaledSize(size, Rect.Empty)); // nothing sensible to ask for: Windows decides
        }
        finally
        {
            Marshal.FreeHGlobal(size);
        }
    }

    [Fact]
    public void APanoramaOverMonitorsWithDifferentScaling_KeepsThePixelUnion()
    {
        // A 4K monitor at 150 % next to a 1080p monitor at 100 %: monitor bounds are physical pixels, so the panorama is their pixel union.
        var monitors = new[] { Mon.M(0, 0, 0, 3840, 2160, true), Mon.M(1, 3840, 540, 1920, 1080) };
        SaverSettings s = Mon.Settings("panorama");
        s.PanoramaMonitors.AddRange(new[] { "DISPLAY1", "DISPLAY2" });

        PlannedWindow pano = Assert.Single(MonitorPlan.Build(monitors, s).Windows, w => w.Kind == WindowKind.Panorama);

        Assert.Equal(new Rect(0, 0, 5760, 2160), pano.Bounds);
        // What a DPI change would do to that window (scaled by 100/150) is put right again.
        Assert.True(SaverPlacement.NeedsReplace(new Rect(0, 0, 3840, 1440), pano.Bounds));
    }
}

/// <summary>A real saver window on the real Windows desktop (CI). The DPI changes are the same messages Windows sends.</summary>
public sealed class SaverWindowDpiWindowsTests
{
    private const uint SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    private static Rect RectOf(IntPtr hwnd)
    {
        Assert.True(GetWindowRect(hwnd, out NativeRect r));
        return new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    private static void Settle()
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(20);
        }
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheSaverWindow_KeepsItsPixelArea_ThroughDpiChanges_AndFollowsAMove()
    {
        DynamicFixtures.Sta(() =>
        {
            var wanted = new Rect(40, 60, 640, 360);
            var window = new ScreenSaverWindow(wanted, new SaverSettings(), null, null, false) { Retiring = true };
            try
            {
                window.Show();
                Settle();
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                Assert.Equal(wanted, RectOf(hwnd));

                // What Windows and WPF do to a window that lands on a monitor with other scaling: it is resized. It is put back.
                SetWindowPos(hwnd, IntPtr.Zero, 40, 60, 427, 240, SwpNoZOrder | SwpNoActivate);
                Settle();
                Assert.Equal(wanted, RectOf(hwnd));

                // Windows asks for the size at 144 DPI (150 %): the answer is the same pixels.
                IntPtr size = Marshal.AllocHGlobal(8);
                try
                {
                    Marshal.WriteInt32(size, 0, 0);
                    Marshal.WriteInt32(size, 4, 0);
                    Assert.Equal(new IntPtr(1), SendMessage(hwnd, SaverPlacement.WmGetDpiScaledSize, new IntPtr(144), size));
                    Assert.Equal(640, Marshal.ReadInt32(size, 0));
                    Assert.Equal(360, Marshal.ReadInt32(size, 4));
                }
                finally
                {
                    Marshal.FreeHGlobal(size);
                }

                // A full DPI change with Windows' usual suggestion (the window scaled by 150 %): WPF follows it, then the window is put back.
                IntPtr suggested = Marshal.AllocHGlobal(Marshal.SizeOf<NativeRect>());
                try
                {
                    Marshal.StructureToPtr(new NativeRect { Left = 40, Top = 60, Right = 40 + 960, Bottom = 60 + 540 }, suggested, false);
                    SendMessage(hwnd, SaverPlacement.WmDpiChanged, new IntPtr((144 << 16) | 144), suggested);
                    Settle();
                    Assert.Equal(wanted, RectOf(hwnd));
                }
                finally
                {
                    Marshal.FreeHGlobal(suggested);
                }

                // After a monitor change the session moves the window: the new area is the one that is kept from then on.
                var moved = new Rect(0, 0, 800, 450);
                window.MoveTo(moved);
                Settle();
                Assert.Equal(moved, RectOf(hwnd));
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 533, 300, SwpNoZOrder | SwpNoActivate);
                Settle();
                Assert.Equal(moved, RectOf(hwnd));
            }
            finally
            {
                window.Close();
            }
        });
    }
}

// ---------------------------------------------------------------- P1-5: one screen saver location

public sealed class ScreenSaverSingleLocationTests : IDisposable
{
    private readonly string _root = Helpers.TempFolder();
    private readonly FakeDesktop _desktop = new();

    public void Dispose() => Helpers.Cleanup(_root);

    private string InstallFolder => Path.Combine(_root, "Programs", "Drift");

    private string LegacyCopy => Path.Combine(_root, "Drift", "Drift.scr");

    private ScreenSaverRegistration Make() => new(_desktop, InstallFolder, Path.Combine(_root, "single-file-base"), new[] { LegacyCopy });

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>What the installer leaves: Drift.exe, Drift.scr and its uninstaller in one folder.</summary>
    private void Installer(string version)
    {
        Write(Path.Combine(InstallFolder, "Drift.exe"), version);
        Write(Path.Combine(InstallFolder, "Drift.scr"), version);
        Write(Path.Combine(InstallFolder, "unins000.exe"), "uninstaller");
    }

    private void OldVersionRegistered(string version)
    {
        Write(LegacyCopy, version);
        _desktop.Set("SCRNSAVE.EXE", LegacyCopy);
        _desktop.Set("ScreenSaveActive", "0");
        _desktop.Set("ScreenSaveTimeOut", "900");
    }

    [Fact]
    public void AnOldCopyOutsideTheInstall_IsReplacedByTheInstallersFile_KeepingTheUsersChoices()
    {
        Installer("0.7");
        OldVersionRegistered("0.5");

        Assert.True(Make().MigrateLegacyCopy());

        Assert.Equal(Path.Combine(InstallFolder, "Drift.scr"), _desktop.Get("SCRNSAVE.EXE"));
        Assert.Equal("0.7", File.ReadAllText(Path.Combine(InstallFolder, "Drift.scr"))); // the installer's (newer) file is used, not overwritten
        Assert.False(File.Exists(LegacyCopy));
        Assert.Equal("0", _desktop.Get("ScreenSaveActive"));   // switched off stays off
        Assert.Equal("900", _desktop.Get("ScreenSaveTimeOut")); // the idle time is kept
    }

    [Fact]
    public void AnOldCopyWithoutAnInstall_IsMovedToTheOneFolder()
    {
        OldVersionRegistered("0.5");

        Assert.True(Make().MigrateLegacyCopy());

        string target = Path.Combine(InstallFolder, "Drift.scr");
        Assert.Equal(target, _desktop.Get("SCRNSAVE.EXE"));
        Assert.Equal("0.5", File.ReadAllText(target));
        Assert.False(File.Exists(LegacyCopy));
    }

    [Fact]
    public void Migration_LeavesEveryOtherSetupAlone()
    {
        Assert.False(Make().MigrateLegacyCopy()); // no screen saver at all

        _desktop.Set("SCRNSAVE.EXE", @"C:\Windows\System32\Ribbons.scr");
        Assert.False(Make().MigrateLegacyCopy());
        Assert.Equal(@"C:\Windows\System32\Ribbons.scr", _desktop.Get("SCRNSAVE.EXE"));

        Installer("0.7");
        _desktop.Set("SCRNSAVE.EXE", Path.Combine(InstallFolder, "Drift.scr"));
        Assert.False(Make().MigrateLegacyCopy()); // already in the one place

        _desktop.Set("SCRNSAVE.EXE", LegacyCopy); // registered, but the old file is gone and nothing is installed elsewhere either
        Directory.Delete(InstallFolder, true);
        Assert.False(Make().MigrateLegacyCopy());
        Assert.Equal(LegacyCopy, _desktop.Get("SCRNSAVE.EXE"));
    }

    [Fact]
    public void InstallFromAPortableCopy_UsesTheOneFolder_AndRemovesTheOldCopy()
    {
        Write(LegacyCopy, "0.5");
        string portable = Path.Combine(_root, "Downloads", "Drift.exe");
        Write(portable, "0.7");

        ScreenSaverRegistration reg = Make();
        Assert.True(reg.Install(portable, 5).Ok);

        Assert.Equal(Path.Combine(InstallFolder, "Drift.scr"), reg.InstalledPath);
        Assert.Equal(reg.InstalledPath, _desktop.Get("SCRNSAVE.EXE"));
        Assert.Equal("0.7", File.ReadAllText(reg.InstalledPath));
        Assert.False(File.Exists(LegacyCopy));
    }

    [Fact]
    public void RemoveInsideSettings_KeepsTheInstallersFile_ButRemovesOldCopies()
    {
        Installer("0.7");
        Write(LegacyCopy, "0.5");
        ScreenSaverRegistration reg = Make();
        Assert.True(reg.IsInstallerOwned);
        Assert.True(reg.Install(Path.Combine(InstallFolder, "Drift.exe"), 5).Ok);

        Assert.True(reg.Remove().Ok);

        Assert.Null(_desktop.Get("SCRNSAVE.EXE"));
        Assert.True(File.Exists(Path.Combine(InstallFolder, "Drift.scr"))); // its uninstaller removes it; "Install" here uses it again
        Assert.False(File.Exists(LegacyCopy));
    }

    [Fact]
    public void TheOneFolder_IsWhereTheInstallerPutDrift_EvenAfterACustomFolderWasChosen()
    {
        string custom = Path.Combine(_root, "Apps", "Drift");
        Write(Path.Combine(custom, "unins000.exe"), "uninstaller");
        string fallback = Path.Combine(_root, "Programs", "Drift");

        Assert.Equal(Path.GetFullPath(custom), ScreenSaverRegistration.InstallFolderFor(custom + Path.DirectorySeparatorChar, fallback));
        Assert.Equal(fallback, ScreenSaverRegistration.InstallFolderFor(Path.Combine(_root, "Downloads"), fallback)); // a portable copy
        Assert.Equal(fallback, ScreenSaverRegistration.InstallFolderFor("", fallback));
    }
}
