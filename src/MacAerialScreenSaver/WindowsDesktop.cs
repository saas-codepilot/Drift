using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MacAerialScreenSaver;

/// <summary>Tells Windows that the screen saver settings changed, and opens Windows' own Screen Saver Settings dialog.</summary>
internal static class WindowsDesktop
{
    private const uint SpiSetScreenSaveTimeout = 0x000F;
    private const uint SpiSetScreenSaveActive = 0x0011;
    private const uint SpifUpdateIniFileAndSendChange = 0x0001 | 0x0002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, IntPtr vparam, uint winIni);

    /// <summary>Best effort: Windows re-reads the values from the registry. Signing out and in also does it.</summary>
    public static void ApplyScreenSaverSettings(int timeoutSeconds)
    {
        try
        {
            bool a = SystemParametersInfo(SpiSetScreenSaveTimeout, (uint)timeoutSeconds, IntPtr.Zero, SpifUpdateIniFileAndSendChange);
            bool b = SystemParametersInfo(SpiSetScreenSaveActive, 1, IntPtr.Zero, SpifUpdateIniFileAndSendChange);
            AppLog.Info($"SystemParametersInfo: timeout {(a ? "ok" : "failed " + Marshal.GetLastWin32Error())}, active {(b ? "ok" : "failed " + Marshal.GetLastWin32Error())}");
            Process.Start(new ProcessStartInfo("rundll32.exe", "user32.dll,UpdatePerUserSystemParameters") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or DllNotFoundException)
        {
            AppLog.Error("Telling Windows about the screen saver change failed", ex);
        }
    }

    public static void OpenScreenSaverDialog()
    {
        try
        {
            Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,Control_RunDLL desk.cpl,,1") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLog.Error("Could not open the Screen Saver Settings dialog", ex);
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:lockscreen") { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex2) when (ex2 is Win32Exception or InvalidOperationException)
            {
                AppLog.Error("Could not open Windows Settings either", ex2);
            }
        }
    }
}
