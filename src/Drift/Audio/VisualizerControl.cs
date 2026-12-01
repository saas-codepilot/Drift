using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Drift.Audio;

/// <summary>
/// The picture itself: a lightweight element that asks the audio service to listen only while it is on screen, reads the newest numbers once per frame
/// and draws them. The frame rate is capped by the Fps setting (and lowered in power-saver mode), a minimised window is skipped, and nothing here waits
/// for audio: if there is none, the picture simply settles to rest.
/// </summary>
internal sealed class VisualizerControl : FrameworkElement
{
    private readonly bool _mini;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly VisualizerRenderer _renderer = new();
    private BandMapper _mapper;
    private IDisposable? _lease;
    private bool _active;
    private double _lastTick, _time;
    private Window? _window;

    private void OnWindowState(object? sender, EventArgs e) => Evaluate();

    public VisualizerControl(bool mini = false)
    {
        _mini = mini;
        _mapper = new BandMapper(BandCount(Settings));
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        Loaded += (_, _) => Evaluate();
        Unloaded += (_, _) => Evaluate();
        IsVisibleChanged += (_, _) => Evaluate();
    }

    /// <summary>The settings drawn from (the saved Audio Studio settings unless a test supplies its own).</summary>
    public VisualizerSettings Settings { get; set; } = AudioStudio.Shared.Settings.Visualizer;

    /// <summary>Where the newest numbers come from (the shared loopback analysis unless a test supplies its own).</summary>
    public Func<AudioFrame?> FrameSource { get; set; } = () => AudioStudio.Shared.Analysis.Latest;

    /// <summary>Whether this control asks the shared service to listen while it is visible.</summary>
    public bool AutoCapture { get; set; } = true;

    /// <summary>Artwork colours to use instead of the ones the Island last published (for the preview in a test).</summary>
    public (Color Start, Color End)? ArtworkOverride { get; set; }

    /// <summary>Draws this style instead of the saved one (the edge overlay always draws "edge"); everything else still comes from the saved settings.</summary>
    public string? StyleOverride { get; set; }

    /// <summary>A lower frame-rate cap for big, always-on surfaces (the edge overlay).</summary>
    public int? FpsCap { get; set; }

    /// <summary>How far the edge glow reaches into the picture (share of the shorter side); read on every frame so a slider changes it live.</summary>
    public Func<double> EdgeCoverage { get; set; } = () => EdgeModeSettings.DefaultCoverage;

    internal BandMapper Mapper => _mapper;

    private readonly EdgeEngine _edge = new();

    /// <summary>The motion of the edge picture (only used when this control draws the edge visualizer).</summary>
    internal EdgeEngine Edge => _edge;

    private bool DrawsEdge => (StyleOverride ?? Settings.Style) == "edge";

    public bool IsActive => _active;

    private int BandCount(VisualizerSettings s) => _mini ? 28 : BatteryState.LightModeFor(s) ? 32 : 64;

