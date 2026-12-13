using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Implementación sin efecto de la caché de las listas: para los
// constructores que no reciben un IPlaylistCacheStore real (tests y
// servicios creados a mano). Sin caché siempre se descarga la lista,
// como antes de la pauta 53.
public sealed class NullPlaylistCacheStore : IPlaylistCacheStore
{
    public static readonly NullPlaylistCacheStore Instance = new();

    private NullPlaylistCacheStore()
    {
    }

    public Task<CachedPlaylist?> GetAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<CachedPlaylist?>(null);
    }

    public Task SaveAsync(CachedPlaylist cached, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cached);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
