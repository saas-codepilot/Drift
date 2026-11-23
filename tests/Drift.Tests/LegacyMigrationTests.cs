using Drift;
using Xunit;

namespace Drift.Tests;

public class LegacyMigrationTests
{
    private static string Temp() => Path.Combine(Path.GetTempPath(), "drift-mig-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void TheOldFolder_IsMovedWholeToTheNewName()
    {
        string root = Temp();
        string old = Path.Combine(root, "MacAerialScreenSaver"), fresh = Path.Combine(root, "Drift");
        Directory.CreateDirectory(Path.Combine(old, "library", "videos"));
        File.WriteAllText(Path.Combine(old, "settings.json"), "{\"a\":1}");
        File.WriteAllText(Path.Combine(old, "library", "videos", "v.mp4"), "x");
        Assert.True(LegacyMigration.MoveFolder(old, fresh));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(fresh, "settings.json")));
        Assert.True(File.Exists(Path.Combine(fresh, "library", "videos", "v.mp4")));
        Assert.False(Directory.Exists(old));
    }

    [Fact]
    public void AnExistingNewFolder_GetsOnlyWhatItLacks_AndNothingIsOverwritten()
    {
        string root = Temp();
        string old = Path.Combine(root, "MacAerialScreenSaver"), fresh = Path.Combine(root, "Drift");
        Directory.CreateDirectory(old);
        Directory.CreateDirectory(fresh);
        File.WriteAllText(Path.Combine(old, "settings.json"), "old");
        File.WriteAllText(Path.Combine(old, "app.log"), "old log");
        File.WriteAllText(Path.Combine(fresh, "app.log"), "new log"); // the new program already wrote a log
        Assert.True(LegacyMigration.MoveFolder(old, fresh));
        Assert.Equal("old", File.ReadAllText(Path.Combine(fresh, "settings.json")));
        Assert.Equal("new log", File.ReadAllText(Path.Combine(fresh, "app.log")));
        Assert.Equal("old log", File.ReadAllText(Path.Combine(old, "app.log"))); // never deleted
    }

    [Fact]
    public void NoOldFolder_MeansNothingHappens()
    {
        string root = Temp();
        Assert.False(LegacyMigration.MoveFolder(Path.Combine(root, "none"), Path.Combine(root, "Drift")));
        Assert.False(Directory.Exists(Path.Combine(root, "Drift")));
    }

    [Fact]
    public void AnOldAeroScapeScreenSaver_IsRecognised_AndReplacedByDriftOnInstall()
    {
        string root = Temp();
        string install = Path.Combine(root, "install");
        Directory.CreateDirectory(install);
        string oldScr = Path.Combine(install, LegacyMigration.OldScreenSaver);
        File.WriteAllBytes(oldScr, new byte[] { 9 });
        string exe = Path.Combine(root, "Drift.exe");
        File.WriteAllBytes(exe, new byte[] { 1, 2, 3 });
        var desktop = new Library.FakeDesktop();
        desktop.Set("SCRNSAVE.EXE", oldScr);
        desktop.Set("ScreenSaveActive", "1");
        desktop.Set("ScreenSaveTimeOut", "600");
        var reg = new Drift.Library.ScreenSaverRegistration(desktop, install, Path.Combine(root, "base"));

        Assert.True(reg.GetStatus().IsThisApp);
        Assert.True(reg.Install(exe, 10).Ok);
        Assert.Equal(Path.Combine(install, "Drift.scr"), desktop.Get("SCRNSAVE.EXE"));
        Assert.True(File.Exists(Path.Combine(install, "Drift.scr")));
        Assert.False(File.Exists(oldScr));
    }
}
