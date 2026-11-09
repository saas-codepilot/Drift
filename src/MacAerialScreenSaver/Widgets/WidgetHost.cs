using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MacAerialScreenSaver.Widgets;

/// <summary>
/// A canvas that shows a list of widgets. Positions are screen fractions turned into pixels using the monitor size it is given,
/// so one layout fits any resolution. It owns a single timer (once per second) that updates the clocks; it has no connection to video.
/// </summary>
internal sealed class WidgetHost : Canvas
{
    private readonly Dictionary<string, WidgetVisual> _visuals = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IReadOnlyList<WidgetConfig> _widgets = Array.Empty<WidgetConfig>();
    private double _screenW = 1920;
    private double _screenH = 1080;
    private double _offsetX;
    private double _offsetY;

    /// <summary>When true the host has no timer of its own and its owner calls <see cref="TickNow"/> (the gallery shares one timer between many cards).</summary>
    public bool ManualTicks { get; set; }

    /// <summary>Updates every widget for the current time.</summary>
    public void TickNow() => Tick();

    public WidgetHost()
    {
        ClipToBounds = false;
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            Tick();
            if (!ManualTicks) _timer.Start();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>The widgets drawn right now, in layer order (back to front).</summary>
    public IReadOnlyList<WidgetConfig> Widgets => _widgets;

    /// <summary>Shows the given widgets for a screen of the given size (in device-independent pixels). <paramref name="offsetX"/> and <paramref name="offsetY"/> move the origin when this canvas covers only part of the screen.</summary>
    public void Show(IReadOnlyList<WidgetConfig> widgets, double screenWidth, double screenHeight, double offsetX = 0, double offsetY = 0)
    {
        _widgets = widgets;
        _screenW = Math.Max(1, screenWidth);
        _screenH = Math.Max(1, screenHeight);
        _offsetX = offsetX;
        _offsetY = offsetY;
        Rebuild();
    }

    /// <summary>Redraws every widget from its config (after a setting changed).</summary>
    public void Rebuild()
    {
        Children.Clear();
        _visuals.Clear();
        double scale = _screenH / 1080.0;
        foreach (WidgetConfig w in _widgets)
        {
            var visual = new WidgetVisual(w, scale);
            _visuals[w.Id] = visual;
            Place(visual.Element, w);
            Children.Add(visual.Element);
            visual.Update(DateTime.Now);
        }
    }

    /// <summary>Moves and resizes one widget without redrawing it (used while dragging).</summary>
    public void Reposition(WidgetConfig w)
    {
        if (_visuals.TryGetValue(w.Id, out WidgetVisual? v)) Place(v.Element, w);
    }

    public FrameworkElement? ElementOf(string id) => _visuals.TryGetValue(id, out WidgetVisual? v) ? v.Element : null;

    private void Place(FrameworkElement e, WidgetConfig w)
    {
        SetLeft(e, w.X * _screenW - _offsetX);
        SetTop(e, w.Y * _screenH - _offsetY);
        e.Width = Math.Max(1, w.W * _screenW);
        e.Height = Math.Max(1, w.H * _screenH);
    }

    private void Tick()
    {
        DateTime now = DateTime.Now;
        foreach (WidgetVisual v in _visuals.Values) v.Update(now);
    }
}
