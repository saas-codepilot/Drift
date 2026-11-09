using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace MacAerialScreenSaver.Widgets;

/// <summary>One reading of the PC's state. A null value means Windows could not tell (shown as "unavailable", never guessed).</summary>
internal sealed record SystemReading(double? CpuPercent, double? MemoryPercent, double? MemoryUsedGb, double? MemoryTotalGb, int? BatteryPercent, bool? OnAc, bool NoBattery, string Network,
    TimeSpan? Uptime = null, double? DownBytesPerSecond = null, double? UpBytesPerSecond = null, bool? Charging = null);

/// <summary>Network speed from two byte counters.</summary>
internal static class NetSpeed
{
    /// <summary>Bytes per second between two readings. Null when no time passed or a counter went backwards (an adapter was reset).</summary>
    public static double? Rate(long before, long after, double seconds)
    {
        if (seconds <= 0.01 || after < before) return null;
        return (after - before) / seconds;
    }

    public static string Format(double? bytesPerSecond)
    {
        if (bytesPerSecond is not { } b) return "--";
        if (b >= 1_048_576) return (b / 1_048_576).ToString(b >= 10_485_760 ? "0" : "0.0", System.Globalization.CultureInfo.CurrentCulture) + " MB/s";
        if (b >= 1024) return (b / 1024).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " KB/s";
        return b.ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " B/s";
    }
}

/// <summary>The last 60 readings of a value, newest last. Fixed size, so a widget that runs for days uses no extra memory.</summary>
internal sealed class History
{
    private readonly double[] _values;
    private int _count;
    private int _next;
    public History(int capacity = 60) => _values = new double[Math.Max(2, capacity)];

    public void Add(double v)
    {
        _values[_next] = v;
        _next = (_next + 1) % _values.Length;
        if (_count < _values.Length) _count++;
    }

    public int Count => _count;

    public double[] ToArray()
    {
        var result = new double[_count];
        int start = (_next - _count + _values.Length) % _values.Length;
        for (int i = 0; i < _count; i++) result[i] = _values[(start + i) % _values.Length];
        return result;
    }
}

/// <summary>CPU load from the difference of two <c>GetSystemTimes</c> readings, memory from <c>GlobalMemoryStatusEx</c>, battery and network from Windows. Temperature is deliberately not offered: Windows has no reliable sensor access without drivers.</summary>
internal static class SystemStats
{
    private static readonly object Gate = new();
    private static (ulong Idle, ulong Kernel, ulong User)? _last;

    /// <summary>Percent busy between two readings (kernel time includes idle time). Null when no time passed.</summary>
    public static double? CpuPercent((ulong Idle, ulong Kernel, ulong User) before, (ulong Idle, ulong Kernel, ulong User) after)
    {
        ulong idle = after.Idle - before.Idle;
        ulong total = (after.Kernel - before.Kernel) + (after.User - before.User);
        if (total == 0) return null;
        return Math.Clamp((1.0 - (double)idle / total) * 100.0, 0, 100);
    }

    private static long _lastRx, _lastTx;
    private static DateTime _lastNetAt = DateTime.MinValue;
    private static readonly History CpuLog = new();
    private static readonly History MemoryLog = new();
    private static readonly History DownLog = new();

    /// <summary>History (about two minutes at one reading per two seconds) for the graph layout.</summary>
    public static (double[] Cpu, double[] Memory, double[] Down) Histories()
    {
        lock (Gate) return (CpuLog.ToArray(), MemoryLog.ToArray(), DownLog.ToArray());
    }

    private static SystemReading? _cached;
    private static DateTime _cachedAt;

