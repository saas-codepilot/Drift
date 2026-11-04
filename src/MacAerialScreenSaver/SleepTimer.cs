namespace MacAerialScreenSaver;

/// <summary>
/// Counts how long the screen saver has been running and says, exactly once, when the "sleep the PC after N minutes" time is up.
/// It holds no window or Windows code and reads time through a function, so the tests can move the clock without waiting
/// (and without ever putting a machine to sleep).
/// One instance belongs to one screen saver run: a new run makes a new timer, so an old timer can never fire later.
/// </summary>
internal sealed class SleepTimer
{
    public const int DefaultMinutes = 30;
    public const int MinMinutes = 1;
    public const int MaxMinutes = 720;

    private readonly long _afterMs;
    private readonly Func<long> _nowMs;
    private long _startMs;
    private bool _running;

    public SleepTimer(TimeSpan after, Func<long>? nowMs = null)
    {
        _afterMs = (long)Math.Max(1, after.TotalMilliseconds);
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    public static int ClampMinutes(int minutes) => Math.Clamp(minutes, MinMinutes, MaxMinutes);

    public bool IsRunning => _running;

    /// <summary>Starts counting now. Starting again restarts the count.</summary>
    public void Start()
    {
        _startMs = _nowMs();
        _running = true;
    }

    /// <summary>Stops counting. Poll never returns true afterwards (until Start is called again).</summary>
    public void Cancel() => _running = false;

    public TimeSpan Remaining => _running ? TimeSpan.FromMilliseconds(Math.Max(0, _afterMs - (_nowMs() - _startMs))) : TimeSpan.Zero;

    /// <summary>True exactly once, when the time is up. The timer stops itself when it fires.</summary>
    public bool Poll()
    {
        if (!_running || _nowMs() - _startMs < _afterMs)
        {
            return false;
        }

        _running = false;
        return true;
    }
}

/// <summary>Asks Windows to put the PC to sleep.</summary>
internal static class PcSleep
{
    /// <summary>
    /// Uses the documented SetSuspendState API (through System.Windows.Forms.Application.SetSuspendState): suspend, not hibernate,
    /// not forced, so Windows' power policy and other programs can still veto it. Returns null on success, or the reason it did not work.
    /// What Windows does with the request (real sleep, Modern Standby, or refusing it) is up to the PC's power settings.
    /// </summary>
    public static string? Request()
    {
        try
        {
            bool ok = System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false);
            return ok ? null : "Windows did not accept the sleep request (sleep may be turned off in the power settings, or another program refused it).";
        }
        catch (Exception ex)
        {
            return "The sleep request failed: " + ex.Message;
        }
    }
}
