using Drift.Audio;

namespace Drift.Troubleshooting;

/// <summary>
/// Checks that do something rather than just read: they run only when the user asks, never on a refresh. They use their own short-lived objects and never
/// touch the capture the visualizers are using, so nothing running is restarted.
/// </summary>
internal static class DeepChecks
{
    public const string ProcessLoopbackId = "per-app-probe";

    /// <summary>
    /// Asks Windows to start listening to Drift's own process through the per-application API and lets go again. That proves the feature works on this PC
    /// (right Windows build, audio service answering) without needing another application to be playing. Nothing is recorded: the samples are counted and dropped.
    /// </summary>
    public static DiagResult ProcessLoopbackActivation(Func<int, ILoopbackCapture>? factory = null, int waitMs = 400)
    {
        const string title = "Per-app capture activation test";
        if (!AudioSources.ProcessLoopbackSupported())
            return new DiagResult(ProcessLoopbackId, title, DiagStatus.Warning, $"Skipped: this Windows (build {Environment.OSVersion.Version.Build}) is too old for per-application capture.", "Update Windows to version 2004 (build 19041) or newer.");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        ILoopbackCapture? cap = null;
        try
        {
            cap = (factory ?? (pid => new ProcessLoopbackCapture(pid)))(Environment.ProcessId);
            int blocks = 0;
            cap.Samples += (_, _) => Interlocked.Increment(ref blocks);
            cap.Start();
            Thread.Sleep(Math.Max(0, waitMs));
            cap.Stop();
            return new DiagResult(ProcessLoopbackId, title, DiagStatus.Pass, $"Windows accepted a per-application capture request in {sw.ElapsedMilliseconds} ms and it shut down cleanly.");
        }
        catch (Exception ex)
        {
            AppLog.Info("Per-app capture activation test failed: " + ex.GetType().Name + ": " + ex.Message);
            return new DiagResult(ProcessLoopbackId, title, DiagStatus.Failed, "Windows refused the per-application capture request: " + ex.Message,
                "Check that an output device is connected and enabled, that the Windows Audio service is running (Services > Windows Audio) and that no security software blocks audio capture. \"System audio\" still works as a fallback.");
        }
        finally
        {
            try { cap?.Dispose(); } catch (Exception) { /* nothing more to do */ }
        }
    }
}
