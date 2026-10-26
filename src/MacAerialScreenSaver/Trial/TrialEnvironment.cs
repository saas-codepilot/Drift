using System.Text;

namespace MacAerialScreenSaver.Trial;

/// <summary>The "about this PC" header of a trial report. Only lists things the program can actually read.</summary>
internal static class TrialEnvironment
{
    public static string Describe(
        string osDescription,
        string appVersion,
        string frameworkDescription,
        IReadOnlyList<(int X, int Y, int Width, int Height)> monitors,
        double windowDpiScale,
        string? webViewRuntime,
        DateTime now)
    {
        var sb = new StringBuilder();

        sb.AppendLine(FormattableString.Invariant($"Date       : {now:yyyy-MM-dd HH:mm}"));
        sb.AppendLine($"Windows    : {osDescription}");
        sb.AppendLine($"App        : MacAerialScreenSaver {appVersion} on {frameworkDescription}");

        string screens = monitors.Count == 0
            ? "unknown"
            : string.Join("; ", monitors.Select(m => $"{m.Width}x{m.Height} at ({m.X},{m.Y})"));
        sb.AppendLine($"Monitors   : {monitors.Count} - {screens} (physical pixels)");

        sb.AppendLine(FormattableString.Invariant(
            $"Window DPI : {windowDpiScale * 100:0}% scaling ({windowDpiScale:0.00} screen pixels per WPF unit)"));

        sb.AppendLine($"WebView2   : {(string.IsNullOrWhiteSpace(webViewRuntime) ? "runtime not checked yet or not found" : "runtime " + webViewRuntime)}");
        sb.Append("Check by hand (this tool cannot read them): refresh rate, HDR on/off, colour depth, graphics card and driver.");

        return sb.ToString();
    }
}
