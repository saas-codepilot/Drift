using System.Runtime.InteropServices;

namespace Drift.Dynamic;

/// <summary>Names and defaults of the play / pause shortcut.</summary>
internal static class PlayPauseShortcuts
{
    public const string DefaultText = "Ctrl+Alt+P";

    public static ShortcutSpec Default => new(ShortcutMods.Ctrl | ShortcutMods.Alt, 'P');
}

/// <summary>
/// A global shortcut that plays or pauses the music the Island is showing, from any program. It acts on the same song as the Island (the source chosen in
/// Dynamic Studio, else what is playing) and does exactly what the Island's play / pause button does. It is registered by the tray process, so it works
/// with Desktop Mode on or off and during the screen saver. It never fakes a result: when the app refuses, it says so in the log and does nothing else.
/// </summary>
internal static class PlayPauseShortcut
{
    private static ShortcutManager? s_tray;
    private static bool s_trayStarted;

    /// <summary>What happened the last time the shortcut was registered (shown in Dynamic Studio).</summary>
    public static ShortcutResult LastResult { get; private set; } = new(true, "");

    public static ShortcutSpec SpecOf(IslandSettings settings) => ShortcutSpec.Parse(settings.PlayPauseShortcut) ?? PlayPauseShortcuts.Default;

    /// <summary>Called by the tray process at start-up and again when the shortcut or its switch changes.</summary>
    public static ShortcutResult StartInTray(IslandSettings settings)
    {
        s_trayStarted = true;
        StopTray();
        if (!settings.PlayPauseShortcutEnabled) return LastResult = new ShortcutResult(true, "The play / pause shortcut is switched off.");
        try
        {
            var manager = new ShortcutManager(new Win32Hotkeys(), "plays and pauses the music");
            manager.Pressed += () => _ = PressAsync(settings, MediaSessionService.Shared);
            s_tray = manager;
            ShortcutResult result = Conflict(settings, SpecOf(settings)) ?? manager.Register(SpecOf(settings));
            if (!result.Ok) AppLog.Info("Play / pause shortcut: " + result.Message);
            return LastResult = result;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            AppLog.Error("Play / pause shortcut: could not start", ex);
            return LastResult = new ShortcutResult(false, "The play / pause shortcut could not be started on this PC.");
        }
    }

    public static void StopTray()
    {
        s_tray?.Dispose();
        s_tray = null;
    }

    /// <summary>Changes the saved shortcut. When it is running, Windows must accept it first, so a conflict is reported instead of saved.</summary>
    public static ShortcutResult Change(IslandSettings settings, ShortcutSpec spec)
    {
        string? invalid = spec.Validate();
        if (invalid is not null) return new ShortcutResult(false, invalid);
        ShortcutResult? clash = Conflict(settings, spec);
        if (clash is not null) return clash;
        if (s_trayStarted && settings.PlayPauseShortcutEnabled)
        {
            ShortcutResult result = s_tray is not null ? s_tray.Register(spec) : new ShortcutResult(false, "The shortcut is not running.");
            if (!result.Ok) return LastResult = result;
            LastResult = result;
        }

        settings.PlayPauseShortcut = spec.ToString();
        IslandStore.Save(settings);
        return s_trayStarted ? LastResult : new ShortcutResult(true, $"Saved {spec}. It starts working when Drift runs in the tray.");
    }

    public static ShortcutResult SetEnabled(IslandSettings settings, bool enabled)
    {
        settings.PlayPauseShortcutEnabled = enabled;
        IslandStore.Save(settings);
        return s_trayStarted ? StartInTray(settings) : new ShortcutResult(true, enabled ? "The play / pause shortcut is on." : "The play / pause shortcut is switched off.");
    }

    /// <summary>The two Drift shortcuts must differ: Windows would give the key to only one of them.</summary>
    private static ShortcutResult? Conflict(IslandSettings settings, ShortcutSpec spec) =>
        settings.ToggleShortcutEnabled && IslandShortcut.SpecOf(settings) == spec
            ? new ShortcutResult(false, $"{spec} is already the shortcut that shows and hides the Island. Pick a different one.")
            : null;

    /// <summary>
    /// The press itself: picks the song the Island shows and sends it play / pause, like the Island's own button. Returns what happened so tests and the
    /// log are honest about it; nothing is sent when no player is open.
    /// </summary>
    internal static async Task<CommandResult> PressAsync(IslandSettings settings, MediaSessionService service)
    {
        try
        {
            IReadOnlyList<MediaSessionInfo> sessions = service.Poll(DateTime.UtcNow);
            if (sessions.Count == 0)
            {
                await service.RefreshAsync().ConfigureAwait(false); // the first press after start-up: the list may not have been read yet
                sessions = service.Poll(DateTime.UtcNow);
            }

            MediaSessionInfo? selected = SourceChooser.Pick(sessions, settings.PreferredSourceId);
            if (selected is null)
            {
                AppLog.Info("Play / pause shortcut: no music player is open, so there is nothing to play or pause.");
                return CommandResult.SessionGone;
            }

            CommandResult result = await service.SendAsync(selected, MediaCommand.PlayPause).ConfigureAwait(false);
            if (result != CommandResult.Sent) AppLog.Info($"Play / pause shortcut: {selected.Source} did not accept it ({result}).");
            return result;
        }
        catch (Exception ex)
        {
            AppLog.Error("Play / pause shortcut: the press failed", ex);
            return CommandResult.Failed;
        }
    }
}
