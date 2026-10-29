using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public class NetworkErrorTextTests
{
    private static HttpRequestException Wrap(SocketError error) =>
        new("An error occurred while sending the request.", new SocketException((int)error));

    [Fact]
    public void DnsFailure_NamesDnsAndTheHost()
    {
        string text = NetworkErrorText.Describe(Wrap(SocketError.HostNotFound), "commons.wikimedia.org");
        Assert.Contains("DNS", text);
        Assert.Contains("commons.wikimedia.org", text);
        Assert.DoesNotContain("Check the internet connection", text);
    }

    [Fact]
    public void Refused_Timeout_Reset_AreToldApart()
    {
        string refused = NetworkErrorText.Describe(Wrap(SocketError.ConnectionRefused), "h");
        string timeout = NetworkErrorText.Describe(Wrap(SocketError.TimedOut), "h");
        string reset = NetworkErrorText.Describe(Wrap(SocketError.ConnectionReset), "h");
        Assert.Contains("refused", refused);
        Assert.Contains("timed out", timeout);
        Assert.Contains("cut off", reset);
    }

    [Fact]
    public void TlsFailure_MentionsDateAndInterception()
    {
        var ex = new HttpRequestException("ssl", new System.Security.Authentication.AuthenticationException("The remote certificate is invalid."));
        string text = NetworkErrorText.Describe(ex, "upload.wikimedia.org");
        Assert.Contains("TLS", text);
        Assert.Contains("date and time", text);
    }

    [Fact]
    public void Status_GetsASpecificSentence()
    {
        Assert.Contains("403", NetworkErrorText.DescribeStatus(HttpStatusCode.Forbidden, "h"));
        Assert.Contains("429", NetworkErrorText.DescribeStatus((HttpStatusCode)429, "h"));
        Assert.Contains("proxy", NetworkErrorText.DescribeStatus(HttpStatusCode.ProxyAuthenticationRequired, "h"));
        Assert.Contains("503", NetworkErrorText.DescribeStatus(HttpStatusCode.ServiceUnavailable, "h"));
    }

    [Fact]
    public void Technical_ListsTheWholeChainWithCodes()
    {
        string text = NetworkErrorText.Technical(Wrap(SocketError.HostNotFound));
        Assert.Contains("HttpRequestException", text);
        Assert.Contains("SocketException", text);
        Assert.Contains("HostNotFound", text);
    }

    [Fact]
    public void ConnectOrder_PutsIPv4First()
    {
        var v6 = IPAddress.Parse("2620:0:861:ed1a::1");
        var v4 = IPAddress.Parse("185.15.58.224");
        Assert.Equal(new[] { v4, v6 }, NetClient.Order(new[] { v6, v4 }).ToArray());
    }

    [Fact]
    public void Verdict_PinpointsTheBrokenLink()
    {
        var video = new ResolvedVideo("https://x/y.webm", 1, 1920, 1080, 1, "CC BY 3.0", "", "", "", "", "video/webm");
        Assert.Contains("no working internet", NetworkDiagnostics.Verdict(false, true, false, null, false));
        Assert.Contains("blocking Wikimedia specifically", NetworkDiagnostics.Verdict(true, true, false, null, false));
        Assert.Contains("API request failed", NetworkDiagnostics.Verdict(true, false, false, null, false));
        Assert.Contains("video file host failed", NetworkDiagnostics.Verdict(true, false, true, video, false));
        Assert.Contains("Everything works", NetworkDiagnostics.Verdict(true, false, true, video, true));
        string snap = NetworkDiagnostics.Verdict(true, false, false, video, true, usedSnapshot: true);
        Assert.Contains("cannot be reached", snap);
        Assert.Contains("should work", snap);
        Assert.Contains("video file host failed", NetworkDiagnostics.Verdict(true, false, true, video, false));
    }
}
