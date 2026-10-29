using System.IO;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

internal sealed class FakeDesktop : IDesktopSettings
{
    public Dictionary<string, string> Values { get; } = new();
    public string? Get(string name) => Values.TryGetValue(name, out string? v) ? v : null;
    public void Set(string name, string value) => Values[name] = value;
    public void Remove(string name) => Values.Remove(name);
}

public sealed class ScreenSaverRegistrationTests : IDisposable
{
    private readonly string _root = Helpers.TempFolder();
    private readonly FakeDesktop _desktop = new();

    public void Dispose() => Helpers.Cleanup(_root);

    private ScreenSaverRegistration Make(string? baseDir = null) =>
        new(_desktop, Path.Combine(_root, "install"), baseDir ?? Path.Combine(_root, "single-file-base"));

    private string FakeExe()
    {
        Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, "MacAerialScreenSaver.exe");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        return path;
    }

    [Fact]
    public void Install_CopiesTheFile_AndSetsTheThreeWindowsValues()
    {
        ScreenSaverRegistration reg = Make();
        RegistrationResult r = reg.Install(FakeExe(), 7);

        Assert.True(r.Ok, r.Message);
        Assert.True(File.Exists(reg.InstalledPath));
        Assert.EndsWith("MacAerialScreenSaver.scr", reg.InstalledPath);
        Assert.Equal(reg.InstalledPath, _desktop.Get("SCRNSAVE.EXE"));
        Assert.Equal("1", _desktop.Get("ScreenSaveActive"));
        Assert.Equal("420", _desktop.Get("ScreenSaveTimeOut"));

        ScreenSaverStatus status = reg.GetStatus();
        Assert.True(status.IsThisApp && status.Active && status.FileExists);
        Assert.Equal(420, status.TimeoutSeconds);
        Assert.Contains("7 minute", status.Describe());
    }

    [Fact]
    public void Install_ClampsTheIdleTime()
    {
        Make().Install(FakeExe(), 0);
        Assert.Equal("60", _desktop.Get("ScreenSaveTimeOut"));
        Make().Install(FakeExe(), 100000);
        Assert.Equal((240 * 60).ToString(), _desktop.Get("ScreenSaveTimeOut"));
    }

    [Fact]
    public void Install_RefusesTheMultiFileBuild()
    {
        string baseDir = Path.Combine(_root, "multi");
        Directory.CreateDirectory(baseDir);
        File.WriteAllText(Path.Combine(baseDir, "MacAerialScreenSaver.dll"), "x");

        RegistrationResult r = Make(baseDir).Install(FakeExe(), 5);

        Assert.False(r.Ok);
        Assert.Contains("multi-file", r.Message);
        Assert.Null(_desktop.Get("SCRNSAVE.EXE"));
    }

    [Fact]
    public void Install_FromTheInstalledCopyItself_DoesNotTryToCopyOverItself()
    {
        ScreenSaverRegistration reg = Make();
        Assert.True(reg.Install(FakeExe(), 5).Ok);
        RegistrationResult again = reg.Install(reg.InstalledPath, 10);
        Assert.True(again.Ok, again.Message);
        Assert.Equal("600", _desktop.Get("ScreenSaveTimeOut"));
    }

    [Fact]
    public void Install_MissingSource_IsAClearError()
    {
        RegistrationResult r = Make().Install(Path.Combine(_root, "nope.exe"), 5);
        Assert.False(r.Ok);
        Assert.Null(_desktop.Get("SCRNSAVE.EXE"));
    }

    [Fact]
    public void Remove_OnlyRemovesOurOwnSetting()
    {
        _desktop.Set("SCRNSAVE.EXE", @"C:\Windows\System32\Bubbles.scr");
        RegistrationResult r = Make().Remove();
        Assert.True(r.Ok);
        Assert.Equal(@"C:\Windows\System32\Bubbles.scr", _desktop.Get("SCRNSAVE.EXE"));
    }

    [Fact]
    public void Remove_UnregistersAndDeletesTheCopy()
    {
        ScreenSaverRegistration reg = Make();
        reg.Install(FakeExe(), 5);
        RegistrationResult r = reg.Remove();
        Assert.True(r.Ok);
        Assert.Null(_desktop.Get("SCRNSAVE.EXE"));
        Assert.False(File.Exists(reg.InstalledPath));
    }

    [Fact]
    public void Status_DescribesOtherSaversAndNone()
    {
        Assert.Contains("no screen saver", Make().GetStatus().Describe());
        _desktop.Set("SCRNSAVE.EXE", @"C:\Windows\System32\Ribbons.scr");
        ScreenSaverStatus s = Make().GetStatus();
        Assert.False(s.IsThisApp);
        Assert.Contains("Ribbons.scr", s.Describe());
    }

    [Fact]
    public void Status_WarnsWhenTheFileWentMissing()
    {
        ScreenSaverRegistration reg = Make();
        reg.Install(FakeExe(), 5);
        File.Delete(reg.InstalledPath);
        Assert.Contains("missing", reg.GetStatus().Describe());
    }
}

public class SelfTestJudgeTests
{
    [Fact]
    public void Passes_AfterTwoVideosAndACrossfade()
    {
        var j = new SelfTestJudge();
        j.Add("playing", "a|1920|1080");
        Assert.False(j.Done);
        j.Add("log", "crossfade #1 done: fade 1.00s, next video started 90 ms after the request");
        j.Add("playing", "b|1920|1080");
        Assert.True(j.Done);
        Assert.True(j.Passed);
        Assert.StartsWith("PASS", j.Report(false));
    }

    [Fact]
    public void Fails_WhenThePlayerFallsBack_OrReportsAnError_OrZeroSize()
    {
        var a = new SelfTestJudge();
        a.Add("fallback", "WebView2 could not start");
        Assert.True(a.Done);
        Assert.False(a.Passed);

        var b = new SelfTestJudge();
        b.Add("playing", "a|0|0");
        b.Add("playing", "b|1920|1080");
        b.Add("log", "crossfade #1 done");
        Assert.False(b.Passed);
        Assert.Contains("0x0", b.Report(false));
    }

    [Fact]
    public void TimeoutIsReportedAsAFailure()
    {
        var j = new SelfTestJudge();
        j.Add("playing", "a|1920|1080");
        string report = j.Report(timedOut: true);
        Assert.StartsWith("FAIL", report);
        Assert.Contains("timed out", report);
    }
}
