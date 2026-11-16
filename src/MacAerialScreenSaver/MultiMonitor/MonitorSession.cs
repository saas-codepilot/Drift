using System.Windows;
using MacAerialScreenSaver.Library;
using MacAerialScreenSaver.Playback;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.MultiMonitor;

/// <summary>
/// Owns the screen saver windows while the saver runs. <see cref="Apply"/> shows the windows for the monitors connected now:
/// the first call opens them, later calls (after a monitor was plugged in, unplugged or changed) keep, move, add and close only what changed.
/// One monitor's window failing never stops the others.
/// </summary>
internal sealed class MonitorSession
{
    private readonly SaverSettings _settings;
    private readonly PlaylistResult _playlist;
    private readonly string? _noVideoMessage;
    private readonly PlayHistory _history;
    private readonly bool _safeMode;
    private readonly SharedPlayback? _shared;
    private readonly Dictionary<string, (ScreenSaverWindow Window, Rect Bounds)> _windows = new(StringComparer.OrdinalIgnoreCase);
    private List<WidgetOverlayWindow> _overlays = new();
    private MacAerialScreenSaver.Dynamic.IslandWindow? _island;
    private string _lastPlanText = "";

    public MonitorSession(SaverSettings settings, PlaylistResult playlist, string? noVideoMessage, PlayHistory history, bool safeMode)
    {
        _settings = settings;
        _playlist = playlist;
        _noVideoMessage = noVideoMessage;
        _history = history;
        _safeMode = safeMode;
        _shared = settings.SharedShuffle ? new SharedPlayback() : null;
    }

    /// <summary>How many saver windows are open.</summary>
    public int WindowCount => _windows.Count;

    /// <summary>Opens or updates the windows for these monitors. Returns the plan that was applied.</summary>
    public MonitorPlan Apply(IReadOnlyList<MonitorInfo> monitors)
    {
        MonitorPlan plan = MonitorPlan.Build(monitors, _settings);
        if (plan.PanoramaNote is not null) AppLog.Info("Monitors: " + plan.PanoramaNote);

        IReadOnlyList<SlotChange> changes = DisplayRecovery.Diff(_windows.Select(kv => new WindowSlot(kv.Key, kv.Value.Bounds)).ToList(), plan);
        bool first = _windows.Count == 0 && _lastPlanText.Length == 0;
        string planText = string.Join("; ", plan.Windows.Select(w => $"{w.Id} {w.Bounds.Width:0}x{w.Bounds.Height:0}@{w.Bounds.X:0},{w.Bounds.Y:0}"));
        if (!first && !DisplayRecovery.HasChanges(changes) && planText == _lastPlanText) return plan;
        _lastPlanText = planText;

        AppLog.Info($"Monitors: {monitors.Count} connected, mode '{MonitorModes.Normalize(_settings.MonitorMode, _settings.AllMonitors)}', {plan.Windows.Count} window(s)" + (first ? "." : ": " + string.Join(", ", changes.Where(c => c.Action != SlotAction.Keep).Select(c => c.Action + " " + c.Id)) + "."));

        foreach (SlotChange change in changes.Where(c => c.Action == SlotAction.Remove)) Retire(change.Id);
        foreach (SlotChange change in changes)
        {
            try
            {
                switch (change.Action)
                {
                    case SlotAction.Move when _windows.TryGetValue(change.Id, out var existing) && change.Planned is not null:
                        existing.Window.MoveTo(change.Planned.Bounds);
                        _windows[change.Id] = (existing.Window, change.Planned.Bounds);
                        break;
                    case SlotAction.Add when change.Planned is not null:
                        Open(change.Planned);
                        break;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error($"Monitors: could not {change.Action.ToString().ToLowerInvariant()} the window '{change.Id}'; the other monitors carry on", ex);
            }
        }

        RebuildOverlays(monitors);
        return plan;
    }

    private void Retire(string id)
    {
        if (!_windows.Remove(id, out var slot)) return;
        _shared?.Remove(id);
        try
        {
            slot.Window.Retiring = true;
            slot.Window.Close();
        }
        catch (Exception ex)
        {
            AppLog.Error($"Monitors: error while closing the window '{id}'", ex);
        }
    }

    private void Open(PlannedWindow p)
    {
        if (_windows.ContainsKey(p.Id)) return; // never a second window for the same thing

        PlaylistController? controller = null;
        string? message = null;
        if (p.PlaysVideo)
        {
            IReadOnlyList<PlaylistEntry> entries = p.VideoIds.Count == 0
                ? _playlist.Entries
                : _playlist.Entries.Where(e => p.VideoIds.Contains(e.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            if (entries.Count > 0)
            {
                controller = new PlaylistController(entries, _settings.PlayOrder, null, _history);
                if (_shared is not null)
                {
                    string id = p.Id;
                    controller.IsFreeElsewhere = videoId => _shared.IsFree(id, videoId);
                    controller.OnPlaying = videoId => _shared.Set(id, videoId);
                }
            }
            else
            {
                message = _playlist.Entries.Count == 0 ? _noVideoMessage : "None of the videos chosen for this monitor can be played. Check the Monitors tab.";
            }
        }

        ScreenSaverWindow window;
        try
        {
            window = new ScreenSaverWindow(p.Bounds, _settings, controller, message, p.Audio) { History = _history, ForceFallback = _safeMode };
            window.Show();
        }
        catch (Exception ex)
        {
            // A monitor must never be left showing the desktop: fall back to a plain black window that still ends the saver on input.
            AppLog.Error($"Monitors: the video window for '{p.Id}' failed; showing a black window there", ex);
            window = new ScreenSaverWindow(p.Bounds, _settings, null, null, false);
            window.Show();
        }

        _windows[p.Id] = (window, p.Bounds);
    }

    private void RebuildOverlays(IReadOnlyList<MonitorInfo> monitors)
    {
        foreach (WidgetOverlayWindow o in _overlays)
        {
            try
            {
                o.Close();
            }
            catch (Exception ex)
            {
                AppLog.Error("Monitors: could not close a widget overlay", ex);
            }
        }

        _overlays = WidgetOverlays.Show(WidgetStore.Load(), monitors).ToList();

        try
        {
            _island?.Close();
        }
        catch (Exception ex)
        {
            AppLog.Error("Monitors: could not close the Dynamic Island", ex);
        }

        _island = MacAerialScreenSaver.Dynamic.IslandHost.Show(monitors);
        if (_overlays.Count == 0 && _island is null) return;

        // Activating a video window can bring it above the overlays, so put them back on top shortly after (re)start.
        var raise = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int raises = 0;
        raise.Tick += (_, _) =>
        {
            foreach (WidgetOverlayWindow o in _overlays) o.RaiseToTop();
            _island?.RaiseToTop();
            if (++raises >= 5) raise.Stop();
        };
        raise.Start();
        foreach (WidgetOverlayWindow o in _overlays) o.RaiseToTop();
        _island?.RaiseToTop();
    }

    /// <summary>Lets keyboard input reach one of the windows (the one with sound, otherwise any).</summary>
    public void ActivateOne()
    {
        (ScreenSaverWindow Window, Rect Bounds) pick = _windows.FirstOrDefault(kv => kv.Key.EndsWith(":audio", StringComparison.OrdinalIgnoreCase)).Value;
        ScreenSaverWindow? w = pick.Window ?? _windows.Values.Select(v => v.Window).FirstOrDefault();
        w?.Activate();
    }
}
