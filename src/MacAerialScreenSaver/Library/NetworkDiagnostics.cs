using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MacAerialScreenSaver.Library;

/// <summary>What the connection test found.</summary>
internal sealed class DiagnosticsResult
{
    public string Report { get; init; } = "";
    public bool InternetOk { get; init; }
    public bool ApiOk { get; init; }
    public bool FileOk { get; init; }
    public ResolvedVideo? Video { get; init; }
    public string Verdict { get; init; } = "";
}

/// <summary>
/// Tests the real chain one step at a time, so a failure is pinned to one link: system proxy and clock, a neutral
/// control site, then for each Wikimedia host DNS, TCP connect and TLS, then the real API request (status, redirects,
/// answer), then the real video file (HEAD and a 1 KB range request). Nothing is assumed: every line is measured.
/// </summary>
internal static class NetworkDiagnostics
{
    // The same plain-HTTP address Windows itself uses to decide whether you are online (https://www.* has a name mismatch).
    private const string ControlUrl = "http://www.msftconnecttest.com/connecttest.txt";
    private static readonly string[] Hosts = { "commons.wikimedia.org", "upload.wikimedia.org" };

    public static async Task<DiagnosticsResult> RunAsync(string sampleTitle, Action<string>? live, CancellationToken ct)
    {
        var sb = new StringBuilder();
        void Line(string text)
        {
            sb.AppendLine(text);
            live?.Invoke(text);
        }

        Line($"MacAerialScreenSaver connection test, {DateTime.Now:yyyy-MM-dd HH:mm:ss} (UTC {DateTime.UtcNow:HH:mm:ss})");
        Line($"OS: {Environment.OSVersion}, .NET {Environment.Version}, IPv6 supported by this PC: {Socket.OSSupportsIPv6}");
        Line($"User-Agent sent: {CommonsSource.UserAgent}");
        try
        {
            Uri? proxy = HttpClient.DefaultProxy.GetProxy(new Uri("https://commons.wikimedia.org/"));
            Line(proxy is null ? "Proxy: none (direct connection)" : $"Proxy used for Wikimedia: {proxy}");
        }
        catch (Exception ex)
        {
            Line("Proxy: could not be determined: " + ex.Message);
        }

        // 1. Neutral control: is "the internet" reachable at all?
        Line("");
        Line("Step 1: control site (not Wikimedia)");
        bool internetOk = await HttpStep(ControlUrl, "GET", null, Line, ct).ConfigureAwait(false) is { Ok: true };

        // 2. Each Wikimedia host: DNS, TCP, TLS.
        bool anyHostBroken = false;
        foreach (string host in Hosts)
        {
            Line("");
            Line($"Step 2: {host}");
            bool ok = await HostStep(host, Line, ct).ConfigureAwait(false);
            anyHostBroken |= !ok;
        }

        // 3. The real API request.
        Line("");
        Line("Step 3: Wikimedia API request (the one the app makes)");
        string apiUrl = CommonsSource.BuildUrl(CommonsSource.CandidateTitles(sampleTitle).Take(1));
        HttpStepResult api = await HttpStep(apiUrl, "GET", null, Line, ct, keepBody: true).ConfigureAwait(false);
        ResolvedVideo? video = null;
        if (api.Ok)
        {
            try
            {
                var found = CommonsSource.ParseResponse(api.Body ?? "");
                video = found.Values.FirstOrDefault();
                Line(video is null
                    ? "  The API answered but did not know that file title."
                    : $"  Parsed: {video.Width}x{video.Height}, {video.SizeBytes:N0} bytes, licence '{video.LicenseName}', file URL {video.DownloadUrl}");
            }
            catch (LibraryException ex)
            {
                Line("  [FAIL] " + ex.Message);
            }
        }

        // 4. The real file host. If the API could not be used, test the file host with the built-in snapshot's URL:
        // that is exactly what the app does in that situation.
        bool fileOk = false;
        bool usedSnapshot = false;
        Line("");
        Line("Step 4: video file host (HEAD, then the first 1 KB)");
        if (video is null && !api.Ok)
        {
            ResolvedSnapshot? snapshot = ResolvedSnapshot.LoadEmbedded();
            video = snapshot?.Items.Values.FirstOrDefault();
            usedSnapshot = video is not null;
            if (usedSnapshot)
            {
                Line($"  The API step failed, so the built-in catalogue information (checked {snapshot!.GeneratedUtc}) is used: {video!.DownloadUrl}");
            }
        }

        if (video is null)
        {
            Line("  Skipped: no file URL from step 3.");
        }
        else
        {
            HttpStepResult head = await HttpStep(video.DownloadUrl, "HEAD", null, Line, ct).ConfigureAwait(false);
            HttpStepResult range = await HttpStep(video.DownloadUrl, "GET", (0, 1023), Line, ct).ConfigureAwait(false);
            fileOk = head.Ok && range.Ok;
        }

        string verdict = Verdict(internetOk, anyHostBroken, api.Ok, video, fileOk, usedSnapshot);
        Line("");
        Line("Result: " + verdict);
        return new DiagnosticsResult
        {
            Report = sb.ToString(),
            InternetOk = internetOk,
            ApiOk = (api.Ok && video is not null) || (usedSnapshot && fileOk),
            FileOk = fileOk,
            Video = video,
            Verdict = verdict,
        };
    }

