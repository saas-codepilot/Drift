using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// Turns a network exception into (a) a short, specific, actionable sentence for the screen and (b) the full
/// technical chain for the log. "Could not reach the server" alone is never shown: the user and the log always get
/// the real reason (DNS, refused, timed out, TLS, proxy, ...).
/// </summary>
internal static class NetworkErrorText
{
    /// <param name="host">The server that was being contacted, e.g. "commons.wikimedia.org".</param>
    public static string Describe(Exception ex, string host)
    {
        Exception root = Innermost(ex);

        if (root is SocketException se)
        {
            switch (se.SocketErrorCode)
            {
                case SocketError.HostNotFound:
                case SocketError.NoData:
                case SocketError.TryAgain:
                    return $"The name {host} could not be looked up (DNS). The internet may be working but DNS, a VPN or a filter is not resolving this site. Try another DNS server (for example 1.1.1.1 or 8.8.8.8), then press 'Test connection'.";
                case SocketError.ConnectionRefused:
                    return $"{host} refused the connection. A firewall, VPN or filter on this PC or network may be blocking it. Press 'Test connection' for details.";
                case SocketError.TimedOut:
                    return $"Connecting to {host} timed out. The site may be blocked or the connection is very slow. Press 'Test connection' for details.";
                case SocketError.ConnectionReset:
                case SocketError.ConnectionAborted:
                    return $"The connection to {host} was cut off while it was being set up or used. A firewall, antivirus or network filter may be interrupting it. Press 'Test connection' for details.";
                case SocketError.NetworkUnreachable:
                case SocketError.HostUnreachable:
                case SocketError.NetworkDown:
                    return $"There is no network route to {host}. Check that this PC is online (and that a VPN is not blocking it).";
                default:
                    return $"A network error ({se.SocketErrorCode}) stopped the connection to {host}.";
            }
        }

        if (root is AuthenticationException || ex is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError })
        {
            return $"A secure (TLS) connection to {host} could not be set up: {root.Message} " +
                   "Check the PC's date and time, and whether antivirus or a proxy is intercepting HTTPS.";
        }

        if (ex is HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError })
        {
            return $"The proxy server refused to connect to {host} ({root.Message}). Check the proxy settings of this PC.";
        }

        if (ex is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError })
        {
            return $"The name {host} could not be looked up (DNS). Try another DNS server (for example 1.1.1.1), then press 'Test connection'.";
        }

        if (ex is HttpRequestException { HttpRequestError: HttpRequestError.ResponseEnded } or IOException)
        {
            return $"The connection to {host} ended in the middle of the answer: {root.Message}";
        }

        return $"The connection to {host} failed: {root.Message}";
    }

    public static string DescribeStatus(HttpStatusCode status, string host)
    {
        int code = (int)status;
        return code switch
        {
            403 => $"{host} answered 403 (forbidden). It rejected the request, which can mean this network is blocked or the request is not accepted. Press 'Test connection' and send me the report.",
            404 => $"{host} answered 404: that file is not at the source any more.",
            407 => $"The proxy server requires a sign-in (407) before it will connect to {host}.",
            429 => $"{host} says too many requests (429). Wait a few minutes and try again.",
            >= 500 => $"{host} had a server problem ({code}). Try again later.",
            _ => $"{host} answered {code} {status}.",
        };
    }

    /// <summary>Every exception in the chain with its type, message, and socket/HTTP error codes. For the log.</summary>
    public static string Technical(Exception ex)
    {
        var lines = new List<string>();
        int depth = 0;
        for (Exception? e = ex; e is not null && depth < 8; e = e.InnerException, depth++)
        {
            string extra = e switch
            {
                SocketException s => $" [SocketError={s.SocketErrorCode}, native={s.NativeErrorCode}]",
                HttpRequestException h => $" [HttpRequestError={h.HttpRequestError}, StatusCode={(h.StatusCode.HasValue ? ((int)h.StatusCode.Value).ToString() : "none")}]",
                _ => "",
            };
            lines.Add($"{new string(' ', depth * 2)}{e.GetType().FullName}: {e.Message}{extra}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static Exception Innermost(Exception ex)
    {
        Exception e = ex;
        while (e.InnerException is not null)
        {
            e = e.InnerException;
        }

        return e;
    }
}
