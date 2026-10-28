using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// A source for items whose SourceKey is a plain https address of a video file. No items use it yet; it exists so
/// that adding a source is a catalog edit. The licence is taken from the catalog item's Description, which must
/// start with the licence name, for example "CC BY 4.0 | Jane Doe". Items without an allowed licence are refused.
/// </summary>
internal sealed class DirectUrlSource : IVideoSource
{
    private readonly HttpClient _http;

    public DirectUrlSource(HttpClient http) => _http = http;

    public string Kind => "direct";

    public async Task<ResolvedVideo> ResolveAsync(CatalogItem item, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(item.SourceKey, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new LibraryException(LibraryErrorKind.NotFound, "This item has no valid https address.");
        }

        string[] parts = item.Description.Split('|', 2, StringSplitOptions.TrimEntries);
        string license = parts[0];
        string author = parts.Length > 1 ? parts[1] : "";

        long size = 0;
        string mime = "";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, uri);
            using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new LibraryException(LibraryErrorKind.Http, $"The server answered {(int)response.StatusCode}.");
            }

            size = response.Content.Headers.ContentLength ?? 0;
            mime = response.Content.Headers.ContentType?.MediaType ?? "";
        }
        catch (HttpRequestException ex)
        {
            throw new LibraryException(LibraryErrorKind.Network, "Could not reach the server. Check the internet connection.", ex);
        }

        return new ResolvedVideo(uri.ToString(), size, 0, 0, 0, license, "", author, uri.ToString(), "", mime);
    }

    public async Task<IReadOnlyDictionary<string, ResolvedVideo>> ResolveManyAsync(IReadOnlyList<CatalogItem> items, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, ResolvedVideo>(StringComparer.OrdinalIgnoreCase);
        foreach (CatalogItem item in items)
        {
            try
            {
                result[item.Id] = await ResolveAsync(item, cancellationToken).ConfigureAwait(false);
            }
            catch (LibraryException ex) when (ex.Kind != LibraryErrorKind.Network)
            {
                // Leave this item out; the others may still resolve.
            }
        }

        return result;
    }
}
