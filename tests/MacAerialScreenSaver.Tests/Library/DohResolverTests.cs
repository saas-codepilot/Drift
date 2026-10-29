using System.Net;
using System.Net.Http;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public class DohResolverTests
{
    private const string A = "{\"Status\":0,\"Answer\":[{\"name\":\"commons.wikimedia.org\",\"type\":5,\"data\":\"dyna.wikimedia.org.\"},{\"name\":\"dyna.wikimedia.org\",\"type\":1,\"data\":\"103.102.166.224\"}]}";
    private const string AAAA = "{\"Status\":0,\"Answer\":[{\"type\":28,\"data\":\"2001:df2:e500:ed1a::1\"}]}";

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    [Fact]
    public void Parse_KeepsAandAAAA_AndSkipsCname()
    {
        var ips = DohResolver.Parse(A).ToList();
        Assert.Single(ips);
        Assert.Equal("103.102.166.224", ips[0].ToString());
        Assert.Equal("2001:df2:e500:ed1a::1", DohResolver.Parse(AAAA).Single().ToString());
        Assert.Empty(DohResolver.Parse("{\"Status\":3}"));
    }

    [Fact]
    public async Task Resolve_ReturnsIPv4First_AndCaches()
    {
        var handler = new FakeHandler(req => Json(req.RequestUri!.Query.Contains("type=AAAA") ? AAAA : A));
        var resolver = new DohResolver(new HttpClient(handler), new[] { "https://doh.test/dns-query" });

        IPAddress[] first = await resolver.ResolveAsync("commons.wikimedia.org", CancellationToken.None);
        Assert.Equal(2, first.Length);
        Assert.Equal("103.102.166.224", first[0].ToString());
        int requests = handler.Requests.Count;

        await resolver.ResolveAsync("commons.wikimedia.org", CancellationToken.None);
        Assert.Equal(requests, handler.Requests.Count);
        Assert.Contains("name=commons.wikimedia.org", handler.Requests[0].RequestUri!.Query);
        Assert.Contains("application/dns-json", handler.Requests[0].Headers.GetValues("Accept").First());
    }

    [Fact]
    public async Task Resolve_FallsToTheSecondResolver_WhenTheFirstFails()
    {
        var handler = new FakeHandler(req =>
        {
            if (req.RequestUri!.Host == "first.test")
            {
                throw new HttpRequestException("blocked");
            }

            return Json(req.RequestUri.Query.Contains("type=AAAA") ? "{\"Status\":0}" : A);
        });
        var resolver = new DohResolver(new HttpClient(handler), new[] { "https://first.test/q", "https://second.test/q" });

        IPAddress[] ips = await resolver.ResolveAsync("x.example", CancellationToken.None);
        Assert.Single(ips);
    }

    [Fact]
    public async Task Resolve_AllFailing_GivesAnEmptyList_NotAnException()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("no route"));
        var resolver = new DohResolver(new HttpClient(handler), new[] { "https://a.test/q" });
        Assert.Empty(await resolver.ResolveAsync("x.example", CancellationToken.None));
    }
}
