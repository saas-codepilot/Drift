using System.Runtime.InteropServices;

namespace Drift;

/// <summary>
/// "Ask for my Windows PIN or password when the screen saver ends." When the person ends the screen saver (a key, a click, the wheel, a touch, or a real
/// mouse movement when that is switched on), Windows' own lock is requested, the same as pressing Win+L, so Windows asks for whatever sign-in the PC uses
/// (PIN, password, fingerprint, face). The lock is requested while the screen saver still covers the screen, so the desktop never shows in between.
/// It is never requested when the saver ends for another reason (the PC is locking, signing out or going to sleep, the sleep timer, a display change),
/// nor for a test run from the Settings window.
/// </summary>
internal static class SaverLock
{
    /// <summary>The one rule: the setting is on, a person ended the saver, and it is a real run (not a test from the Settings window).</summary>
    public static bool ShouldLock(bool lockWhenEnds, bool endedByUser, bool manualTest) => lockWhenEnds && endedByUser && !manualTest;

    /// <summary>The action to run when a person ends the saver, or null when nothing should happen (the setting is off, or this is a test run).</summary>
    public static Action? HookFor(SaverSettings settings, bool manualTest, Func<string?>? request = null, Action<string>? log = null)
    {
        if (!ShouldLock(settings.LockWhenSaverEnds, endedByUser: true, manualTest)) return null;
        Func<string?> ask = request ?? (() => Request());
        Action<string> write = log ?? (message => AppLog.Info(message));
        return () =>
        {
            string? problem = ask();
            write(problem is null ? "The screen saver was ended: Windows was asked to lock the PC (your PIN or password is needed)." : "Locking the PC after the screen saver did not work: " + problem);
        };
    }

    /// <summary>Asks Windows to lock the session (LockWorkStation). Returns null when Windows accepted, or the reason it did not.</summary>
    public static string? Request(Func<bool>? lockNative = null)
    {
        try
        {
            bool ok = (lockNative ?? LockWorkStation)();
            return ok ? null : "Windows did not accept the lock request.";
        }
        catch (Exception ex)
        {
            return "The lock request failed: " + ex.Message;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();
}
