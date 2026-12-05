using System.Windows.Threading;
using Drift.Widgets;

namespace Drift.Dynamic;

/// <summary>What Focus Mode does, saved with the Island's settings.</summary>
internal sealed class FocusModeSettings
{
    public const int MinMinutes = 1, MaxMinutes = 240, DefaultMinutes = 25;
    public const double MinAmbient = 0.1, MaxAmbient = 0.8, DefaultAmbient = 0.35;

    /// <summary>Length of the focus session (and of the timer widget on screen).</summary>
    public int Minutes { get; set; } = DefaultMinutes;

    /// <summary>The widget layout shown while focusing: the id of one of the layouts in Widget Studio, or empty for the built-in one (a clock and the timer).</summary>
    public string LayoutId { get; set; } = "";

    /// <summary>Add a focus timer when the chosen layout has none.</summary>
    public bool AddTimer { get; set; } = true;

    public bool HideIsland { get; set; } = true;

    /// <summary>Ambient visuals: keep the edge glow and the floating visualizer on (dimmed) instead of hiding them.</summary>
    public bool KeepAmbient { get; set; }

    /// <summary>How strong the ambient visuals are while focusing (a share of their normal opacity).</summary>
    public double AmbientOpacity { get; set; } = DefaultAmbient;

    /// <summary>Leave Focus Mode by itself when the timer runs out.</summary>
    public bool EndWhenTimerEnds { get; set; } = true;

    public void Normalize()
    {
        Minutes = Math.Clamp(Minutes, MinMinutes, MaxMinutes);
        AmbientOpacity = double.IsNaN(AmbientOpacity) || double.IsInfinity(AmbientOpacity) ? DefaultAmbient : Math.Clamp(AmbientOpacity, MinAmbient, MaxAmbient);
        LayoutId ??= "";
    }
}

/// <summary>
/// One-click distraction-free mode. While it is on: only the chosen widgets (a layout from Widget Studio, or a clock and a focus timer) are shown on the
/// desktop, the Island is hidden and gets no popups, and the visual effects are hidden or kept dimmed as chosen. The timer runs; the mode ends by itself
/// when it does (unless switched off) or when the user ends it. Nothing the user saved is changed: the widgets are shown from a copy, and everything
/// comes back when the mode ends.
/// </summary>
internal sealed class FocusMode
{
    private readonly Func<IslandSettings> _island;
    private readonly Func<WidgetSettings> _widgets;
    private readonly Func<WidgetSettings, IReadOnlyList<IDisposable>> _show;
    private readonly Func<DateTime> _utcNow;
    private readonly Action _effectsChanged;
    private IReadOnlyList<IDisposable> _surfaces = Array.Empty<IDisposable>();
    private DispatcherTimer? _timer;

    public FocusMode(Func<IslandSettings> island, Func<WidgetSettings> widgets, Func<WidgetSettings, IReadOnlyList<IDisposable>> show, Func<DateTime>? utcNow = null, Action? effectsChanged = null)
    {
        _island = island;
        _widgets = widgets;
        _show = show;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _effectsChanged = effectsChanged ?? (() => { });
    }

    private static readonly Lazy<FocusMode> SharedLazy = new(() => new FocusMode(
        () => DesktopIslandController.Shared.Settings,
        WidgetStore.Load,
        ShowOnDesktop,
        effectsChanged: () => Audio.VisualizerModes.Shared.EffectsChanged()));

    public static FocusMode Shared => SharedLazy.Value;

    public bool Active { get; private set; }

    public DateTime? StartedUtc { get; private set; }

    public DateTime? EndsUtc { get; private set; }

    /// <summary>Raised when the mode starts or ends (the tray tick and the Studio button follow it).</summary>
    public event Action? Changed;

    /// <summary>Raised once when the mode ended because its time was up.</summary>
    public event Action? Finished;

    private FocusModeSettings Config => _island().Focus;

    public bool HidesIsland => Active && Config.HideIsland;

    public bool KeepsAmbient => Active && Config.KeepAmbient;

    /// <summary>What the edge glow and the floating visualizer's opacity are multiplied by: 1 normally, the ambient strength while focusing with ambient visuals.</summary>
    public double AmbientScale => KeepsAmbient ? Config.AmbientOpacity : 1.0;

    public TimeSpan Remaining => Active && EndsUtc is { } e ? TimeSpan.FromTicks(Math.Max(0, (e - _utcNow()).Ticks)) : TimeSpan.Zero;

    public void Toggle()
    {
        if (Active) Stop();
        else Start();
    }

