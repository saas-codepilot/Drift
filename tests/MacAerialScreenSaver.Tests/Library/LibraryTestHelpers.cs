using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Tests.Library;

/// <summary>A fake web server: answers from a function, honours Range requests, and records what was asked.</summary>
internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
    public List<HttpRequestMessage> Requests { get; } = new();

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(_respond(request));
    }

    /// <summary>Serves <paramref name="data"/>; supports "Range: bytes=N-" unless <paramref name="ignoreRange"/> is set.</summary>
    public static FakeHandler ForFile(byte[] data, bool ignoreRange = false) => new(req =>
    {
        var range = req.Headers.Range?.Ranges.FirstOrDefault();
        if (range?.From is long from && !ignoreRange)
        {
            var part = new ByteArrayContent(data[(int)from..]);
            var resp = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = part };
            return resp;
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
    });
}

internal sealed class FakeSource : IVideoSource
{
    private readonly Func<CatalogItem, ResolvedVideo> _resolve;
    public FakeSource(Func<CatalogItem, ResolvedVideo> resolve) => _resolve = resolve;
    public string Kind => "fake";
    public Task<ResolvedVideo> ResolveAsync(CatalogItem item, CancellationToken ct) => Task.FromResult(_resolve(item));
    public Task<IReadOnlyDictionary<string, ResolvedVideo>> ResolveManyAsync(IReadOnlyList<CatalogItem> items, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, ResolvedVideo>>(items.ToDictionary(i => i.Id, _resolve));
}

internal static class Helpers
{
    public static string TempFolder() => Path.Combine(Path.GetTempPath(), "mas-lib-" + Guid.NewGuid().ToString("N"));

    public static void Cleanup(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (IOException)
        {
        }
    }

    public static byte[] Bytes(int n)
    {
        var b = new byte[n];
        new Random(42).NextBytes(b);
        return b;
    }

    public static string Sha1(byte[] data) => Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();

    public static CatalogItem Item(string id = "clip") => new() { Id = id, Title = "Clip " + id, Category = "Nature", SourceId = "s", SourceKey = "File:x.webm" };

    public static ResolvedVideo Video(byte[] data, string license = "CC BY 4.0", bool withSha = true) =>
        new("https://example.org/x.webm", data.Length, 1920, 1080, 12.5, license, "", "Jane", "https://example.org/page",
            withSha ? Sha1(data) : "", "video/webm");
}