    internal static string Verdict(bool internetOk, bool anyHostBroken, bool apiOk, ResolvedVideo? video, bool fileOk, bool usedSnapshot = false)
    {
        if (!apiOk && usedSnapshot && fileOk)
        {
            return "The Wikimedia API host (commons.wikimedia.org) cannot be reached on this network, but the video server (upload.wikimedia.org) works. " +
                   "Downloads will use the information built into this program and go straight to the video server, so they should work.";
        }

        if (!internetOk && anyHostBroken)
        {
            return "The control site and Wikimedia both failed. This PC seems to have no working internet connection (or a proxy/VPN is blocking everything).";
        }

        if (internetOk && anyHostBroken)
        {
            return "Other sites work but a Wikimedia host failed at DNS, TCP or TLS. Something on this PC or network is blocking Wikimedia specifically (DNS filter, ISP block, firewall or antivirus). See the failing step above.";
        }

        if (!apiOk)
        {
            return "Wikimedia is reachable but the API request failed. See step 3 for the status or error.";
        }

        if (video is null)
        {
            return "The API works but the sample file was not found. The catalog title may be wrong; the connection itself is fine.";
        }

        if (!fileOk)
        {
            return "The API works but the video file host failed. See step 4 (upload.wikimedia.org).";
        }

        return "Everything works: DNS, TCP, TLS, the API and the video file host. Downloads should succeed.";
    }

    private static async Task<bool> HostStep(string host, Action<string> line, CancellationToken ct)
    {
        IPAddress[] addresses;
        var clock = Stopwatch.StartNew();
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            line($"  [OK]   DNS (this PC): {string.Join(", ", addresses.Select(a => a.ToString()))} ({clock.ElapsedMilliseconds} ms)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            line($"  [FAIL] DNS lookup (this PC's DNS): {NetworkErrorText.Technical(ex)}");
            clock.Restart();
            addresses = await DohResolver.Shared.ResolveAsync(host, ct).ConfigureAwait(false);
            if (addresses.Length == 0)
            {
                line("  [FAIL] DNS-over-HTTPS fallback (1.1.1.1, 8.8.8.8) also gave no address.");
                return false;
            }

            line($"  [OK]   DNS-over-HTTPS fallback: {string.Join(", ", addresses.Select(a => a.ToString()))} ({clock.ElapsedMilliseconds} ms). The app uses this automatically when the PC's DNS fails.");
        }

        IPAddress? connected = null;
        foreach (IPAddress address in NetClient.Order(addresses))
        {
            clock.Restart();
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, 443), timeout.Token).ConfigureAwait(false);
                line($"  [OK]   TCP 443 to {address} ({clock.ElapsedMilliseconds} ms)");
                if (connected is null)
                {
                    connected = address;
                    await TlsStep(host, socket, line, timeout.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                line($"  [FAIL] TCP 443 to {address}: timed out after 8 s");
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                line($"  [FAIL] TCP 443 to {address}: {NetworkErrorText.Technical(ex)}");
            }
        }

        return connected is not null;
    }

