using System.IO;
using System.Text;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// "/mediatest": lists every Windows media session with its state, capabilities, artwork size and app volume, can send one command to the first playing
/// session and then reports what the session says afterwards. It is the way to check the real Windows behaviour on a PC (CI has no media apps, so it only shows "0 sessions").
/// </summary>
internal static class MediaTestRunner
{
    public static async Task RunAsync(string? file, string[] commandLine)
    {
        string resultFile = file ?? "mediatest.result.txt";
        string? command = commandLine.SkipWhile(a => !a.Equals("/mediatest", StringComparison.OrdinalIgnoreCase) && !a.Equals("-mediatest", StringComparison.OrdinalIgnoreCase)).Skip(2).FirstOrDefault();
        var report = new StringBuilder();
        int exit = 0;
        try
        {
            var backend = new GsmtcBackend();
            IReadOnlyList<MediaSessionInfo> before = await backend.ListAsync();
            report.AppendLine($"Media sessions found: {before.Count}");
            Describe(report, before);

            // Never crashes even with no audio device (CI): the answer is simply "no volume control".
            double? probe = new CoreAudioVolume().Get(new[] { "aeroscape-no-such-process" });
            report.AppendLine($"Core Audio probe: {(probe is null ? "no match (expected)" : "unexpected match")}");

            if (command is not null)
            {
                MediaSessionInfo? target = SourceChooser.Pick(before, "");
                if (target is null)
                {
                    report.AppendLine($"Command '{command}': no session to send it to.");
                }
                else
                {
                    CommandResult result = await Send(backend, target, command);
                    report.AppendLine($"Command '{command}' to {target.Source} ({target.Id}), state before: {target.Status}: result {result}");
                    foreach (int ms in new[] { 300, 700, 1500 })
                    {
                        await Task.Delay(ms);
                        MediaSessionInfo? now = (await backend.ListAsync()).FirstOrDefault(s => s.Id == target.Id);
                        report.AppendLine($"  after {ms} ms: " + (now is null ? "session gone" : $"{now.Status}, position {MediaProgress.Format(now.PositionNow(DateTime.UtcNow))}, volume {(now.Volume is null ? "n/a" : now.Volume.Value.ToString("0.00"))}"));
                    }
                }
            }

            report.AppendLine("RESULT: OK");
        }
        catch (Exception ex)
        {
            report.AppendLine("RESULT: FAIL " + ex);
            exit = 1;
        }

        try
        {
            File.WriteAllText(resultFile, report.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            exit = 1;
        }

        System.Windows.Application.Current.Shutdown(exit);
    }

    private static Task<CommandResult> Send(GsmtcBackend backend, MediaSessionInfo s, string command)
    {
        string c = command.Trim().ToLowerInvariant();
        if (c.StartsWith("volume=", StringComparison.Ordinal) && double.TryParse(c[7..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double level))
        {
            return backend.SendAsync(s.Id, MediaCommand.Volume, default, level);
        }

        return c switch
        {
            "play" or "pause" or "toggle" => backend.SendAsync(s.Id, MediaCommand.PlayPause, default),
            "next" => backend.SendAsync(s.Id, MediaCommand.Next, default),
            "prev" or "previous" => backend.SendAsync(s.Id, MediaCommand.Previous, default),
            "back" => backend.SendAsync(s.Id, MediaCommand.Skip, -SeekMath.SkipStep),
            "fwd" or "forward" => backend.SendAsync(s.Id, MediaCommand.Skip, SeekMath.SkipStep),
            _ => Task.FromResult(CommandResult.NotSupported),
        };
    }

    private static void Describe(StringBuilder report, IReadOnlyList<MediaSessionInfo> sessions)
    {
        foreach (MediaSessionInfo s in sessions)
        {
            report.AppendLine($"- {s.Source} [{s.Id}]{(s.IsWindowsCurrent ? " (Windows' current session)" : "")}");
            report.AppendLine($"    title '{s.Title}', artist '{s.Artist}', state {s.Status}, position {MediaProgress.Format(s.Position)} of {(s.HasDuration ? MediaProgress.Format(s.Duration) : "unknown")}");
            report.AppendLine($"    controls: play {s.Caps.Play}, pause {s.Caps.Pause}, toggle {s.Caps.Toggle}, next {s.Caps.Next}, previous {s.Caps.Previous}, seek {s.Caps.Seek}");
            report.AppendLine($"    artwork: {(s.Art is null ? "none" : s.Art.Length + " bytes")}; app volume: {(s.Volume is null ? "no volume control found" : s.Volume.Value.ToString("0.00"))}");
            ArtworkTheme? theme = ArtworkThemes.For(s.Art);
            report.AppendLine("    artwork theme: " + (theme is null ? "none (no artwork, or it could not be read)" : $"start #{theme.Start.R:X2}{theme.Start.G:X2}{theme.Start.B:X2}, end #{theme.End.R:X2}{theme.End.G:X2}{theme.End.B:X2}{(theme.Neutral ? " (grey picture)" : "")}") + $"; automatic theme setting: {(IslandStore.Load().ArtworkThemeActive ? "on" : "off")}");
        }
    }
}
