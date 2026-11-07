using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace MacAerialScreenSaver.Widgets;

/// <summary>One reading of the PC's state. A null value means Windows could not tell (shown as "unavailable", never guessed).</summary>
internal sealed record SystemReading(double? CpuPercent, double? MemoryPercent, double? MemoryUsedGb, double? MemoryTotalGb, int? BatteryPercent, bool? OnAc, bool NoBattery, string Network);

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
        try
        {
            System.Windows.Forms.PowerStatus ps = System.Windows.Forms.SystemInformation.PowerStatus;
            noBattery = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0;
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

        return new SystemReading(cpu, memPct, used, total, battery, ac, noBattery, NetworkText());
    }

    public static string NetworkText()
    {
        try
        {
            if (!NetworkInterface.GetIsNetworkAvailable()) return "Offline";
            NetworkInterface? nic = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1)
                .FirstOrDefault();
            if (nic is null) return "Offline";
            return nic.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => "Online (Wi-Fi)",
                NetworkInterfaceType.Ethernet => "Online (Ethernet)",
                _ => "Online",
            };
        }
        catch (NetworkInformationException)
        {
            return "Unavailable";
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