    public void Start()
    {
        if (Active) return;
        FocusModeSettings cfg = Config;
        cfg.Normalize();
        DateTime now = _utcNow();
        try
        {
            _surfaces = _show(BuildWidgets(_widgets(), cfg, now));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            AppLog.Error("Focus Mode: could not show the widgets", ex);
            _surfaces = Array.Empty<IDisposable>(); // the rest of the mode still works
        }

        StartedUtc = now;
        EndsUtc = now.AddMinutes(cfg.Minutes);
        Active = true;
        AppLog.Info($"Focus Mode: on for {cfg.Minutes} minute(s).");
        _effectsChanged();
        Changed?.Invoke();
    }

    public void Stop() => End(finished: false);

    /// <summary>The user changed a Focus Mode setting while it is on: the effects follow at once (ambient on or off, how strong).</summary>
    public void SettingsEdited()
    {
        if (Active) _effectsChanged();
    }

    /// <summary>Called about once a second while the app runs (the tests call it instead of waiting). Ends the mode when its time is up.</summary>
    public void Tick()
    {
        if (!Active || !Config.EndWhenTimerEnds || EndsUtc is not { } ends) return;
        if (_utcNow() >= ends) End(finished: true);
    }

    private void End(bool finished)
    {
        if (!Active) return;
        Active = false;
        StartedUtc = null;
        EndsUtc = null;
        foreach (IDisposable s in _surfaces)
        {
            try { s.Dispose(); } catch (Exception ex) when (ex is InvalidOperationException) { AppLog.Error("Focus Mode: closing a widget window failed", ex); }
        }

        _surfaces = Array.Empty<IDisposable>();
        AppLog.Info(finished ? "Focus Mode: the time is up." : "Focus Mode: off.");
        _effectsChanged();
        Changed?.Invoke();
        if (finished) Finished?.Invoke();
    }

    /// <summary>Starts the once-a-second tick (on the screen thread). Safe to call twice.</summary>
    public void StartTimer()
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
        Stop();
    }

    /// <summary>
    /// The widgets to show while focusing, as a copy: the saved layout is never touched, so a timer started here does not change the one in Widget Studio.
    /// The layout is the chosen one (or a clock and a timer); a focus timer of the chosen length is added when it has none, and every focus timer starts now.
    /// </summary>
    internal static WidgetSettings BuildWidgets(WidgetSettings saved, FocusModeSettings cfg, DateTime nowUtc)
    {
        WidgetLayout? chosen = string.IsNullOrEmpty(cfg.LayoutId) ? null : saved.Layouts.FirstOrDefault(l => l.Id == cfg.LayoutId);
        WidgetLayout layout = chosen?.Clone() ?? DefaultLayout();
        List<WidgetConfig> widgets = layout.Widgets.Where(w => w.Visible).ToList();
        if (cfg.AddTimer && widgets.All(w => w.Kind != WidgetKind.FocusTimer)) widgets.Add(TimerWidget(chosen is null));
        foreach (WidgetConfig w in widgets.Where(w => w.Kind == WidgetKind.FocusTimer))
        {
            w.FocusMinutes = cfg.Minutes;
            TimerMath.Reset(w);
            TimerMath.Start(w, nowUtc);
        }

        layout.Widgets = widgets;
        return new WidgetSettings { CleanMode = false, Layouts = { layout }, ActiveLayoutId = layout.Id };
    }

    private static WidgetLayout DefaultLayout()
    {
        WidgetConfig clock = ClockStyles.Create(WidgetKind.Clock, ClockStyle.LargeTypography);
        clock.Alignment = WidgetAlign.Center;
        clock.SetRect(new RectF(0.30, 0.28, 0.40, 0.18));
        clock.ZIndex = 1;
        return new WidgetLayout { Name = "Focus", Widgets = { clock } };
    }

    private static WidgetConfig TimerWidget(bool centred)
    {
        WidgetConfig t = ClockStyles.Create(WidgetKind.FocusTimer, ClockStyle.Digital);
        t.ZIndex = 2;
        if (centred)
        {
            t.Alignment = WidgetAlign.Center;
            t.SetRect(new RectF(0.40, 0.48, 0.20, 0.26));
        }

        return t;
    }

    private static IReadOnlyList<IDisposable> ShowOnDesktop(WidgetSettings settings)
    {
        IReadOnlyList<WidgetOverlayWindow> windows = WidgetOverlays.Show(settings, MonitorHelper.GetMonitors());
        return windows.Select(w => (IDisposable)new CloseOnDispose(w)).ToList();
    }

    private sealed class CloseOnDispose : IDisposable
    {
        private readonly WidgetOverlayWindow _window;

        public CloseOnDispose(WidgetOverlayWindow window) => _window = window;

        public void Dispose() => _window.Close();
    }
}
