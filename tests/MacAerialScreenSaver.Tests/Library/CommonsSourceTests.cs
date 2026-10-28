using System.Net;
using System.Net.Http;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public sealed class CommonsSourceTests
{
    private const string Sample = """
        {"batchcomplete":true,"query":{"pages":[
          {"pageid":1,"title":"File:Night view of Chicago.webm","imageinfo":[{
            "size":6143123,"width":1920,"height":1080,"duration":20.4,
            "url":"https://upload.wikimedia.org/wikipedia/commons/a/ab/Night_view_of_Chicago.webm",
            "descriptionurl":"https://commons.wikimedia.org/wiki/File:Night_view_of_Chicago.webm",
            "sha1":"ABCDEF0123","mime":"video/webm",
            "extmetadata":{"LicenseShortName":{"value":"CC BY 2.0"},"LicenseUrl":{"value":"https://creativecommons.org/licenses/by/2.0"},
              "Artist":{"value":"<a href=\"//x\">Julian &amp; Boed</a>"}}}]},
          {"title":"File:Gone.webm","missing":true},
          {"pageid":3,"title":"File:No info.webm"}
        ]}}
        """;

    [Fact]
    public void ParseResponse_ReadsEverythingTheUiShows()
    {
        var map = CommonsSource.ParseResponse(Sample);
        Assert.Single(map);
        ResolvedVideo v = map["File:Night view of Chicago.webm"];
        Assert.Equal(6143123, v.SizeBytes);
        Assert.Equal("1920x1080", v.ResolutionText);
        Assert.Equal("1080p", v.QualityLabel);
        Assert.Equal("CC BY 2.0", v.LicenseName);
        Assert.Equal("Julian & Boed", v.Author);
        Assert.True(v.LicenseAllowed);
        Assert.Equal(20.4, v.DurationSeconds, 3);
        Assert.Contains("upload.wikimedia.org", v.DownloadUrl);
    }

    [Fact]
    public void ParseResponse_NoQuery_IsEmpty()
    {
        Assert.Empty(CommonsSource.ParseResponse("{}"));
    }

    [Fact]
    public void ParseResponse_Garbage_ThrowsFriendlyError()
    {
        var ex = Assert.Throws<LibraryException>(() => CommonsSource.ParseResponse("<html>"));
        Assert.Equal(LibraryErrorKind.Http, ex.Kind);
    }

    [Theory]
    [InlineData("File:a_b.webm", "File:A b.webm")]
    [InlineData("night view.webm", "File:Night view.webm")]
    public void NormalizeTitle_MatchesMediaWikiRules(string input, string expected)
    {
        Assert.Equal(expected, CommonsSource.NormalizeTitle(input));
    }

    [Fact]
    public void CandidateTitles_WithoutExtension_TriesWebmMp4Ogv()
    {
        Assert.Equal(new[] { "File:Porto Santo - 2019.webm", "File:Porto Santo - 2019.mp4", "File:Porto Santo - 2019.ogv" },
            CommonsSource.CandidateTitles("Porto Santo - 2019"));
        Assert.Equal(new[] { "File:A.webm" }, CommonsSource.CandidateTitles("File:A.webm"));
    }

    [Fact]
    public void StripHtml_KeepsTextOnly()
    {
        Assert.Equal("Jane Doe", CommonsSource.StripHtml("<span> Jane\n <b>Doe</b></span>"));
    }

    [Fact]
    public async Task ResolveAsync_SendsOneRequestWithUserAgentOnTheClient_AndFindsItem()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Sample) });
        var item = new CatalogItem { Id = "chi", Title = "t", SourceId = "commons", SourceKey = "File:Night view of Chicago.webm" };

        ResolvedVideo v = await new CommonsSource(new HttpClient(handler)).ResolveAsync(item, CancellationToken.None);

        Assert.Equal("Julian & Boed", v.Author);
        Assert.Single(handler.Requests);
        Assert.Contains("commons.wikimedia.org/w/api.php", handler.Requests[0].RequestUri!.ToString());
        Assert.Contains("extmetadata", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task ResolveAsync_MissingFile_IsNotFound()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"query":{"pages":[{"title":"File:X.webm","missing":true}]}}""") });
        var item = new CatalogItem { Id = "x", Title = "t", SourceId = "c", SourceKey = "File:X.webm" };

        var ex = await Assert.ThrowsAsync<LibraryException>(() => new CommonsSource(new HttpClient(handler)).ResolveAsync(item, CancellationToken.None));
        Assert.Equal(LibraryErrorKind.NotFound, ex.Kind);
    }

    [Fact]
    public async Task ResolveManyAsync_BatchesRequests()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"query":{"pages":[]}}""") });
        var items = Enumerable.Range(0, 30).Select(i => new CatalogItem { Id = "i" + i, Title = "t", SourceId = "c", SourceKey = "File:V" + i + ".webm" }).ToList();

        var result = await new CommonsSource(new HttpClient(handler)).ResolveManyAsync(items, CancellationToken.None);

        Assert.Empty(result);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task ResolveAsync_ServerError_IsHttpError_AndUnreachableIsNetwork()
    {
        var item = new CatalogItem { Id = "x", Title = "t", SourceId = "c", SourceKey = "File:X.webm" };
        var bad = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var e1 = await Assert.ThrowsAsync<LibraryException>(() => new CommonsSource(new HttpClient(bad)).ResolveAsync(item, CancellationToken.None));
        Assert.Equal(LibraryErrorKind.Http, e1.Kind);

        var down = new FakeHandler(_ => throw new HttpRequestException("offline"));
        var e2 = await Assert.ThrowsAsync<LibraryException>(() => new CommonsSource(new HttpClient(down)).ResolveAsync(item, CancellationToken.None));
        Assert.Equal(LibraryErrorKind.Network, e2.Kind);
    }
}
