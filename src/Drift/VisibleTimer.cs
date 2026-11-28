using System.Windows;
using System.Windows.Threading;

namespace Drift;

/// <summary>
/// Runs a repeating timer only while its element is on screen. Closing the settings window only hides it (Drift stays in the notification area),
/// and hiding a window does not unload what is inside it, so timers that were stopped only on Unloaded kept ticking in the hidden window all day.
/// Here the timer follows IsLoaded and IsVisible (which turns false when the window is hidden, minimised or on another tab), so a hidden window does
/// no periodic work at all.
/// </summary>
internal static class VisibleTimer
{
    /// <param name="owner">The element whose visibility decides.</param>
    /// <param name="timer">The timer to start and stop.</param>
    /// <param name="allowed">An extra condition (for example "this host is ticked by its owner instead"); null means always.</param>
    /// <param name="shown">Called when the timer starts again, so what it shows is brought up to date at once instead of after one interval.</param>
    public static void Bind(FrameworkElement owner, DispatcherTimer timer, Func<bool>? allowed = null, Action? shown = null)
    {
        void Update()
        {
            bool run = owner.IsLoaded && owner.IsVisible && (allowed?.Invoke() ?? true);
            if (run == timer.IsEnabled) return;
            if (run)
            {
                shown?.Invoke();
                timer.Start();
            }
            else
            {
                timer.Stop();
            }
        }

        owner.Loaded += (_, _) => Update();
        owner.Unloaded += (_, _) => Update();
        owner.IsVisibleChanged += (_, _) => Update();
    }
}
