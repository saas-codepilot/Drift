using System.Diagnostics;

namespace Drift.Audio;

/// <summary>Whether this PC is running on its battery right now (a laptop that is unplugged). Read from Windows at most every few seconds.</summary>
internal static class BatteryState
{
    private const long RefreshMs = 5000;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _readAtMs;
    private static bool _hasRead, _onBattery;

    [ThreadStatic]
    private static Func<bool>? _probeForTests;

    /// <summary>Tests replace the Windows reading with their own. It applies to the calling thread only, so tests running side by side do not disturb each other.</summary>
    internal static Func<bool>? ProbeForTests
    {
        get => _probeForTests;
        set => _probeForTests = value;
    }

    public static bool OnBattery
    {
        get
        {
            if (ProbeForTests is { } probe) return probe();
            long now = Clock.ElapsedMilliseconds;
            if (!_hasRead || now - _readAtMs >= RefreshMs)
            {
                _onBattery = Read();
                _readAtMs = now;
                _hasRead = true;
            }

            return _onBattery;
        }
    }

    /// <summary>True when the visualizer should draw in its lighter mode: the user chose Power saver, or it is on battery and "use power saver on battery" is on.</summary>
    public static bool LightModeFor(VisualizerSettings s) => s.PowerSaver || (s.PowerSaverOnBattery && OnBattery);

    private static bool Read()
    {
        try
        {
            System.Windows.Forms.PowerStatus ps = System.Windows.Forms.SystemInformation.PowerStatus;
            // A desktop PC has no battery at all, so it is never "on battery", even though Windows may call its power line Offline or Unknown.
            return ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline && (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0;
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not read the power status; treating the PC as plugged in", ex);
            return false;
        }
    }
}
