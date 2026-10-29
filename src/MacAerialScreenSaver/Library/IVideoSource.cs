using System.Threading;
using System.Threading.Tasks;

namespace MacAerialScreenSaver.Library;

/// <summary>
/// A place videos can be downloaded from. To add a new kind of source, implement this and register it
/// in <see cref="SourceRegistry"/>. Everything else (downloads, storage, playlist, UI) works with any source.
/// </summary>
internal interface IVideoSource
{
    /// <summary>Matches <see cref="SourceInfo.Kind"/> in the catalog.</summary>
    string Kind { get; }

    /// <summary>Asks the source for the current download address, size, resolution and licence of one item.
    /// Throws <see cref="LibraryException"/> (NotFound, Network, Http) when that is not possible.</summary>
    Task<ResolvedVideo> ResolveAsync(CatalogItem item, CancellationToken cancellationToken);

    /// <summary>Same for many items with as few requests as possible. Items the source does not have are left out.</summary>
    Task<IReadOnlyDictionary<string, ResolvedVideo>> ResolveManyAsync(IReadOnlyList<CatalogItem> items, CancellationToken cancellationToken);
}

/// <summary>Optional: a source that can tell the user how it got its answer (for example "using saved information").</summary>
internal interface ISourceStatus
{
    /// <summary>A plain sentence about the last request, or null when everything is normal.</summary>
    string? StatusNote { get; }
}

/// <summary>Finds the <see cref="IVideoSource"/> for a catalog item.</summary>
internal sealed class SourceRegistry
{
    private readonly Dictionary<string, IVideoSource> _byKind = new(StringComparer.OrdinalIgnoreCase);
    private readonly Catalog _catalog;

    public SourceRegistry(Catalog catalog, IEnumerable<IVideoSource> sources)
    {
        _catalog = catalog;
        foreach (IVideoSource s in sources)
        {
            _byKind[s.Kind] = s;
        }
    }

    public IVideoSource? For(CatalogItem item)
    {
        SourceInfo? info = _catalog.FindSource(item.SourceId);
        return info is not null && _byKind.TryGetValue(info.Kind, out IVideoSource? source) ? source : null;
    }
}
