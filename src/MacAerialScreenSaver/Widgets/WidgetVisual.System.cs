using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace MacAerialScreenSaver.Widgets;

// System monitor: real Windows readings (CPU, memory, battery, network speed, uptime), shared by every widget and refreshed at most every two seconds.
internal sealed partial class WidgetVisual
{
    private static string Percent(double? v) => v is { } p ? p.ToString("0", CultureInfo.CurrentCulture) + " %" : "--";

    private static string BatteryText(SystemReading r)
    {
        if (r.NoBattery) return "no battery";
        if (r.BatteryPercent is not { } b) return "unavailable";
        string state = r.Charging == true ? "  ·  charging" : r.OnAc == true ? "  ·  plugged in" : r.OnAc == false ? "  ·  on battery" : "";
        return b + " %" + state;
    }

    private static string MemoryText(SystemReading r) =>
        r.MemoryPercent is { } m ? m.ToString("0", CultureInfo.CurrentCulture) + " %  (" + (r.MemoryUsedGb ?? 0).ToString("0.0", CultureInfo.CurrentCulture) + " / " + (r.MemoryTotalGb ?? 0).ToString("0.0", CultureInfo.CurrentCulture) + " GB)" : "unavailable";

    private static string SpeedText(SystemReading r) => "↓ " + NetSpeed.Format(r.DownBytesPerSecond) + "   ↑ " + NetSpeed.Format(r.UpBytesPerSecond);

    private FrameworkElement BuildSystemMonitor() => _cfg.Variant switch
    {
        "compact" => SystemCompact(),
        "graph" => SystemGraph(),
        _ => SystemDetailed(),
    };

    private FrameworkElement SystemDetailed()
    {
        var rows = new List<(string Key, TextBlock Value, (Grid Root, Border Fill, double Width)? Bar)>();
        var column = new StackPanel();
        double labelWidth = Unit * 2.6;
        void AddRow(string key, string label, bool withBar)
        {
            if (!Show(key)) return;
            TextBlock name = Line(0.5, alpha: 0.75).With(label);
            name.Width = labelWidth;
            TextBlock value = Line(0.5);
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, Unit * 0.12) };
            line.Children.Add(name);
            (Grid Root, Border Fill, double Width)? bar = null;
            if (withBar)
            {
                var b = Bar(Unit * 3.2, Math.Max(3, Unit * 0.16));
                b.Root.VerticalAlignment = VerticalAlignment.Center;
                b.Root.Margin = new Thickness(0, 0, Unit * 0.3, 0);
                line.Children.Add(b.Root);
                bar = b;
            }

