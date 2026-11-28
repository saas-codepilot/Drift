using System.Runtime.InteropServices;

namespace Drift;

/// <summary>The one declaration of Win32 SetWindowPos and its flags, shared by the screen saver, Island, widget and visualizer windows.</summary>
internal static class NativeWindowPos
{
    public static readonly IntPtr HwndTopmost = new(-1);
    public const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010, SwpShowWindow = 0x0040, SwpHideWindow = 0x0080;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