    private void Evaluate()
    {
        Window? window = Window.GetWindow(this);
        if (!ReferenceEquals(window, _window))
        {
            if (_window is not null) _window.StateChanged -= OnWindowState;
            _window = window;
            if (_window is not null) _window.StateChanged += OnWindowState;
        }

        // A minimised window draws nothing, so it must not keep the audio tap running either.
        bool want = IsLoaded && IsVisible && window is not { WindowState: WindowState.Minimized };
        if (want == _active) return;
        _active = want;
        if (want)
        {
            if (AutoCapture) _lease = AudioStudio.Shared.Analysis.Acquire();
            CompositionTarget.Rendering += OnRendering;
            _lastTick = _clock.Elapsed.TotalSeconds;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
            _lease?.Dispose();
            _lease = null;
            if (!IsLoaded && _window is not null)
            {
                _window.StateChanged -= OnWindowState;
                _window = null;
            }
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        int fps = BatteryState.LightModeFor(Settings) ? Math.Min(Settings.Fps, 20) : _mini ? Math.Min(Settings.Fps, 30) : Settings.Fps;
        if (FpsCap is { } cap) fps = Math.Min(fps, Math.Max(5, cap));
        if (now - _lastTick < 1.0 / fps - 0.002) return;
        if (Window.GetWindow(this) is { WindowState: WindowState.Minimized }) return;
        if (Advance(now - _lastTick)) InvalidateVisual();
        _lastTick = now;
    }

    private bool _restingFrameShown;

    /// <summary>
    /// Moves the picture on by <paramref name="dt"/> seconds and says whether it has to be drawn again. The edge picture draws nothing at all while it
    /// is at rest (no sound), so once one empty frame is on screen it is not drawn again until the sound comes back: a full-monitor see-through
    /// window that repaints 30 times a second for nothing costs real CPU and GPU time. The other styles move by themselves and always redraw.
    /// </summary>
    internal bool Advance(double dt)
    {
        Tick(dt);
        if (!DrawsEdge || !_edge.IsResting)
        {
            _restingFrameShown = false;
            return true;
        }

        if (_restingFrameShown) return false;
        _restingFrameShown = true; // draw this one empty frame, so the last picture does not stay behind
        return true;
    }

    /// <summary>Reads the newest audio numbers (one frame of animation). Public to the tests, which call it instead of waiting for the screen.</summary>
    internal void Tick(double dt)
    {
        int want = BandCount(Settings);
        if (want != _mapper.Count) _mapper = new BandMapper(want);
        _time += dt * Settings.Speed;
        _mapper.Update(FrameSource(), Settings, dt, Environment.TickCount64);
        if (DrawsEdge) _edge.Update(_mapper, Settings, dt); // with the real time step, so the attack and release do not depend on the frame rate
    }

    internal VisualizerPalette Palette()
    {
        Color? a = ArtworkOverride?.Start ?? AudioStudio.Shared.ArtworkStart;
        Color? b = ArtworkOverride?.End ?? AudioStudio.Shared.ArtworkEnd;
        return VisualizerPalette.Create(Settings, a, b);
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width,
        double.IsInfinity(availableSize.Height) ? (_mini ? 56 : 240) : availableSize.Height);

    protected override void OnRender(DrawingContext dc)
    {
        var size = new Size(ActualWidth, ActualHeight);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(size)); // keeps the area a stable size for layout
        _renderer.Draw(dc, size, _mapper, Settings, Palette(), _time, 1.0 / Math.Max(1, Settings.Fps), BatteryState.LightModeFor(Settings) || _mini, StyleOverride, EdgeCoverage(), DrawsEdge ? _edge : null);
    }

    /// <summary>For tests and previews: draws one frame to a bitmap without a window.</summary>
    internal System.Windows.Media.Imaging.BitmapSource Snapshot(int width, int height, double dt = 1.0 / 60)
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0B, 0x0D, 0x14)), null, new Rect(0, 0, width, height));
            _renderer.Draw(dc, new Size(width, height), _mapper, Settings, Palette(), _time, dt, BatteryState.LightModeFor(Settings) || _mini, StyleOverride, EdgeCoverage(), DrawsEdge ? _edge : null);
        }

        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }
}

/// <summary>The full-screen visualizer. Esc closes it; the arrow keys change the style; the picture uses the saved Audio Studio settings.</summary>
internal sealed class VisualizerWindow : Window
{
    private readonly VisualizerControl _viz = new();
    private readonly System.Windows.Controls.TextBlock _hint;
    private readonly System.Windows.Threading.DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(4) };

    public VisualizerWindow()
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        Title = "Drift visualizer";
        WindowStyle = WindowStyle.None;
        WindowState = WindowState.Maximized;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x05, 0x06, 0x0A));
        Cursor = System.Windows.Input.Cursors.Arrow;
        _hint = new System.Windows.Controls.TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), FontSize = 14, Margin = new Thickness(0, 0, 0, 28),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
        };
        var grid = new System.Windows.Controls.Grid();
        grid.Children.Add(_viz);
        grid.Children.Add(_hint);
        Content = grid;
        ShowHint();
        _hide.Tick += (_, _) =>
        {
            _hide.Stop();
            _hint.Visibility = Visibility.Collapsed;
            Cursor = System.Windows.Input.Cursors.None;
        };
        MouseMove += (_, _) => ShowHint();
        KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) Close();
            else if (e.Key is System.Windows.Input.Key.Right or System.Windows.Input.Key.Left) Step(e.Key == System.Windows.Input.Key.Right ? 1 : -1);
            ShowHint();
        };
        Closed += (_, _) => _hide.Stop();
    }

    private void Step(int by)
    {
        VisualizerSettings v = AudioStudio.Shared.Settings.Visualizer;
        int at = Array.FindIndex(VisualizerSettings.Styles, s => s.Key == v.Style);
        v.Style = VisualizerSettings.Styles[(at + by + VisualizerSettings.Styles.Length) % VisualizerSettings.Styles.Length].Key;
        AudioStudio.Shared.SaveSoon();
    }

    private void ShowHint()
    {
        string style = VisualizerSettings.Styles.FirstOrDefault(s => s.Key == AudioStudio.Shared.Settings.Visualizer.Style).Label ?? "";
        _hint.Text = $"Drift  ·  {style}  ·  ← → change style  ·  Esc to close";
        _hint.Visibility = Visibility.Visible;
        Cursor = System.Windows.Input.Cursors.Arrow;
        _hide.Stop();
        _hide.Start();
    }
}
