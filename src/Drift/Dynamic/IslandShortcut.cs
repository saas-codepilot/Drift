using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Drift.Dynamic;

/// <summary>The modifier keys of a shortcut. The values are the ones Windows' RegisterHotKey uses.</summary>
[Flags]
internal enum ShortcutMods { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// <summary>A keyboard shortcut such as "Ctrl+Alt+Space": some modifiers and one key. Saved as that text.</summary>
internal sealed record ShortcutSpec(ShortcutMods Mods, int VirtualKey)
{
    public const string DefaultText = "Ctrl+Alt+Space";

    public static ShortcutSpec Default => new(ShortcutMods.Ctrl | ShortcutMods.Alt, 0x20);

    private static readonly Dictionary<string, int> NameToKey = BuildKeys();
    private static readonly Dictionary<int, string> KeyToName = NameToKey.ToDictionary(kv => kv.Value, kv => kv.Key);

    private static Dictionary<string, int> BuildKeys()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Space"] = 0x20, ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Backspace"] = 0x08, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
            ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        };
        for (char c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c;
        for (char c = '0'; c <= '9'; c++) d[c.ToString()] = c;
        for (int n = 1; n <= 24; n++) d["F" + n] = 0x70 + n - 1;
        return d;
    }

    /// <summary>The text form, always in the order Ctrl, Alt, Shift, Win, key.</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if ((Mods & ShortcutMods.Ctrl) != 0) parts.Add("Ctrl");
        if ((Mods & ShortcutMods.Alt) != 0) parts.Add("Alt");
        if ((Mods & ShortcutMods.Shift) != 0) parts.Add("Shift");
        if ((Mods & ShortcutMods.Win) != 0) parts.Add("Win");
        parts.Add(KeyToName.TryGetValue(VirtualKey, out string? name) ? name : "Key" + VirtualKey);
        return string.Join("+", parts);
    }

    /// <summary>Reads "Ctrl+Alt+Space" (any order, any case). Null when the text is not a shortcut.</summary>
    public static ShortcutSpec? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        ShortcutMods mods = ShortcutMods.None;
        int key = 0;
        foreach (string raw in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0) return null;
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ShortcutMods.Ctrl; break;
                case "alt": mods |= ShortcutMods.Alt; break;
                case "shift": mods |= ShortcutMods.Shift; break;
                case "win" or "windows": mods |= ShortcutMods.Win; break;
                default:
                    if (key != 0 || !NameToKey.TryGetValue(raw, out int vk)) return null;
                    key = vk;
                    break;
            }
        }

        return key == 0 ? null : new ShortcutSpec(mods, key);
    }

    /// <summary>Null when the shortcut can be used; otherwise a sentence that says what is wrong.</summary>
    public string? Validate()
    {
        if (!KeyToName.ContainsKey(VirtualKey)) return "That key cannot be used in a shortcut.";
        if ((Mods & (ShortcutMods.Ctrl | ShortcutMods.Alt | ShortcutMods.Win)) == 0) return "Include Ctrl, Alt or the Windows key, so normal typing is not affected.";
        if (VirtualKey == 0x2E && (Mods & ShortcutMods.Ctrl) != 0 && (Mods & ShortcutMods.Alt) != 0) return "Windows reserves Ctrl+Alt+Delete.";
        return null;
    }

    /// <summary>Builds a shortcut from a key press in a WPF window. Null while only modifier keys are down.</summary>
    public static ShortcutSpec? FromKey(Key key, ModifierKeys modifiers)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin
            or Key.System or Key.None or Key.DeadCharProcessed or Key.ImeProcessed) return null;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return null;
        ShortcutMods mods = ShortcutMods.None;
        if ((modifiers & ModifierKeys.Control) != 0) mods |= ShortcutMods.Ctrl;
        if ((modifiers & ModifierKeys.Alt) != 0) mods |= ShortcutMods.Alt;
        if ((modifiers & ModifierKeys.Shift) != 0) mods |= ShortcutMods.Shift;
        if ((modifiers & ModifierKeys.Windows) != 0) mods |= ShortcutMods.Win;
        return new ShortcutSpec(mods, vk);
    }
}

internal sealed record ShortcutResult(bool Ok, string Message);

/// <summary>The part that talks to Windows. A fake replaces it in tests.</summary>
internal interface IHotkeyNative : IDisposable
{
    bool Register(int id, ShortcutMods mods, int virtualKey, out int error);

    void Unregister(int id);

    event Action<int>? Pressed;
}

