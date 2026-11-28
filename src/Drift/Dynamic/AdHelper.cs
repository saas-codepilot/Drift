using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Drift.Dynamic;

/// <summary>An ad the browser helper has reported as playing right now.</summary>
internal sealed record AdInfo(bool CanSkip, string Note, bool SkipPending, string Outcome);

/// <summary>
/// What the browser helper last said about YouTube ads, and whether the Island's Skip ad button was pressed.
/// A report older than <see cref="Fresh"/> counts as "no ad", so a closed tab can never leave the Island stuck on an ad.
/// </summary>
internal sealed class AdMonitor
{
    public static AdMonitor Shared { get; } = new();

    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(4);
    private readonly object _lock = new();
    private bool _adPlaying, _canSkip, _skipRequested;
    private string _note = "";
    private DateTime _seenUtc = DateTime.MinValue, _askedUtc = DateTime.MinValue;

    public bool AutoSkip { get; set; } = true;

    /// <summary>"clicked", "not-available" or empty: what the helper did with the last Skip request.</summary>
    public string LastOutcome { get; private set; } = "";

    public void Report(bool adPlaying, bool canSkip, string note, string outcome, DateTime utcNow)
    {
        lock (_lock)
        {
            _adPlaying = adPlaying;
            _canSkip = canSkip;
            _note = note;
            _seenUtc = utcNow;
            if (outcome.Length > 0) LastOutcome = outcome;
            if (!adPlaying) _skipRequested = false; // the ad is over; an old request must not skip the next one
        }
    }

    public AdInfo? Current(DateTime utcNow)
    {
        lock (_lock)
        {
            if (!_adPlaying || utcNow - _seenUtc > Fresh) return null;
            bool pending = LastOutcome.Length == 0 && utcNow - _askedUtc < TimeSpan.FromSeconds(3);
            return new AdInfo(_canSkip, _note, pending, LastOutcome);
        }
    }

    /// <summary>True while the helper has been heard from recently (shown in Dynamic Studio).</summary>
    public bool Connected(DateTime utcNow)
    {
        lock (_lock) return utcNow - _seenUtc <= TimeSpan.FromSeconds(6);
    }

    /// <summary>The Island's Skip ad button.</summary>
    public void RequestSkip(DateTime? utcNow = null)
    {
        lock (_lock)
        {
            _skipRequested = true;
            _askedUtc = utcNow ?? DateTime.UtcNow;
            LastOutcome = "";
        }
    }

    /// <summary>Hands the pending request to the helper once.</summary>
    internal bool TakeSkipRequest()
    {
        lock (_lock)
        {
            bool r = _skipRequested;
            _skipRequested = false;
            return r;
        }
    }
}

/// <summary>
/// A tiny web server on this computer only (127.0.0.1) for the browser helper. It accepts one kind of message, the ad state, and answers with
/// "skip now?" and "skip automatically?". It cannot read files, run anything or reach the internet. Web pages cannot use it: requests need a custom header,
/// only browser extensions get the permission to send it, and requests addressed to any other host name are refused.
/// </summary>
internal sealed class AdBridgeServer : IDisposable
{
    public const int DefaultPort = 47631;
    private const int MaxBody = 4096;
    private readonly AdMonitor _monitor;
    private readonly Func<DateTime> _now;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    /// <summary>At most this many connections are answered at once; more are closed at once (only the browser extension talks to it, one request at a time).</summary>
    internal const int MaxConnections = 8;

    /// <summary>A connection that has not sent a whole request by then is closed, so idle connections cannot pile up.</summary>
    internal static TimeSpan RequestDeadline { get; set; } = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _slots = new(MaxConnections, MaxConnections);

