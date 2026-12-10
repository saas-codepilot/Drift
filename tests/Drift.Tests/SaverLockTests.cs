using System.IO;
using System.Text.Json;
using Xunit;

namespace Drift.Tests;

/// <summary>Ending the screen saver can lock the PC, so Windows asks for the PIN or password. Nothing else about the saver changes.</summary>
[Collection("SettingsFolder")]
public sealed class SaverLockTests : IDisposable
{
    private readonly string _originalFolder = SettingsStore.FolderPath;
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "mas-tests-" + Guid.NewGuid().ToString("N"));

    public SaverLockTests() => SettingsStore.FolderPath = _temp;

    public void Dispose()
    {
        SettingsStore.FolderPath = _originalFolder;
        try
        {
            if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    [Theory]
    [InlineData(true, true, false, true)]    // on, a person ended a real run: lock
    [InlineData(false, true, false, false)]  // the option is off
    [InlineData(true, false, false, false)]  // ended by the PC locking, sleeping, the sleep timer or a display change
    [InlineData(true, true, true, false)]    // a test run from the Settings window
    [InlineData(false, false, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, true, false)]
    public void OnlyARealRun_EndedByAPerson_WithTheOptionOn_Locks(bool on, bool byUser, bool manual, bool expected) =>
        Assert.Equal(expected, SaverLock.ShouldLock(on, byUser, manual));

    [Fact]
    public void TheOption_IsOffByDefault_AndOlderSettingsFilesKeepItOff()
    {
        Assert.False(new SaverSettings().LockWhenSaverEnds);
        var old = JsonSerializer.Deserialize<SaverSettings>("{\"IdleMinutes\":7,\"SleepAfterSaver\":true,\"SleepAfterMinutes\":30}")!; // a file from before the option
        old.Normalize();
        Assert.False(old.LockWhenSaverEnds);
        Assert.True(old.SleepAfterSaver); // the sleep timer is untouched
        Assert.Equal(30, old.SleepAfterMinutes);
        Assert.Equal(7, old.IdleMinutes);
    }

    [Fact]
    public void TheOption_IsSaved_AndReadBack_WithoutChangingTheSleepTimer()
    {
        var s = new SaverSettings { LockWhenSaverEnds = true, SleepAfterSaver = true, SleepAfterMinutes = 30, IdleMinutes = 5 };
        Assert.True(SettingsStore.Save(s));
        SaverSettings back = SettingsStore.Load();
        Assert.True(back.LockWhenSaverEnds);
        Assert.True(back.SleepAfterSaver);
        Assert.Equal(30, back.SleepAfterMinutes);
        Assert.Equal(5, back.IdleMinutes);

        s.LockWhenSaverEnds = false;
        Assert.True(SettingsStore.Save(s));
        Assert.False(SettingsStore.Load().LockWhenSaverEnds);
    }

    [Fact]
    public void NoHookIsMade_WhenTheOptionIsOff_OrForATestRun()
    {
        Assert.Null(SaverLock.HookFor(new SaverSettings { LockWhenSaverEnds = false }, manualTest: false, () => throw new InvalidOperationException("must not ask")));
        Assert.Null(SaverLock.HookFor(new SaverSettings { LockWhenSaverEnds = true }, manualTest: true, () => throw new InvalidOperationException("must not ask")));
    }

    [Fact]
    public void TheHook_AsksWindowsToLockOnce_AndSaysSo()
    {
        int asked = 0;
        var log = new List<string>();
        Action hook = SaverLock.HookFor(new SaverSettings { LockWhenSaverEnds = true }, manualTest: false, () => { asked++; return null; }, log.Add)!;
        hook();
        Assert.Equal(1, asked);
        Assert.Contains("lock the PC", Assert.Single(log));
    }

    [Fact]
    public void WhenWindowsRefusesToLock_TheReasonIsLogged_AndNothingThrows()
    {
        var log = new List<string>();
        Action hook = SaverLock.HookFor(new SaverSettings { LockWhenSaverEnds = true }, false, () => "Windows did not accept the lock request.", log.Add)!;
        hook();
        Assert.Contains("did not work", Assert.Single(log));
        Assert.Contains("did not accept", log[0]);
    }

    [Fact]
    public void RequestingTheLock_ReportsSuccess_Refusal_AndFailure()
    {
        Assert.Null(SaverLock.Request(() => true));
        Assert.Contains("did not accept", SaverLock.Request(() => false));
        Assert.Contains("boom", SaverLock.Request(() => throw new InvalidOperationException("boom")));
    }

    [Fact]
    public void WhenAPersonEndsTheSaver_TheLockComesFirst_ThenTheSaverCloses_Once()
    {
        var steps = new List<string>();
        bool requested = false;
        ScreenSaverWindow.TryRequestExit(ref requested, endedByUser: true, () => steps.Add("lock"), () => steps.Add("close"));
        ScreenSaverWindow.TryRequestExit(ref requested, endedByUser: true, () => steps.Add("lock again"), () => steps.Add("close again")); // a second key press
        Assert.Equal(new[] { "lock", "close" }, steps); // the desktop is never shown between the two
    }

    [Fact]
    public void WhenTheSaverEndsForAnotherReason_NothingIsLocked_ButItStillCloses()
    {
        var steps = new List<string>();
        bool requested = false;
        ScreenSaverWindow.TryRequestExit(ref requested, endedByUser: false, () => steps.Add("lock"), () => steps.Add("close"));
        Assert.Equal(new[] { "close" }, steps);
    }

    [Fact]
    public void WithNoHook_ItJustCloses_AsBefore()
    {
        var steps = new List<string>();
        bool requested = false;
        ScreenSaverWindow.TryRequestExit(ref requested, endedByUser: true, null, () => steps.Add("close"));
        Assert.Equal(new[] { "close" }, steps);
    }

    [Fact]
    public void AHookThatFails_NeverKeepsTheSaverOnScreen()
    {
        var steps = new List<string>();
        bool requested = false;
        ScreenSaverWindow.TryRequestExit(ref requested, endedByUser: true, () => throw new InvalidOperationException("lock failed"), () => steps.Add("close"));
        Assert.Equal(new[] { "close" }, steps);
        Assert.True(requested);
    }
}
