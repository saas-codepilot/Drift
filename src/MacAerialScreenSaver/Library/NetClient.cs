using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// Builds the one HttpClient the library uses. It is tuned for real-world home networks:
/// IPv4 addresses are tried first and every address gets its own short timeout (a broken IPv6 route no longer makes
/// the whole request fail or hang), the Windows proxy settings and the signed-in user's credentials are used, and
/// compressed answers are accepted.
/// </summary>
internal static class NetClient
{
    public static readonly TimeSpan PerAddressTimeout = TimeSpan.FromSeconds(10);

    public static HttpClient Create(TimeSpan? requestTimeout = null, bool followRedirects = true) =>
        Create(CreateHandler(followRedirects), requestTimeout);

    internal static HttpClient Create(HttpMessageHandler handler, TimeSpan? requestTimeout = null)
    {
        var http = new HttpClient(handler, disposeHandler: true) { Timeout = requestTimeout ?? TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", CommonsSource.UserAgent);
        return http;
    }

    internal static SocketsHttpHandler CreateHandler(bool followRedirects = true) =>
        new()
        {
            UseProxy = true,
            AllowAutoRedirect = followRedirects,
            DefaultProxyCredentials = CredentialCache.DefaultCredentials,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(30),
            ConnectCallback = ConnectAsync,
        };

    /// <summary>Addresses in the order they are tried: IPv4 first, then IPv6.</summary>
    internal static IEnumerable<IPAddress> Order(IEnumerable<IPAddress> addresses) =>
        addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1);

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain)
        {
            // The PC's DNS cannot resolve this name. Try DNS-over-HTTPS before giving up.
            addresses = await DohResolver.Shared.ResolveAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0)
            {
                throw;
            }
        }

        Exception? last = null;
        foreach (IPAddress address in Order(addresses))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(PerAddressTimeout);
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), timeout.Token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                socket.Dispose();
                last = new SocketException((int)SocketError.TimedOut);
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }
}