    /// <summary>A reading no older than 2 seconds, shared by every widget so CPU load is measured over a sensible interval.</summary>
    public static SystemReading Current()
    {
        lock (Gate)
        {
            if (_cached is not null && DateTime.UtcNow - _cachedAt < TimeSpan.FromSeconds(2)) return _cached;
        }

        SystemReading r = Read();
        lock (Gate)
        {
            if (r.CpuPercent is { } c) CpuLog.Add(c);
            if (r.MemoryPercent is { } m) MemoryLog.Add(m);
            if (r.DownBytesPerSecond is { } d) DownLog.Add(d);
            _cached = r;
            _cachedAt = DateTime.UtcNow;
        }

        return r;
    }

    public static SystemReading Read()
    {
        double? cpu = null;
        lock (Gate)
        {
            if (GetSystemTimes(out FileTime i, out FileTime k, out FileTime u))
            {
                var now = (i.ToUlong(), k.ToUlong(), u.ToUlong());
                if (_last is { } prev) cpu = CpuPercent(prev, now);
                _last = now;
            }
        }

        double? memPct = null, used = null, total = null;
        var mem = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref mem) && mem.TotalPhys > 0)
        {
            memPct = mem.MemoryLoad;
            total = mem.TotalPhys / 1073741824.0;
            used = (mem.TotalPhys - mem.AvailPhys) / 1073741824.0;
        }

        int? battery = null;
        bool? ac = null;
        bool noBattery = false;
        bool? charging = null;
        try
        {
            System.Windows.Forms.PowerStatus ps = System.Windows.Forms.SystemInformation.PowerStatus;
            noBattery = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0;
            if (!noBattery) charging = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.Charging) != 0;
            if (!noBattery && ps.BatteryLifePercent is >= 0f and <= 1f) battery = (int)Math.Round(ps.BatteryLifePercent * 100);
            ac = ps.PowerLineStatus switch
            {
                System.Windows.Forms.PowerLineStatus.Online => true,
                System.Windows.Forms.PowerLineStatus.Offline => false,
                _ => null,
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Leave the battery values unknown.
        }

        (string network, long rx, long tx) = Network();
        double? down = null, up = null;
        lock (Gate)
        {
            DateTime now = DateTime.UtcNow;
            if (_lastNetAt > DateTime.MinValue)
            {
                double seconds = (now - _lastNetAt).TotalSeconds;
                down = NetSpeed.Rate(_lastRx, rx, seconds);
                up = NetSpeed.Rate(_lastTx, tx, seconds);
            }

            (_lastRx, _lastTx, _lastNetAt) = (rx, tx, now);
        }

        TimeSpan? uptime = null;
        try
        {
            uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        }
        catch (InvalidOperationException)
        {
            // Leave the uptime unknown.
        }

        return new SystemReading(cpu, memPct, used, total, battery, ac, noBattery, network, uptime, down, up, charging);
    }

    /// <summary>"3 d 4 h", "5 h 12 min" or "12 min".</summary>
    public static string UptimeText(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} d {t.Hours} h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{Math.Max(1, t.Minutes)} min";

    public static string NetworkText() => Network().Text;

    /// <summary>The state text and the total bytes received and sent over the active adapters (loopback and tunnels excluded).</summary>
    private static (string Text, long Rx, long Tx) Network()
    {
        try
        {
            if (!NetworkInterface.GetIsNetworkAvailable()) return ("Offline", 0, 0);
            NetworkInterface[] up = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .ToArray();
            NetworkInterface? nic = up.OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1).FirstOrDefault();
            if (nic is null) return ("Offline", 0, 0);
            long rx = 0, tx = 0;
            foreach (NetworkInterface n in up)
            {
                try
                {
                    IPv4InterfaceStatistics st = n.GetIPv4Statistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
                catch (NetworkInformationException)
                {
                    // An adapter without IPv4 counters is skipped.
                }
            }

            string text = nic.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => "Online (Wi-Fi)",
                NetworkInterfaceType.Ethernet => "Online (Ethernet)",
                _ => "Online",
            };
            return (text, rx, tx);
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            return ("Unavailable", 0, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
        public readonly ulong ToUlong() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
