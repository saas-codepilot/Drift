using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// Fallback name lookup over HTTPS (DNS-over-HTTPS, JSON form). It is used only when the PC's own DNS cannot resolve a
/// host, for example when a provider's DNS fails for one Wikimedia name while others work. The name being looked up
/// is sent to the resolver (Cloudflare 1.1.1.1, then Google 8.8.8.8). The connection to the real server is still
/// normal HTTPS to that name, with its certificate checked.
/// </summary>
internal sealed class DohResolver
{
    internal static readonly string[] DefaultEndpoints =
    {
        "https://1.1.1.1/dns-query",
        "https://8.8.8.8/resolve",
    };

    private readonly HttpClient _http;
    private readonly string[] _endpoints;
    private readonly Dictionary<string, (DateTime Until, IPAddress[] Addresses)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public DohResolver(HttpClient http, string[]? endpoints = null)
    {
        _http = http;
        _endpoints = endpoints ?? DefaultEndpoints;
    }

    /// <summary>A shared instance whose own client has no custom connect logic (so it cannot recurse into itself).</summary>
    public static DohResolver Shared { get; } = new(new HttpClient(new SocketsHttpHandler { UseProxy = true }) { Timeout = TimeSpan.FromSeconds(6) });

    /// <summary>The addresses (IPv4 first), or an empty array when every resolver failed.</summary>
    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(host, out var hit) && hit.Until > DateTime.UtcNow)
            {
                return hit.Addresses;
            }
        }

        foreach (string endpoint in _endpoints)
        {
            var found = new List<IPAddress>();
            foreach (string type in new[] { "A", "AAAA" })
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, $"{endpoint}?name={Uri.EscapeDataString(host)}&type={type}");
                    request.Headers.TryAddWithoutValidation("Accept", "application/dns-json");
                    using HttpResponseMessage response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        found.AddRange(Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)));
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
                {
                    AppLog.Info($"DNS-over-HTTPS lookup of {host} ({type}) via {endpoint} failed: {ex.Message}");
                }
            }

            if (found.Count > 0)
            {
                IPAddress[] ordered = found.OrderBy(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 0 : 1).ToArray();
                lock (_cache)
                {
                    _cache[host] = (DateTime.UtcNow.AddMinutes(5), ordered);
                }

                AppLog.Info($"The PC's DNS could not resolve {host}; DNS-over-HTTPS via {endpoint} gave {string.Join(", ", ordered.Select(a => a.ToString()))}.");
                return ordered;
            }
        }

        return Array.Empty<IPAddress>();
    }

    /// <summary>Reads "Answer" records of type A (1) and AAAA (28); CNAME and others are skipped.</summary>
    internal static IEnumerable<IPAddress> Parse(string json)
    {
        var result = new List<IPAddress>();
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Answer", out JsonElement answers) || answers.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (JsonElement a in answers.EnumerateArray())
        {
            if (a.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.Number && t.GetInt32() is 1 or 28
                && a.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.String
                && IPAddress.TryParse(d.GetString(), out IPAddress? ip))
            {
                result.Add(ip);
            }
        }

        return result;
    }
}
