using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// A thin progress/volume bar that can be clicked or dragged. Its fill is a proportion of the bar (a star-sized column), not a pixel width,
/// so it scales with the Island instead of depending on a measured size.
/// </summary>
internal sealed class IslandSlider : Grid
{
    private readonly ColumnDefinition _filled = new() { Width = new GridLength(0, GridUnitType.Star) };
    private readonly ColumnDefinition _rest = new() { Width = new GridLength(1, GridUnitType.Star) };
    private double? _drag;

    public IslandSlider(Brush fill)
    {
        Height = 18;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        ColumnDefinitions.Add(_filled);
        ColumnDefinitions.Add(_rest);
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x44, 0x80, 0x80, 0x80)) };
        SetColumnSpan(track, 2);
        Children.Add(track);
        Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Background = fill });

        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!Interactive) return;
            CaptureMouse();
            _drag = FractionAt(e);
            Draw(_drag.Value);
        };
        MouseMove += (_, e) =>
        {
            if (_drag is null) return;
            _drag = FractionAt(e);
            Draw(_drag.Value);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_drag is null) return;
            double f = FractionAt(e);
            _drag = null;
            ReleaseMouseCapture();
            Committed?.Invoke(f);
        };
    }

    /// <summary>False when the source does not support this control: the bar is drawn dimmed and does nothing.</summary>
    public bool Interactive { get; set; }

    /// <summary>The fraction (0 to 1) the user picked, raised when they let go.</summary>
    public event Action<double>? Committed;

    public bool IsDragging => _drag is not null;

    /// <summary>Raises <see cref="Committed"/> as if the user had let go at this fraction (used by tests, which cannot move the real mouse).</summary>
    internal void SimulateCommit(double fraction) => Committed?.Invoke(fraction);

    public double Fraction { get; private set; }

    /// <summary>Shows a value. While the user is dragging, the drag wins.</summary>
    public void Show(double fraction)
    {
        if (_drag is not null) return;
        Draw(fraction);
    }

    private void Draw(double fraction)
    {
        double f = double.IsNaN(fraction) ? 0 : Math.Clamp(fraction, 0, 1);
        Fraction = f;
        _filled.Width = new GridLength(f, GridUnitType.Star);
        _rest.Width = new GridLength(1 - f, GridUnitType.Star);
    }

    private double FractionAt(MouseEventArgs e) => ActualWidth <= 0 ? 0 : Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);
}
