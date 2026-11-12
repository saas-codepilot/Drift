using System.IO;
using MacAerialScreenSaver;
using MacAerialScreenSaver.Library;
using Microsoft.Win32;
using Xunit;

namespace MacAerialScreenSaver.Tests;

[Collection("SettingsFolder")]
public class AeroScapeFeatureTests
{
    [Fact]
    public void LaunchOptions_TrayArgument_StartsHiddenMode()
    {
        Assert.Equal(LaunchMode.Tray, LaunchOptions.Parse(new[] { "/tray" }).Mode);
        Assert.Equal(LaunchMode.Configure, LaunchOptions.Parse(Array.Empty<string>()).Mode);
        Assert.Equal(LaunchMode.Run, LaunchOptions.Parse(new[] { "/s" }).Mode);
    }

    [Fact]
    public void Settings_NewOptions_HaveSafeDefaults_AndFavouritesAreCleaned()
    {
        var s = new SaverSettings();
        Assert.True(s.CloseToTray);
        Assert.False(s.StartWithWindows);
        Assert.False(s.Paused);
        s.FavoriteIds = new List<string> { "a", "A", "", "  ", "b" };
        s.Normalize();
        Assert.Equal(new[] { "a", "b" }, s.FavoriteIds);
    }

    [Fact]
    public void SettingsStore_Update_PersistsASingleChange_WithoutLosingOthers()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aeroscape-test-" + Guid.NewGuid().ToString("N"));
        string old = SettingsStore.FolderPath;
        try
        {
            SettingsStore.FolderPath = folder;
            Assert.True(SettingsStore.Save(new SaverSettings { FadeSeconds = 3.5 }));
            Assert.True(SettingsStore.Update(s => s.FavoriteIds.Add("x")));
            SaverSettings loaded = SettingsStore.Load();
            Assert.Equal(3.5, loaded.FadeSeconds);
            Assert.Equal(new[] { "x" }, loaded.FavoriteIds);
        }
        finally
        {
            SettingsStore.FolderPath = old;
            if (Directory.Exists(folder)) { Directory.Delete(folder, true); }
        }
    }

    [Fact]
    public void StartupRegistration_RoundTrips_OnAThrowAwayKey()
    {
        string key = @"Software\AeroScapeTests\" + Guid.NewGuid().ToString("N");
        string old = StartupRegistration.KeyPath;
        try
        {
            StartupRegistration.KeyPath = key;
            Assert.False(StartupRegistration.IsEnabled());
            Assert.True(StartupRegistration.Set(true, @"C:\Apps\AeroScape.exe"));
            Assert.True(StartupRegistration.IsEnabled());
            using (RegistryKey? k = Registry.CurrentUser.OpenSubKey(key))
            {
                Assert.Equal("\"C:\\Apps\\AeroScape.exe\" /tray", k!.GetValue(StartupRegistration.ValueName));
            }

            Assert.True(StartupRegistration.Set(false, null));
            Assert.False(StartupRegistration.IsEnabled());
            Assert.False(StartupRegistration.Set(true, ""));
        }
        finally
        {
            StartupRegistration.KeyPath = old;
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\AeroScapeTests", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void LibraryStore_IncompleteDownloads_AreCountedAndCleared_FinishedFilesAreNot()
    {
        string root = Path.Combine(Path.GetTempPath(), "aeroscape-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LibraryStore(root);
            Directory.CreateDirectory(store.VideosFolder);
            File.WriteAllBytes(Path.Combine(store.VideosFolder, "a.mp4.part"), new byte[100]);
            File.WriteAllBytes(Path.Combine(store.VideosFolder, "b.webm.part"), new byte[50]);
            File.WriteAllBytes(Path.Combine(store.VideosFolder, "done.mp4"), new byte[10]);
            Assert.Equal((2, 150L), store.IncompleteSummary());
            Assert.Equal(2, store.ClearIncomplete());
            Assert.Equal((0, 0L), store.IncompleteSummary());
            Assert.True(File.Exists(Path.Combine(store.VideosFolder, "done.mp4")));
            Assert.True(store.FreeSpaceBytes() > 0);
        }
        finally
        {
            if (Directory.Exists(root)) { Directory.Delete(root, true); }
        }
    }
}