            value.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(value);
            column.Children.Add(line);
            rows.Add((key, value, bar));
        }

        AddRow("cpu", "CPU", true);
        AddRow("memory", "Memory", true);
        AddRow("battery", "Battery", true);
        AddRow("network", "Network", false);
        AddRow("uptime", "Uptime", false);
        _update = now =>
        {
            SystemReading r = SystemStats.Current();
            foreach (var entry in rows)
            {
                TextBlock value = entry.Value;
                var bar = entry.Bar;
                switch (entry.Key)
                {
                    case "cpu":
                        value.Text = r.CpuPercent is null ? "measuring..." : Percent(r.CpuPercent);
                        if (bar is { } b1) SetBar(b1, (r.CpuPercent ?? 0) / 100);
                        break;
                    case "memory":
                        value.Text = MemoryText(r);
                        if (bar is { } b2) SetBar(b2, (r.MemoryPercent ?? 0) / 100);
                        break;
                    case "battery":
                        value.Text = BatteryText(r);
                        if (bar is { } b3) SetBar(b3, (r.BatteryPercent ?? 0) / 100.0);
                        break;
                    case "network":
                        value.Text = r.Network + "   " + SpeedText(r);
                        break;
                    case "uptime":
                        value.Text = r.Uptime is { } u ? SystemStats.UptimeText(u) : "unavailable";
                        break;
                }
            }
        };
        return column;
    }

    private FrameworkElement SystemCompact()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var updates = new List<Action<SystemReading>>();
        void AddTile(string key, string label, Func<SystemReading, string> value)
        {
            if (!Show(key)) return;
            TextBlock caption = Line(0.24, alpha: 0.65).With(label);
            TextBlock text = Line(0.75);
            var inner = new StackPanel { MinWidth = Unit * 1.6 };
            inner.Children.Add(caption);
            inner.Children.Add(text);
            Border tile = Tile(inner, 0.22, 0.35);
            tile.Margin = new Thickness(0, 0, Unit * 0.12, 0);
            row.Children.Add(tile);
            updates.Add(r => text.Text = value(r));
        }

        AddTile("cpu", "CPU", r => Percent(r.CpuPercent));
        AddTile("memory", "RAM", r => Percent(r.MemoryPercent));
        AddTile("battery", "BATTERY", r => r.NoBattery ? "AC" : r.BatteryPercent is { } b ? b + " %" + (r.Charging == true ? " ⚡" : "") : "--");
        AddTile("network", "DOWNLOAD", r => NetSpeed.Format(r.DownBytesPerSecond));
        AddTile("uptime", "UPTIME", r => r.Uptime is { } u ? SystemStats.UptimeText(u) : "--");
        _update = now =>
        {
            SystemReading r = SystemStats.Current();
            foreach (Action<SystemReading> u in updates) u(r);
        };
        return row;
    }

    private FrameworkElement SystemGraph()
    {
        var root = new StackPanel();
        var gauges = new StackPanel { Orientation = Orientation.Horizontal };
        TextBlock cpuText = Line(0.6), memText = Line(0.6);
        Ring? cpuRing = null, memRing = null;
        FrameworkElement Gauge(string key, string label, TextBlock center, out Ring ring)
        {
            ring = new Ring(Unit * 2.4, Unit * 0.22, Ink("#FFFFFF", 0.16), AccentInk());
            var disc = new Grid { Width = Unit * 2.4, Height = Unit * 2.4 };
            disc.Children.Add(ring);
            center.HorizontalAlignment = HorizontalAlignment.Center;
            center.VerticalAlignment = VerticalAlignment.Center;
            disc.Children.Add(center);
            TextBlock caption = Line(0.26, alpha: 0.7).With(label);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            var column = new StackPanel { Margin = new Thickness(0, 0, Unit * 0.3, 0) };
            column.Children.Add(disc);
            column.Children.Add(caption);
            return Tile(column, 0.2, 0.5);
        }

        if (Show("cpu")) gauges.Children.Add(Gauge("cpu", "CPU", cpuText, out cpuRing));
        if (Show("memory")) gauges.Children.Add(Gauge("memory", "MEMORY", memText, out memRing));
        if (gauges.Children.Count > 0) root.Children.Add(gauges);

        var spark = new Spark(Unit * 5.4, Unit * 0.9, AccentInk(), AccentInk(0.18), Math.Max(1.5, Unit * 0.05));
        TextBlock sparkLabel = Line(0.22, alpha: 0.65).With("CPU HISTORY");
        sparkLabel.Margin = new Thickness(0, Unit * 0.25, 0, Unit * 0.04);
        if (Show("cpu"))
        {
            root.Children.Add(sparkLabel);
            root.Children.Add(spark);
        }

        TextBlock network = Line(0.3, alpha: 0.85), battery = Line(0.3, alpha: 0.85), uptime = Line(0.3, alpha: 0.85);
        network.Margin = new Thickness(0, Unit * 0.2, 0, 0);
        if (Show("network")) root.Children.Add(network);
        if (Show("battery")) root.Children.Add(battery);
        if (Show("uptime")) root.Children.Add(uptime);
        _update = now =>
        {
            SystemReading r = SystemStats.Current();
            cpuText.Text = Percent(r.CpuPercent);
            memText.Text = Percent(r.MemoryPercent);
            cpuRing?.Set((r.CpuPercent ?? 0) / 100);
            memRing?.Set((r.MemoryPercent ?? 0) / 100);
            if (Show("cpu")) spark.Set(SystemStats.Histories().Cpu, 100);
            network.Text = r.Network + "   " + SpeedText(r);
            battery.Text = "Battery  " + BatteryText(r);
            uptime.Text = "Uptime  " + (r.Uptime is { } u ? SystemStats.UptimeText(u) : "unavailable");
        };
        return root;
    }
}
