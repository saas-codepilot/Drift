using System.Text.Json;
using MacAerialScreenSaver;
using Xunit;

namespace MacAerialScreenSaver.Tests;

/// <summary>The sleep-after-screensaver logic, driven by a fake clock. Nothing here can put a computer to sleep.</summary>
public class SleepTimerTests
{
    private sealed class Clock
    {
        public long Ms;
        public long Now() => Ms;
        public void Advance(TimeSpan t) => Ms += (long)t.TotalMilliseconds;
    }

    [Fact]
    public void DoesNotFire_BeforeItIsStarted()
    {
        var clock = new Clock();
        var timer = new SleepTimer(TimeSpan.FromMinutes(30), clock.Now);
        clock.Advance(TimeSpan.FromHours(5));
        Assert.False(timer.IsRunning);
        Assert.False(timer.Poll());
    }

    [Fact]
    public void DoesNotFire_JustBeforeTheTime_ThenFiresOnce()
    {
        var clock = new Clock();
        var timer = new SleepTimer(TimeSpan.FromMinutes(30), clock.Now);
        timer.Start();

        clock.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(59));
        Assert.False(timer.Poll());

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(timer.Poll());

        clock.Advance(TimeSpan.FromHours(1));
        Assert.False(timer.Poll());
        Assert.False(timer.IsRunning);
    }

    [Fact]
    public void Cancel_StopsItForGood_EvenAfterTheTimePasses()
    {
        var clock = new Clock();
        var timer = new SleepTimer(TimeSpan.FromMinutes(30), clock.Now);
        timer.Start();
        clock.Advance(TimeSpan.FromMinutes(10));
        timer.Cancel();
        clock.Advance(TimeSpan.FromHours(2));
        Assert.False(timer.Poll());
        Assert.Equal(TimeSpan.Zero, timer.Remaining);
    }

    [Fact]
    public void StartingAgain_RestartsTheCount()
    {
        var clock = new Clock();
        var timer = new SleepTimer(TimeSpan.FromMinutes(30), clock.Now);
        timer.Start();
        clock.Advance(TimeSpan.FromMinutes(25));
        timer.Start();
        clock.Advance(TimeSpan.FromMinutes(25));
        Assert.False(timer.Poll());
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.True(timer.Poll());
    }

    [Fact]
    public void AnOldTimer_NeverAffectsANewOne()
    {
        var clock = new Clock();
        var first = new SleepTimer(TimeSpan.FromMinutes(1), clock.Now);
        first.Start();
        first.Cancel(); // the first screen saver run ended

        clock.Advance(TimeSpan.FromMinutes(10));
        var second = new SleepTimer(TimeSpan.FromMinutes(1), clock.Now); // a new run starts later
        second.Start();

        Assert.False(first.Poll());
        Assert.False(second.Poll());
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(first.Poll());
        Assert.True(second.Poll());
    }

    [Fact]
    public void Remaining_CountsDown()
    {
        var clock = new Clock();
        var timer = new SleepTimer(TimeSpan.FromMinutes(1), clock.Now);
        timer.Start();
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(TimeSpan.FromSeconds(40), timer.Remaining);
    }

    [Fact]
    public void OneMinuteTestDuration_Works()
    {
        var clock = new Clock();
        var timer = new SleepTimer(TimeSpan.FromMinutes(SleepTimer.ClampMinutes(1)), clock.Now);
        timer.Start();
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.False(timer.Poll());
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(timer.Poll());
    }

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(30, 30)]
    [InlineData(100000, 720)]
    public void ClampMinutes_KeepsValuesSensible(int input, int expected) => Assert.Equal(expected, SleepTimer.ClampMinutes(input));

    [Fact]
    public void Settings_DefaultToOff_With30Minutes()
    {
        var s = new SaverSettings();
        Assert.False(s.SleepAfterSaver);
        Assert.Equal(30, s.SleepAfterMinutes);
    }

    [Fact]
    public void Settings_OldFileWithoutTheFields_GetsTheDefaults()
    {
        SaverSettings? s = JsonSerializer.Deserialize<SaverSettings>("{\"IdleMinutes\":7}");
        Assert.NotNull(s);
        s!.Normalize();
        Assert.False(s.SleepAfterSaver);
        Assert.Equal(30, s.SleepAfterMinutes);
        Assert.Equal(7, s.IdleMinutes);
    }

    [Fact]
    public void Settings_AreClamped_AndSurviveARoundTrip()
    {
        var s = new SaverSettings { SleepAfterSaver = true, SleepAfterMinutes = 9999 };
        s.Normalize();
        Assert.Equal(720, s.SleepAfterMinutes);

        SaverSettings? back = JsonSerializer.Deserialize<SaverSettings>(JsonSerializer.Serialize(s));
        Assert.NotNull(back);
        Assert.True(back!.SleepAfterSaver);
        Assert.Equal(720, back.SleepAfterMinutes);
    }

    [Fact]
    public void PreviewPane_WithoutARealWindow_IsNotOpened()
    {
        Assert.False(PreviewPane.CanOpen(IntPtr.Zero));
        Assert.Null(PreviewPane.TryOpen(IntPtr.Zero, () => { }));
    }
}