    public AdBridgeServer(AdMonitor monitor, int port = DefaultPort, Func<DateTime>? now = null)
    {
        _monitor = monitor;
        Port = port;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public int Port { get; private set; }

    public bool IsRunning => _listener is not null;

    /// <summary>Null when it is running or has not been started; otherwise a sentence for Dynamic Studio.</summary>
    public string? Problem { get; private set; }

    public bool Start()
    {
        if (_listener is not null) return true;
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, Port);
            listener.Start(8);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port; // port 0 asks for any free port (tests)
            _listener = listener;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => AcceptLoop(listener, _cts.Token));
            Problem = null;
            return true;
        }
        catch (SocketException ex)
        {
            Problem = $"Port {Port} is already in use by another program, so the ad helper cannot listen ({ex.SocketErrorCode}).";
            AppLog.Error("Ad helper could not start", ex);
            return false;
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { /* already closed */ }
        _listener = null;
        _cts = null;
    }

    public void Dispose() => Stop();

    private async Task AcceptLoop(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                return;
            }

            if (!_slots.Wait(0))
            {
                client.Dispose(); // too many at once: this one is not answered
                continue;
            }

            _ = Task.Run(async () =>
            {
                try { await Handle(client, ct).ConfigureAwait(false); }
                finally { _slots.Release(); }
            }, CancellationToken.None);
        }
    }

    private async Task Handle(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = client.SendTimeout = 3000; // these only cover blocking calls; the reads below are asynchronous, so they get a deadline
                using NetworkStream stream = client.GetStream();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(RequestDeadline);
                (string head, byte[] body)? request = await ReadRequest(stream, deadline.Token).ConfigureAwait(false);
                byte[] response = request is null ? Respond(400, "Bad Request", "", null) : Route(request.Value.head, request.Value.body);
                await stream.WriteAsync(response, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The browser went away; nothing to answer.
            }
        }
    }

    private static async Task<(string, byte[])?> ReadRequest(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxBody + 4096];
        int total = 0;
        int headEnd = -1;
        while (headEnd < 0)
        {
            if (total >= buffer.Length) return null;
            int n = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
            if (n == 0) return null;
            total += n;
            headEnd = IndexOfHeaderEnd(buffer, total);
        }

        string head = Encoding.ASCII.GetString(buffer, 0, headEnd);
        int contentLength = 0;
        foreach (string line in head.Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) && !int.TryParse(line[15..].Trim(), out contentLength)) return null;
        }

        if (contentLength is < 0 or > MaxBody) return null;
        int bodyStart = headEnd + 4;
        while (total - bodyStart < contentLength)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
            if (n == 0) return null;
            total += n;
        }

        return (head, buffer.AsSpan(bodyStart, contentLength).ToArray());
    }

    private static int IndexOfHeaderEnd(byte[] b, int length)
    {
        for (int i = 0; i + 3 < length; i++)
        {
            if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n') return i;
        }

        return -1;
    }

    /// <summary>Decides the answer to one request. Public to the assembly so the rules can be tested without a socket.</summary>
    internal byte[] Route(string head, byte[] body)
    {
        string[] lines = head.Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length < 2) return Respond(400, "Bad Request", "", null);
        string method = first[0], path = first[1];
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        // Only requests addressed to this computer by its numeric address: a web page pointed at it through another name is refused.
        headers.TryGetValue("Host", out string? host);
        if (host is null || !(host == $"127.0.0.1:{Port}" || host == "127.0.0.1" || host == $"localhost:{Port}")) return Respond(403, "Forbidden", "", null);

        headers.TryGetValue("Origin", out string? origin);
        string? allowOrigin = origin is not null && origin.StartsWith("chrome-extension://", StringComparison.Ordinal) ? origin : null;
        if (origin is not null && allowOrigin is null) return Respond(403, "Forbidden", "", null); // a web page, not the extension

        if (method == "OPTIONS") return Respond(204, "No Content", "", allowOrigin);
        if (method != "POST" || path != "/v1/state") return Respond(404, "Not Found", "", allowOrigin);
        if (!headers.TryGetValue("X-Drift", out string? mark) || mark != "1") return Respond(403, "Forbidden", "", allowOrigin);

        bool adPlaying = false, canSkip = false;
        string note = "", outcome = "";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement r = doc.RootElement;
            adPlaying = r.TryGetProperty("adPlaying", out JsonElement a) && a.ValueKind == JsonValueKind.True;
            canSkip = r.TryGetProperty("canSkip", out JsonElement c) && c.ValueKind == JsonValueKind.True;
            note = Clip(r, "note");
            outcome = Clip(r, "outcome");
            if (outcome is not ("clicked" or "not-available" or "")) outcome = "";
        }
        catch (JsonException)
        {
            return Respond(400, "Bad Request", "", allowOrigin);
        }

        _monitor.Report(adPlaying, canSkip, note, outcome, _now());
        string json = JsonSerializer.Serialize(new { skip = _monitor.TakeSkipRequest(), autoSkip = _monitor.AutoSkip });
        return Respond(200, "OK", json, allowOrigin);
    }

    private static string Clip(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement e) || e.ValueKind != JsonValueKind.String) return "";
        string s = e.GetString() ?? "";
        return s.Length > 40 ? s[..40] : s;
    }

    private static byte[] Respond(int code, string reason, string json, string? allowOrigin)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
        if (allowOrigin is not null)
        {
            sb.Append("Access-Control-Allow-Origin: ").Append(allowOrigin).Append("\r\n");
            sb.Append("Access-Control-Allow-Headers: content-type, x-drift\r\n");
            sb.Append("Access-Control-Allow-Methods: POST, OPTIONS\r\n");
            sb.Append("Access-Control-Allow-Private-Network: true\r\n");
            sb.Append("Vary: Origin\r\n");
        }

        byte[] body = Encoding.UTF8.GetBytes(json);
        sb.Append("Content-Type: application/json\r\nContent-Length: ").Append(body.Length).Append("\r\nConnection: close\r\n\r\n");
        byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
        return head.Concat(body).ToArray();
    }
}

/// <summary>Starts and stops the shared bridge to match the setting.</summary>
internal static class AdBridge
{
    private static AdBridgeServer? s_server;

    public static AdBridgeServer? Server => s_server;

    public static void Apply(IslandSettings settings)
    {
        AdMonitor.Shared.AutoSkip = settings.AdAutoSkip;
        if (settings.AdHelper)
        {
            s_server ??= new AdBridgeServer(AdMonitor.Shared);
            s_server.Start();
        }
        else
        {
            s_server?.Stop();
        }
    }
}

/// <summary>Unpacks the browser helper from the app so the user can load it in Chrome or Edge.</summary>
internal static class ExtensionInstaller
{
    public static readonly string[] Files = { "manifest.json", "adlogic.js", "content.js", "background.js", "README.txt" };

    public static string DefaultFolder => Path.Combine(IslandStore.DataFolder, "browser-helper");

    public static string Extract(string? folder = null)
    {
        string target = folder ?? DefaultFolder;
        Directory.CreateDirectory(target);
        Assembly asm = typeof(ExtensionInstaller).Assembly;
        foreach (string name in Files)
        {
            using Stream? s = asm.GetManifestResourceStream("YouTubeHelper/" + name) ?? throw new FileNotFoundException("The helper file " + name + " is missing from this build.");
            using var f = File.Create(Path.Combine(target, name));
            s.CopyTo(f);
        }

        return target;
    }

    public static void OpenFolder(string folder)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { AppLog.Error("Could not open the helper folder", ex); }
    }
}
