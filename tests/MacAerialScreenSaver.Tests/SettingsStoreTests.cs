using System.IO;
using Xunit;

namespace MacAerialScreenSaver.Tests;

/// <summary>Uses a temporary folder so the tests never touch the real %AppData% settings.</summary>
[Collection("SettingsFolder")]
public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _originalFolder = SettingsStore.FolderPath;
    private readonly string _tempFolder = Path.Combine(Path.GetTempPath(), "mas-tests-" + Guid.NewGuid().ToString("N"));

    public SettingsStoreTests()
    {
        SettingsStore.FolderPath = _tempFolder;
    }

    public void Dispose()
    {
        SettingsStore.FolderPath = _originalFolder;
        try
        {
            if (Directory.Exists(_tempFolder))
            {
                Directory.Delete(_tempFolder, recursive: true);
            }
        }
        catch (IOException)
        {
            // Temp cleanup is best-effort.
        }
    }

    [Fact]
    public void Load_WhenNoFileExists_ReturnsDefaults()
    {
        SaverSettings settings = SettingsStore.Load();

        Assert.Empty(settings.VideoPaths);
        Assert.True(settings.Muted);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsValues()
    {
        var original = new SaverSettings
        {
            VideoPaths = new List<string> { @"C:\videos\aerial.mp4" },
            Muted = false,
            Volume = 0.25,
            Shuffle = false,
        };

        Assert.True(SettingsStore.Save(original));
        SaverSettings loaded = SettingsStore.Load();

        Assert.Equal(new[] { @"C:\videos\aerial.mp4" }, loaded.VideoPaths);
        Assert.False(loaded.Muted);
        Assert.Equal(0.25, loaded.Volume);
        Assert.False(loaded.Shuffle);
    }

    [Fact]
    public void Load_DamagedJson_ReturnsDefaultsAndKeepsACopy()
    {
        Directory.CreateDirectory(_tempFolder);
        File.WriteAllText(SettingsStore.FilePath, "{ this is not json");

        SaverSettings settings = SettingsStore.Load();

        Assert.Empty(settings.VideoPaths);
        Assert.True(File.Exists(SettingsStore.FilePath + ".bad"));
    }

    [Fact]
    public void Save_ClampsOutOfRangeVolume()
    {
        Assert.True(SettingsStore.Save(new SaverSettings { Volume = 42 }));
        Assert.Equal(1.0, SettingsStore.Load().Volume);
    }
}
