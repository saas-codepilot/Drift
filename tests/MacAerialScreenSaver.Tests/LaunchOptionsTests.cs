using Xunit;

namespace MacAerialScreenSaver.Tests;

public class LaunchOptionsTests
{
    [Fact]
    public void NoArguments_MeansConfigure()
    {
        var options = LaunchOptions.Parse(Array.Empty<string>());
        Assert.Equal(LaunchMode.Configure, options.Mode);
    }

    [Theory]
    [InlineData("/s")]
    [InlineData("/S")]
    [InlineData("-s")]
    public void SlashS_MeansRun(string arg)
    {
        Assert.Equal(LaunchMode.Run, LaunchOptions.Parse(new[] { arg }).Mode);
    }

    [Fact]
    public void SlashP_WithHandle_MeansPreview()
    {
        var options = LaunchOptions.Parse(new[] { "/p", "12345" });
        Assert.Equal(LaunchMode.Preview, options.Mode);
        Assert.Equal(new IntPtr(12345), options.ParentWindow);
    }

    [Fact]
    public void SlashC_WithColonHandle_MeansConfigure()
    {
        var options = LaunchOptions.Parse(new[] { "/c:6789" });
        Assert.Equal(LaunchMode.Configure, options.Mode);
        Assert.Equal(new IntPtr(6789), options.ParentWindow);
    }

    [Theory]
    [InlineData("/trial")]
    [InlineData("-TRIAL")]
    public void Trial_OpensTheTrial(string arg)
    {
        Assert.Equal(LaunchMode.Trial, LaunchOptions.Parse(new[] { arg }).Mode);
    }

    [Fact]
    public void TheThreeWindowsArguments_AreUnchangedByTheTrial()
    {
        Assert.Equal(LaunchMode.Run, LaunchOptions.Parse(new[] { "/s" }).Mode);
        Assert.Equal(LaunchMode.Preview, LaunchOptions.Parse(new[] { "/p", "1" }).Mode);
        Assert.Equal(LaunchMode.Configure, LaunchOptions.Parse(new[] { "/c" }).Mode);
    }

    [Fact]
    public void UnknownArgument_FallsBackToConfigure()
    {
        Assert.Equal(LaunchMode.Configure, LaunchOptions.Parse(new[] { "/banana" }).Mode);
    }

    [Fact]
    public void BadHandle_IsIgnored()
    {
        var options = LaunchOptions.Parse(new[] { "/p", "not-a-number" });
        Assert.Equal(LaunchMode.Preview, options.Mode);
        Assert.Equal(IntPtr.Zero, options.ParentWindow);
    }

    [Fact]
    public void ManualTestFlag_IsOnlySetForRunWithTest()
    {
        var test = LaunchOptions.Parse(new[] { "/s", "/test" });
        Assert.Equal(LaunchMode.Run, test.Mode);
        Assert.True(test.IsManualTest);

        // Windows starts the saver with a bare /s: that is the real thing and must not look like a test.
        Assert.False(LaunchOptions.Parse(new[] { "/s" }).IsManualTest);
        Assert.False(LaunchOptions.Parse(new[] { "/c", "/test" }).IsManualTest);
    }

    [Fact]
    public void DiagnoseAndSelfTest_TakeAnOptionalPath()
    {
        var d = LaunchOptions.Parse(new[] { "/diagnose", @"C:\out\report.txt" });
        Assert.Equal(LaunchMode.Diagnose, d.Mode);
        Assert.Equal(@"C:\out\report.txt", d.Extra);
        Assert.Null(LaunchOptions.Parse(new[] { "/diagnose" }).Extra);
        Assert.Equal(LaunchMode.SelfTest, LaunchOptions.Parse(new[] { "/selftest", "folder" }).Mode);
        LaunchOptions c = LaunchOptions.Parse(new[] { "/codecs", @"C:\out\c.txt" });
        Assert.Equal(LaunchMode.Codecs, c.Mode);
        Assert.Equal(@"C:\out\c.txt", c.Extra);
    }
}