/// <summary>
/// Windows' RegisterHotKey on a hidden message-only window. Such a window is never shown and never activated, so pressing the shortcut
/// cannot take the keyboard focus from the application being used. Windows consumes the key combination, so the focused application does not see it either.
/// </summary>
internal sealed class Win32Hotkeys : IHotkeyNative
{
    private const int WmHotkey = 0x0312, ModNoRepeat = 0x4000;
    private readonly HwndSource _source;

    public Win32Hotkeys()
    {
        var parameters = new HwndSourceParameters("DriftShortcuts") { ParentWindow = new IntPtr(-3), WindowStyle = 0 }; // HWND_MESSAGE
        _source = new HwndSource(parameters);
        _source.AddHook(Hook);
    }

    public event Action<int>? Pressed;

    public IntPtr Handle => _source.Handle;

    public bool Register(int id, ShortcutMods mods, int virtualKey, out int error)
    {
        bool ok = RegisterHotKey(Handle, id, (uint)mods | ModNoRepeat, (uint)virtualKey);
        error = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    public void Unregister(int id) => UnregisterHotKey(Handle, id);

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey) return IntPtr.Zero;
        handled = true;
        Pressed?.Invoke(wParam.ToInt32());
        return IntPtr.Zero;
    }

    public void Dispose() => _source.Dispose();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}

/// <summary>Owns one global shortcut: registers it, replaces it, and says clearly why it could not.</summary>
internal sealed class ShortcutManager : IDisposable
{
    public const int HotkeyId = 0xAE01;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private readonly IHotkeyNative _native;
    private readonly string _action;

    /// <param name="native">The part that talks to Windows.</param>
    /// <param name="action">What the shortcut does, for the message after it is registered ("shows and hides the Island").</param>
    public ShortcutManager(IHotkeyNative native, string action = "shows and hides the Island")
    {
        _native = native;
        _action = action;
        _native.Pressed += id =>
        {
            if (id == HotkeyId) Pressed?.Invoke();
        };
    }

    /// <summary>The shortcut Windows is holding for us right now, or null.</summary>
    public ShortcutSpec? Active { get; private set; }

    public event Action? Pressed;

    /// <summary>Registers the shortcut. If it cannot be (another program has it), the previous shortcut stays in place and the message says why.</summary>
    public ShortcutResult Register(ShortcutSpec spec)
    {
        string? invalid = spec.Validate();
        if (invalid is not null) return new ShortcutResult(false, invalid);

        ShortcutSpec? previous = Active;
        if (previous is not null)
        {
            _native.Unregister(HotkeyId);
            Active = null;
        }

        if (_native.Register(HotkeyId, spec.Mods, spec.VirtualKey, out int error))
        {
            Active = spec;
            return new ShortcutResult(true, $"{spec} {_action}.");
        }

        if (previous is not null && _native.Register(HotkeyId, previous.Mods, previous.VirtualKey, out _)) Active = previous;
        string why = error == ErrorHotkeyAlreadyRegistered
            ? $"{spec} is already used by another program. Pick a different shortcut."
            : $"Windows would not register {spec} (error {error}). Pick a different shortcut.";
        return new ShortcutResult(false, why);
    }

    public void Unregister()
    {
        if (Active is null) return;
        _native.Unregister(HotkeyId);
        Active = null;
    }

    public void Dispose()
    {
        Unregister();
        _native.Dispose();
    }
}

/// <summary>A named Windows event that lets the tray process tell a running screen saver process to toggle its Island (the shortcut is only registered once per PC).</summary>
internal static class IslandSignal
{
    public const string DefaultName = @"Local\Drift.IslandToggle";

    public static void Raise(string name = DefaultName)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? handle)) return;
            using (handle) handle.Set();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // Nobody is listening or we may not open it: there is nothing to toggle.
        }
    }

    /// <summary>Calls <paramref name="onSignal"/> (on a pool thread) every time <see cref="Raise"/> is called. Dispose to stop.</summary>
    public static IDisposable? Listen(Action onSignal, string name = DefaultName)
    {
        try
        {
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name);
            RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(ev, (_, _) => onSignal(), null, Timeout.Infinite, false);
            return new Listener(ev, registration);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            AppLog.Error("Island shortcut: could not listen for the tray's signal", ex);
            return null;
        }
    }

    private sealed class Listener : IDisposable
    {
        private readonly EventWaitHandle _event;
        private readonly RegisteredWaitHandle _registration;

        public Listener(EventWaitHandle ev, RegisteredWaitHandle registration)
        {
            _event = ev;
            _registration = registration;
        }

        public void Dispose()
        {
            _registration.Unregister(null);
            _event.Dispose();
        }
    }
}

