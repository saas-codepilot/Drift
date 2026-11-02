using System.Runtime.InteropServices;

namespace MacAerialScreenSaver;

/// <summary>Gives the process an explicit Windows identity so the taskbar, Alt+Tab and pinned shortcuts group under "AeroScape".</summary>
internal static class AppIdentity
{
    public const string AppUserModelId = "AeroScape.App";

    public static void Apply()
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            AppLog.Error("Could not set the application identity", ex);
        }
    }

    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);
}
