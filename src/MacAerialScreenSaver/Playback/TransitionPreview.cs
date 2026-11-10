using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace MacAerialScreenSaver.Playback;

/// <summary>How visible each layer is at one moment of a transition. Mirrors what the player page does with the real videos.</summary>
internal static class TransitionTimeline
{
    /// <param name="t">Seconds since the transition began (negative = before it).</param>
    /// <returns>Opacity of the old picture, of the new picture, and of the dark veil.</returns>
    public static (double Old, double New, double Veil) At(TransitionPlan plan, double t)
    {
        double Ease(double k) => plan.Ease == "linear" ? k : k * k * (3 - 2 * k);
        double Clamp(double v) => Math.Clamp(v, 0, 1);

        if (plan.IsCut)
        {
            return t < 0 ? (1, 0, 0) : (0, 1, 0);
        }

        if (plan.Overlap)
        {
            // The new picture fades in on top; the old one stays underneath until the fade is done.
            double k = t < 0 ? 0 : plan.InSeconds > 0 ? Clamp(t / plan.InSeconds) : 1;
            double veil = plan.OverlayPeak > 0 ? plan.OverlayPeak * Math.Sin(Math.PI * k) : 0;
            return (k >= 1 ? 0 : 1, Ease(k), veil);
        }

        double kOut = t < 0 ? 0 : plan.OutSeconds > 0 ? Clamp(t / plan.OutSeconds) : 1;
        double tIn = t - (plan.OutSeconds + plan.HoldSeconds);
        double kIn = tIn < 0 ? 0 : plan.InSeconds > 0 ? Clamp(tIn / plan.InSeconds) : 1;
        return (1 - Ease(kOut), Ease(kIn), 0);
    }
}

/// <summary>A small stage that acts out a transition between two painted scenes, so the settings can show what a style and length look like.</summary>
internal sealed class TransitionPreview : Border
{
    private readonly Border _old = Scene(Color.FromRgb(0x2B, 0x5D, 0xA8), Color.FromRgb(0xF0, 0x9A, 0x4A));
    private readonly Border _new = Scene(Color.FromRgb(0x0F, 0x6B, 0x62), Color.FromRgb(0x9B, 0xD8, 0xC9));
    private readonly Border _veil = new() { Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private TransitionPlan _plan = TransitionStyles.Plan(TransitionStyles.Crossfade, 2);
    private DateTime _start;
    private const double Lead = 0.7;
    private const double Tail = 0.7;

    public TransitionPreview()
    {
        Width = 256;
        Height = 144;
        Background = Brushes.Black;
        CornerRadius = new CornerRadius(8);
        ClipToBounds = true;
        HorizontalAlignment = HorizontalAlignment.Left;
        var grid = new Grid();
        grid.Children.Add(_old);
        grid.Children.Add(_new);
        grid.Children.Add(_veil);
        Child = grid;
        Apply(-1);
        _timer.Tick += (_, _) => Step();
        Unloaded += (_, _) => _timer.Stop();
    }

    public bool IsPlaying => _timer.IsEnabled;

    /// <summary>The opacities now, for tests: old picture, new picture, veil.</summary>
    internal (double Old, double New, double Veil) Current => (_old.Opacity, _new.Opacity, _veil.Opacity);

    public void Play(string style, double seconds)
    {
        _plan = TransitionStyles.Plan(style, seconds);
        _start = DateTime.UtcNow;
        Apply(-1);
        _timer.Start();
    }

    private void Step()
    {
        double elapsed = (DateTime.UtcNow - _start).TotalSeconds - Lead;
        Apply(elapsed);
        if (elapsed > _plan.TotalSeconds + Tail)
        {
            _timer.Stop();
            Apply(-1);
        }
    }

    private void Apply(double t)
    {
        (double o, double n, double v) = TransitionTimeline.At(_plan, t);
        _old.Opacity = o;
        _new.Opacity = n;
        _veil.Opacity = v;
    }

    private static Border Scene(Color top, Color bottom) => new()
    {
        Background = new LinearGradientBrush(top, bottom, 90),
        Child = new Border
        {
            Width = 70, Height = 70, CornerRadius = new CornerRadius(35),
            Background = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };
}
