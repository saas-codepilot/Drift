using System.IO;
using MacAerialScreenSaver.Library;
using Microsoft.Win32;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

/// <summary>Uses the real Windows registry (HKCU\Control Panel\Desktop), so it only runs on Windows (CI) and restores what it changes.</summary>
public sealed class ScreenSaverRegistryWindowsTests
{
    private static readonly string[] Names = { "SCRNSAVE.EXE", "ScreenSaveActive", "ScreenSaveTimeOut" };

    [Fact]
    [Trait("Category", "Windows")]
    public void RealRegistry_InstallThenRemove_RoundTrips()
    {
        var real = new RegistryDesktopSettings();
        var original = Names.ToDictionary(n => n, n => real.Get(n));
        string root = Path.Combine(Path.GetTempPath(), "mas-reg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string exe = Path.Combine(root, "MacAerialScreenSaver.exe");
            File.WriteAllBytes(exe, new byte[] { 1, 2, 3 });
            var reg = new ScreenSaverRegistration(real, Path.Combine(root, "install"), Path.Combine(root, "empty"));

            RegistrationResult install = reg.Install(exe, 9);
            Assert.True(install.Ok, install.Message);

            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")!)
            {
                Assert.Equal(reg.InstalledPath, (string?)key.GetValue("SCRNSAVE.EXE"));
                Assert.Equal("540", (string?)key.GetValue("ScreenSaveTimeOut"));
                Assert.Equal("1", (string?)key.GetValue("ScreenSaveActive"));
            }

            Assert.True(reg.GetStatus().IsThisApp);
            Assert.True(reg.Remove().Ok);
            Assert.Null(real.Get("SCRNSAVE.EXE"));
        }
        finally
        {
            foreach (string n in Names)
            {
                if (original[n] is { } v)
                {
                    real.Set(n, v);
                }
                else
                {
                    real.Remove(n);
                }
            }

            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