    private static async Task TlsStep(string host, Socket socket, Action<string> line, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using var stream = new NetworkStream(socket, ownsSocket: false);
            string policy = "none";
            using var ssl = new SslStream(stream, false, (_, _, _, errors) =>
            {
                policy = errors.ToString();
                return true; // Only for the test: record the problem instead of aborting, so it can be reported.
            });
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, ct).ConfigureAwait(false);
            string cert = ssl.RemoteCertificate is { } c ? $"subject '{c.Subject}', issuer '{c.Issuer}'" : "no certificate";
            line($"  [{(policy == "None" ? "OK" : "FAIL")}]   TLS: {ssl.SslProtocol}, {cert}, certificate problems: {policy} ({clock.ElapsedMilliseconds} ms)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            line($"  [FAIL] TLS handshake: {NetworkErrorText.Technical(ex)}");
        }
    }

    private sealed record HttpStepResult(bool Ok, string? Body);

    private static async Task<HttpStepResult> HttpStep(string url, string method, (long From, long To)? range, Action<string> line, CancellationToken ct, bool keepBody = false)
    {
        string shown = url.Length > 140 ? url.Substring(0, 140) + "...(" + url.Length + " chars)" : url;
        var clock = Stopwatch.StartNew();
        try
        {
            using HttpClient http = NetClient.Create(TimeSpan.FromSeconds(30), followRedirects: false);
            string current = url;
            for (int hop = 0; hop < 5; hop++)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), current);
                if (range is { } r)
                {
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(r.From, r.To);
                }

                using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                int code = (int)response.StatusCode;
                string host = new Uri(current).Host;
                if (code is >= 300 and < 400 && response.Headers.Location is { } loc)
                {
                    Uri next = loc.IsAbsoluteUri ? loc : new Uri(new Uri(current), loc);
                    line($"  [..]   {method} {host}: {code} redirect to {next.Host}");
                    current = next.ToString();
                    continue;
                }

                var h = response.Content.Headers;
                string detail = $"type {h.ContentType}, length {h.ContentLength?.ToString("N0") ?? "?"}, " +
                                $"range {(h.ContentRange?.ToString() ?? "-")}, accept-ranges {string.Join(",", response.Headers.AcceptRanges)}";
                string? body = null;
                long bytes = 0;
                if (method == "GET" && response.IsSuccessStatusCode)
                {
                    if (keepBody)
                    {
                        body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        bytes = body.Length;
                    }
                    else
                    {
                        byte[] data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                        bytes = data.Length;
                    }
                }

                bool ok = range is null ? response.IsSuccessStatusCode : code == 206 || (code == 200 && bytes > 0);
                line($"  [{(ok ? "OK" : "FAIL")}]   {method}{(range is null ? "" : " bytes=0-1023")} {host}: {code} {response.ReasonPhrase}; {detail}; received {bytes:N0} bytes ({clock.ElapsedMilliseconds} ms) {(url == current ? "" : "after redirect")}");
                if (!ok)
                {
                    line($"         {NetworkErrorText.DescribeStatus(response.StatusCode, host)}");
                }

                return new HttpStepResult(ok, body);
            }

            line($"  [FAIL] {method} {shown}: too many redirects");
            return new HttpStepResult(false, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            line($"  [FAIL] {method} {shown}: {NetworkErrorText.Technical(ex)}");
            line($"         {NetworkErrorText.Describe(ex, new Uri(url).Host)}");
            return new HttpStepResult(false, null);
        }
    }
}
