using AmiIptvParser;

namespace AmiIptvPlayer.Application.Ports;

// Implementación sin efecto de la copia local de las listas: para los
// constructores que no reciben un IPlaylistCacheStore real (tests y
// servicios creados a mano). Sin copia siempre se descarga la lista,
// como antes de la pauta 53.
public sealed class NullPlaylistCacheStore : IPlaylistCacheStore
{
    public static readonly NullPlaylistCacheStore Instance = new();

    private NullPlaylistCacheStore()
    {
    }

    public Task<PlaylistCatalog?> GetAsync(Uri sourceUrl, PlaylistCatalogOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<PlaylistCatalog?>(null);
    }

    public Task SaveAsync(Uri sourceUrl, PlaylistCatalog catalog, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ArgumentNullException.ThrowIfNull(catalog);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task<int?> GetEntryCountAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<int?>(null);
    }

    public Task DeleteAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