/// <summary>
/// Puts the pieces together. The tray process registers the shortcut and toggles the Desktop Mode Island; while a screen saver is running it
/// forwards the press to that process instead. A screen saver that finds no tray registers the shortcut itself. Either way the shortcut only toggles the
/// Island: it never ends the saver and never touches playback.
/// </summary>
internal static class IslandShortcut
{
    private static ShortcutManager? s_tray, s_saver;
    private static bool s_trayStarted;
    private static IslandWindow? s_saverWindow;
    private static IDisposable? s_listener;

    /// <summary>What happened the last time the tray tried to register the shortcut (shown in Dynamic Studio).</summary>
    public static ShortcutResult LastResult { get; private set; } = new(true, "");

    public static ShortcutSpec SpecOf(IslandSettings settings) => ShortcutSpec.Parse(settings.ToggleShortcut) ?? ShortcutSpec.Default;

    /// <summary>Called once by the tray process, and again when the shortcut or its switch changes.</summary>
    public static ShortcutResult StartInTray(IslandSettings settings)
    {
        s_trayStarted = true;
        StopTray();
        if (!settings.ToggleShortcutEnabled) return LastResult = new ShortcutResult(true, "The shortcut is switched off.");
        try
        {
            var manager = new ShortcutManager(new Win32Hotkeys());
            manager.Pressed += OnTrayPressed;
            s_tray = manager;
            ShortcutResult result = manager.Register(SpecOf(settings));
            if (!result.Ok) AppLog.Info("Island shortcut: " + result.Message);
            return LastResult = result;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            AppLog.Error("Island shortcut: could not start", ex);
            return LastResult = new ShortcutResult(false, "The shortcut could not be started on this PC.");
        }
    }

    public static void StopTray()
    {
        s_tray?.Dispose();
        s_tray = null;
    }

    /// <summary>Changes the saved shortcut. When the tray owns it, Windows must accept it first, so a conflict is reported instead of saved.</summary>
    public static ShortcutResult Change(IslandSettings settings, ShortcutSpec spec)
    {
        string? invalid = spec.Validate();
        if (invalid is not null) return new ShortcutResult(false, invalid);
        if (settings.PlayPauseShortcutEnabled && PlayPauseShortcut.SpecOf(settings) == spec)
            return new ShortcutResult(false, $"{spec} is already the shortcut that plays and pauses the music. Pick a different one.");
        if (s_trayStarted && settings.ToggleShortcutEnabled)
        {
            ShortcutResult result = s_tray is not null ? s_tray.Register(spec) : new ShortcutResult(false, "The shortcut is not running.");
            if (!result.Ok) return LastResult = result;
            LastResult = result;
        }

        settings.ToggleShortcut = spec.ToString();
        IslandStore.Save(settings);
        return s_trayStarted ? LastResult : new ShortcutResult(true, $"Saved {spec}. It starts working when Drift runs in the tray.");
    }

    public static ShortcutResult SetEnabled(IslandSettings settings, bool enabled)
    {
        settings.ToggleShortcutEnabled = enabled;
        IslandStore.Save(settings);
        return s_trayStarted ? StartInTray(settings) : new ShortcutResult(true, enabled ? "The shortcut is on." : "The shortcut is switched off.");
    }

    private static void OnTrayPressed()
    {
        if (DesktopContext.ScreensaverRunning()) IslandSignal.Raise();
        else DesktopIslandController.Shared.ToggleFromHotkey();
    }

    /// <summary>Called by the screen saver once its Island exists. Keys that are part of the shortcut stop ending the saver.</summary>
    public static void StartInSaver(IslandSettings settings, IslandWindow window)
    {
        s_saverWindow = window;
        if (!settings.ToggleShortcutEnabled) return;
        ShortcutSpec spec = SpecOf(settings);
        InputRules.ExemptShortcutModifiers(spec.Mods);
        try
        {
            if (s_saver is null)
            {
                var manager = new ShortcutManager(new Win32Hotkeys());
                manager.Pressed += () => s_saverWindow?.ToggleForced();
                s_saver = manager;
                ShortcutResult result = manager.Register(spec);
                AppLog.Info("Island shortcut (screen saver): " + (result.Ok ? result.Message : result.Message + " The tray app, if it is running, passes the key on."));
            }

            s_listener ??= IslandSignal.Listen(() => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => s_saverWindow?.ToggleForced())));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            AppLog.Error("Island shortcut (screen saver): could not start", ex);
        }
    }
}
