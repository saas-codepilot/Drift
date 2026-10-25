using Xunit;

namespace MacAerialScreenSaver.Tests;

public class SaverSettingsTests
{
    [Fact]
    public void Defaults_AreSilentAndShuffled()
    {
        var settings = new SaverSettings();
        Assert.True(settings.Muted);
        Assert.True(settings.Shuffle);
        Assert.Empty(settings.VideoPaths);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValues()
    {
        var settings = new SaverSettings { Volume = 7.5, IdleMinutes = -3 };
        settings.Normalize();
        Assert.Equal(1.0, settings.Volume);
        Assert.Equal(1, settings.IdleMinutes);
    }

    [Fact]
    public void Normalize_RemovesBlankPathsAndHandlesNaN()
    {
        var settings = new SaverSettings
        {
            Volume = double.NaN,
            VideoPaths = new List<string> { @"C:\a.mp4", "", "   " },
        };
        settings.Normalize();
        Assert.Equal(0.5, settings.Volume);
        Assert.Single(settings.VideoPaths);
    }
}
