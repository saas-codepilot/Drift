using System.Net;
using System.Net.Http;
using MacAerialScreenSaver.Dynamic;

namespace MacAerialScreenSaver.Tests;

internal sealed class FakeHttp : HttpMessageHandler
{
    public Func<Uri, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        return Task.FromResult(Respond(request.RequestUri!));
    }

    public static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    public static string Record(string title, string artist, double duration, string plain = "words one\nwords two", string synced = "[00:01.00] words one\n[00:05.00] words two", bool instrumental = false) =>
        "{\"id\":1,\"trackName\":\"" + title + "\",\"artistName\":\"" + artist + "\",\"duration\":" + duration.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"instrumental\":" + (instrumental ? "true" : "false") + ",\"plainLyrics\":\"" + plain.Replace("\n", "\\n") + "\",\"syncedLyrics\":\"" + synced.Replace("\n", "\\n") + "\"}";
}

internal sealed class FakeLyricsProvider : ILyricsProvider
{
    public string Label { get; set; } = "fake";
    public bool Configured { get; set; } = true;
    public string Name => Label;
    public bool IsConfigured => Configured;
    public Func<TrackQuery, CancellationToken, Task<LyricsLookup>> Handler { get; set; } = (_, _) => Task.FromResult(LyricsLookup.NotFound());
    public List<TrackQuery> Asked { get; } = new();

    public Task<LyricsLookup> FindAsync(TrackQuery query, CancellationToken cancel)
    {
        lock (Asked) Asked.Add(query);
        return Handler(query, cancel);
    }

    public static LyricsLookup Found(string text) => new(LyricsStatus.Found, text, Array.Empty<LyricLine>(), false, "", TimeSpan.Zero);
}

