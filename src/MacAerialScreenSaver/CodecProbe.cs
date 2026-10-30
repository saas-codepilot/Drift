using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MacAerialScreenSaver;

/// <summary>
/// Asks the real WebView2 (the player the screen saver uses) which video codecs this PC can decode at 4K 60 fps, and whether it
/// reports the decode as smooth and power-efficient (a sign of hardware decoding). The answer is the browser's own, not a guess.
/// Nothing is converted: a clip that cannot be decoded is skipped by the player and logged.
/// </summary>
internal static class CodecProbe
{
    private const string Page = """
<!doctype html><html><body><script>
const tests = [
  ['H.264 (MP4)', 'video/mp4; codecs="avc1.640033"'],
  ['VP9 (WebM)', 'video/webm; codecs="vp09.00.51.08"'],
  ['AV1 (MP4)', 'video/mp4; codecs="av01.0.12M.08"'],
  ['AV1 (WebM)', 'video/webm; codecs="av01.0.12M.08"'],
  ['HEVC / H.265 (MP4)', 'video/mp4; codecs="hvc1.1.6.L153.B0"'],
  ['VP8 (WebM)', 'video/webm; codecs="vp8"'],
];
const v = document.createElement('video');
(async () => {
  const out = [];
  for (const [name, type] of tests) {
    const row = { name, canPlayType: v.canPlayType(type) || 'no' };
    for (const [label, w, h, fps] of [['1080p30', 1920, 1080, 30], ['4K60', 3840, 2160, 60]]) {
      try {
        const r = await navigator.mediaCapabilities.decodingInfo({ type: 'file', video: { contentType: type, width: w, height: h, bitrate: w * h * fps / 12, framerate: fps } });
        row[label] = (r.supported ? 'supported' : 'NOT supported') + (r.supported ? (r.smooth ? ', smooth' : ', NOT smooth') + (r.powerEfficient ? ', hardware/efficient' : ', software') : '');
      } catch (e) { row[label] = 'unknown (' + e.message + ')'; }
    }
    out.push(row);
  }
  window.chrome.webview.postMessage(JSON.stringify({ cores: navigator.hardwareConcurrency, rows: out }));
})();
</script></body></html>
""";

    public static async Task<string> RunAsync()
    {
        var window = new Window
        {
            Width = 4, Height = 4, Left = -4000, Top = -4000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
        };
        var web = new WebView2();
        window.Content = web;
        window.Show();
        try
        {
            string folder = Path.Combine(SettingsStore.FolderPath, "webview2-probe");
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, folder);
            await web.EnsureCoreWebView2Async(env);
            var done = new TaskCompletionSource<string>();
            web.CoreWebView2.WebMessageReceived += (_, e) => done.TrySetResult(e.TryGetWebMessageAsString());
            web.CoreWebView2.NavigateToString(Page);
            Task finished = await Task.WhenAny(done.Task, Task.Delay(25000));
            if (finished != done.Task)
            {
                return "The codec check did not answer within 25 seconds.";
            }

            return Format(done.Task.Result, CoreWebView2Environment.GetAvailableBrowserVersionString());
        }
        catch (Exception ex)
        {
            AppLog.Error("Codec check failed", ex);
            return "The codec check could not run: " + ex.Message + " (the WebView2 Runtime from Microsoft is needed).";
        }
        finally
        {
            web.Dispose();
            window.Close();
        }
    }

    internal static string Format(string json, string webView2Version)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"WebView2 {webView2Version}; {Environment.ProcessorCount} logical processors.");
        using JsonDocument doc = JsonDocument.Parse(json);
        foreach (JsonElement row in doc.RootElement.GetProperty("rows").EnumerateArray())
        {
            sb.AppendLine($"{row.GetProperty("name").GetString()}: canPlayType={row.GetProperty("canPlayType").GetString()}; " +
                          $"1080p30 {row.GetProperty("1080p30").GetString()}; 4K60 {row.GetProperty("4K60").GetString()}");
        }

        sb.AppendLine("Meaning: 'smooth' and 'hardware/efficient' are the browser's own report for this PC. Clips in a codec that is not supported are skipped by the player.");
        return sb.ToString();
    }
}
