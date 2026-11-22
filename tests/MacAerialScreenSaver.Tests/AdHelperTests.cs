using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MacAerialScreenSaver.Dynamic;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class AdMonitorTests
{
    private static readonly DateTime T0 = new(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NoReport_MeansNoAd_AndNoHelper()
    {
        var m = new AdMonitor();
        Assert.Null(m.Current(T0));
        Assert.False(m.Connected(T0));
    }

    [Fact]
    public void AnAdReport_ShowsUntilItGoesStale()
    {
        var m = new AdMonitor();
        m.Report(true, true, "Skip available", "", T0);
        Assert.True(m.Connected(T0.AddSeconds(1)));
        AdInfo? ad = m.Current(T0.AddSeconds(1));
        Assert.NotNull(ad);
        Assert.True(ad!.CanSkip);
        Assert.Null(m.Current(T0.AddSeconds(10)));
        Assert.False(m.Connected(T0.AddSeconds(10)));
    }

    [Fact]
    public void ASkipRequest_IsHandedOverOnce_AndShownAsPending()
    {
        var m = new AdMonitor();
        m.Report(true, true, "", "", T0);
        m.RequestSkip(T0);
        Assert.True(m.Current(T0.AddSeconds(1))!.SkipPending);
        Assert.True(m.TakeSkipRequest());
        Assert.False(m.TakeSkipRequest());
    }

    [Fact]
    public void WhenTheAdEnds_AnOldRequestDoesNotSkipTheNextAd()
    {
        var m = new AdMonitor();
        m.Report(true, false, "", "", T0);
        m.RequestSkip(T0);
        m.Report(false, false, "", "", T0.AddSeconds(1));
        Assert.False(m.TakeSkipRequest());
    }

    [Fact]
    public void TheOutcome_IsReported_AndClearedByANewRequest()
    {
        var m = new AdMonitor();
        m.Report(true, true, "", "clicked", T0);
        Assert.Equal("clicked", m.LastOutcome);
        Assert.False(m.Current(T0)!.SkipPending);
        m.RequestSkip(T0);
        Assert.Equal("", m.LastOutcome);
    }
}

public class AdBridgeServerTests
{
    private static readonly DateTime T0 = new(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);

    private static (AdBridgeServer Server, AdMonitor Monitor) Make()
    {
        var m = new AdMonitor();
        return (new AdBridgeServer(m, 47631, () => T0), m);
    }

    private static string Head(string method = "POST", string path = "/v1/state", string host = "127.0.0.1:47631", string? origin = "chrome-extension://abcdef", bool mark = true, int length = 0)
    {
        var sb = new StringBuilder($"{method} {path} HTTP/1.1\r\n");
        if (host.Length > 0) sb.Append($"Host: {host}\r\n");
        if (origin is not null) sb.Append($"Origin: {origin}\r\n");
        if (mark) sb.Append("X-AeroScape: 1\r\n");
        sb.Append($"Content-Length: {length}\r\nContent-Type: application/json");
        return sb.ToString();
    }

    private static byte[] Body(string json) => Encoding.UTF8.GetBytes(json);

    private static (int Code, string Body, string Head) Parse(byte[] response)
    {
        string text = Encoding.UTF8.GetString(response);
        int split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        string head = text[..split];
        return (int.Parse(head.Split(' ')[1]), text[(split + 4)..], head);
    }

    [Fact]
    public void AValidStateMessage_IsAccepted_AndReachesTheMonitor()
    {
        var (server, monitor) = Make();
        var (code, body, head) = Parse(server.Route(Head(), Body("{\"adPlaying\":true,\"canSkip\":true,\"note\":\"x\"}")));
        Assert.Equal(200, code);
        Assert.NotNull(monitor.Current(T0));
        Assert.True(monitor.Current(T0)!.CanSkip);
        using JsonDocument doc = JsonDocument.Parse(body);
        Assert.False(doc.RootElement.GetProperty("skip").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("autoSkip").GetBoolean());
        Assert.Contains("Access-Control-Allow-Origin: chrome-extension://abcdef", head);
    }

    [Fact]
    public void ASkipRequest_IsDeliveredOnce()
    {
        var (server, monitor) = Make();
        byte[] body = Body("{\"adPlaying\":true,\"canSkip\":true}");
        monitor.RequestSkip(T0);
        Assert.Contains("\"skip\":true", Parse(server.Route(Head(), body)).Body);
        Assert.Contains("\"skip\":false", Parse(server.Route(Head(), body)).Body);
    }

    [Fact]
    public void TheAutoSkipSwitch_IsPassedToTheHelper()
    {
        var (server, monitor) = Make();
        monitor.AutoSkip = false;
        Assert.Contains("\"autoSkip\":false", Parse(server.Route(Head(), Body("{}"))).Body);
    }

    [Fact]
    public void AWebPage_IsRefused()
    {
        var (server, monitor) = Make();
        Assert.Equal(403, Parse(server.Route(Head(origin: "https://evil.example"), Body("{\"adPlaying\":true}"))).Code);
        Assert.Null(monitor.Current(T0));
    }

    [Fact]
    public void AnotherHostName_IsRefused()
    {
        var (server, _) = Make();
        Assert.Equal(403, Parse(server.Route(Head(host: "evil.example:47631"), Body("{}"))).Code);
        Assert.Equal(403, Parse(server.Route(Head(host: ""), Body("{}"))).Code);
        Assert.Equal(403, Parse(server.Route(Head(host: "127.0.0.1:9999"), Body("{}"))).Code);
    }

    [Fact]
    public void TheCustomHeader_IsRequired()
    {
        var (server, monitor) = Make();
        Assert.Equal(403, Parse(server.Route(Head(mark: false), Body("{\"adPlaying\":true}"))).Code);
        Assert.Null(monitor.Current(T0));
    }

    [Fact]
    public void OnlyThePostedStateMessage_IsAnswered()
    {
        var (server, _) = Make();
        Assert.Equal(404, Parse(server.Route(Head(path: "/"), Body("{}"))).Code);
        Assert.Equal(404, Parse(server.Route(Head(path: "/etc/passwd"), Body("{}"))).Code);
        Assert.Equal(404, Parse(server.Route(Head(method: "GET"), Body(""))).Code);
        Assert.Equal(204, Parse(server.Route(Head(method: "OPTIONS"), Body(""))).Code);
    }

    [Fact]
    public void BadJson_IsRejected()
    {
        var (server, _) = Make();
        Assert.Equal(400, Parse(server.Route(Head(), Body("{ nope"))).Code);
        Assert.Equal(400, Parse(server.Route("garbage", Body(""))).Code);
    }

    [Fact]
    public void LongNotes_AreClipped_AndUnknownOutcomesIgnored()
    {
        var (server, monitor) = Make();
        server.Route(Head(), Body("{\"adPlaying\":true,\"note\":\"" + new string('n', 500) + "\",\"outcome\":\"format-disk\"}"));
        Assert.True(monitor.Current(T0)!.Note.Length <= 40);
        Assert.Equal("", monitor.LastOutcome);
    }

    [Fact]
    public async Task ARealLoopbackRequest_WorksEndToEnd_AndBigBodiesAreRefused()
    {
        var monitor = new AdMonitor();
        using var server = new AdBridgeServer(monitor, 0, () => DateTime.UtcNow);
        if (!server.Start()) return; // a sandbox without sockets: the rules are covered by the Route tests above
        Assert.True(server.IsRunning);
        string json = "{\"adPlaying\":true,\"canSkip\":true}";
        string answer = await Send(server.Port, $"POST /v1/state HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\nX-AeroScape: 1\r\nContent-Length: {json.Length}\r\n\r\n{json}");
        Assert.StartsWith("HTTP/1.1 200", answer);
        Assert.NotNull(monitor.Current(DateTime.UtcNow));

        string big = new('x', 20000);
        string refused = await Send(server.Port, $"POST /v1/state HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\nX-AeroScape: 1\r\nContent-Length: {big.Length}\r\n\r\n{big}");
        // The server either answers 400 or simply drops the connection (a reset); what matters is that the body is never accepted.
        Assert.DoesNotContain("200 OK", refused);
        server.Stop();
        Assert.False(server.IsRunning);
    }

    private static async Task<string> Send(int port, string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        NetworkStream s = client.GetStream();
        await s.WriteAsync(Encoding.ASCII.GetBytes(request));
        var buf = new byte[4096];
        var sb = new StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        int n;
        try
        {
            while ((n = await s.ReadAsync(buf, cts.Token)) > 0) sb.Append(Encoding.UTF8.GetString(buf, 0, n));
        }
        catch (IOException)
        {
            // The server closed the connection without reading everything: a refusal.
        }

        return sb.ToString();
    }
}

public class ExtensionAndSettingsTests
{
    [Fact]
    public void TheHelperExtension_IsUnpacked_WithAValidManifest()
    {
        string dir = FavFixtures.TempFolder();
        ExtensionInstaller.Extract(dir);
        foreach (string f in ExtensionInstaller.Files) Assert.True(File.Exists(Path.Combine(dir, f)), f);
        using JsonDocument m = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")));
        Assert.Equal(3, m.RootElement.GetProperty("manifest_version").GetInt32());
        string hosts = m.RootElement.GetProperty("host_permissions").ToString();
        Assert.Contains("127.0.0.1:47631", hosts);
        Assert.DoesNotContain("<all_urls>", File.ReadAllText(Path.Combine(dir, "manifest.json")));
    }

    [Fact]
    public void TheNewIslandSettings_HaveSafeDefaults_AndRoundTrip()
    {
        var s = new IslandSettings();
        Assert.True(s.ShowFavouriteButton);
        Assert.False(s.AdHelper); // opt-in: nothing listens on the network until the user asks
        Assert.True(s.AdAutoSkip);
        s.AdHelper = true;
        s.AdAutoSkip = false;
        s.ShowFavouriteButton = false;
        IslandSettings c = s.Clone();
        Assert.True(c.AdHelper);
        Assert.False(c.AdAutoSkip);
        Assert.False(c.ShowFavouriteButton);
    }
}

public class IslandFavouriteAndAdTests
{
    private static MediaSessionInfo Song() => FavFixtures.Song();

    private static IslandView Build(IslandSettings s, bool expanded = false) =>
        new(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded };

    [Fact]
    public void TheHeart_ReflectsAndTogglesTheFavouriteState()
    {
        DynamicFixtures.Sta(() =>
        {
            var saved = new HashSet<string>();
            var v = Build(new IslandSettings());
            v.FavouriteState = s => saved.Contains(s.Title);
            v.FavouriteToggle = s => saved.Add(s.Title) || !saved.Remove(s.Title);
            MediaSessionInfo t = Song();
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            var glyph = (TextBlock)v.FavouriteButton.Content;
            Assert.Equal("♡", glyph.Text);
            Assert.True(v.FavouriteButton.IsEnabled);
            v.FavouriteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("Midnight Drive", saved);
            Assert.Equal("♥", glyph.Text);
            v.FavouriteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(saved);
            Assert.Equal("♡", glyph.Text);
        });
    }

    [Fact]
    public void TheHeart_IsDisabled_WithoutASong_OrForThePreviewSample()
    {
        DynamicFixtures.Sta(() =>
        {
            var v = Build(new IslandSettings());
            v.FavouriteState = _ => false;
            v.FavouriteToggle = _ => true;
            v.Update(Array.Empty<MediaSessionInfo>(), null, DateTime.UtcNow, false);
            Assert.False(v.FavouriteButton.IsEnabled);
            MediaSessionInfo t = Song();
            v.Update(new[] { t }, t, t.PositionAtUtc, true);
            Assert.False(v.FavouriteButton.IsEnabled);
        });
    }

    [Fact]
    public void TheHeart_CanBeSwitchedOff_InTheCompactAndExpandedIsland()
    {
        DynamicFixtures.Sta(() =>
        {
            foreach (bool expanded in new[] { false, true })
            {
                var v = Build(new IslandSettings { ShowFavouriteButton = false }, expanded);
                v.FavouriteState = _ => false;
                v.FavouriteToggle = _ => true;
                MediaSessionInfo t = Song();
                v.Update(new[] { t }, t, t.PositionAtUtc, false);
                Assert.Null(v.FavouriteButton.Parent);
            }
        });
    }

    [Fact]
    public void AnAd_ShowsTheNoticeAndASkipButton_ThenGoesAway()
    {
        DynamicFixtures.Sta(() =>
        {
            AdInfo? ad = new(true, "", false, "");
            var v = Build(new IslandSettings { AdHelper = true });
            v.AdSource = _ => ad;
            bool skipped = false;
            v.AdSkip = () => skipped = true;
            MediaSessionInfo t = Song();
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("Advertisement", v.TitleText);
            Assert.Equal(Visibility.Visible, v.AdSkipButton.Visibility);
            Assert.Equal("Skip ad", ((TextBlock)v.AdSkipButton.Content).Text);
            v.AdSkipButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(skipped);

            ad = null;
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("Midnight Drive", v.TitleText);
            Assert.Equal(Visibility.Collapsed, v.AdSkipButton.Visibility);
        });
    }

    [Fact]
    public void TheSkipButton_SaysWhatIsHappening()
    {
        DynamicFixtures.Sta(() =>
        {
            AdInfo ad = new(false, "", true, "");
            var v = Build(new IslandSettings { AdHelper = true }, expanded: true);
            v.AdSource = _ => ad;
            MediaSessionInfo t = Song();
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("Skipping...", ((TextBlock)v.AdSkipButton.Content).Text);
            ad = new AdInfo(false, "", false, "not-available");
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("Can't skip yet", ((TextBlock)v.AdSkipButton.Content).Text);
        });
    }

    [Fact]
    public void WithoutAnAdSource_NothingAdRelatedShows()
    {
        DynamicFixtures.Sta(() =>
        {
            var v = Build(new IslandSettings());
            MediaSessionInfo t = Song();
            v.Update(new[] { t }, t, t.PositionAtUtc, false);
            Assert.Equal("Midnight Drive", v.TitleText);
            Assert.Equal(Visibility.Collapsed, v.AdSkipButton.Visibility);
        });
    }

    [Fact]
    public void TheFavouritesTab_CanBeBuilt()
    {
        DynamicFixtures.Sta(() =>
        {
            var tab = new MacAerialScreenSaver.Favourites.FavouritesView();
            tab.Measure(new Size(700, 900));
            Assert.True(tab.DesiredSize.Width > 0);
        });
    }
}
